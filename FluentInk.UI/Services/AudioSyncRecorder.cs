using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using FluentInk.Core;

namespace FluentInk.UI.Services;

public enum AudioRecorderState
{
    Idle,
    Recording,
    RecordingPaused,
    Playing,
    PlaybackPaused,
}

public sealed class AudioSyncRecorder : IDisposable
{
    public static readonly TimeSpan FreeMaxDuration = TimeSpan.FromMinutes(5);
    public const double FreeMaxDurationMs = 300_000.0;

    private readonly string _audioFolder;
    private readonly string _recAlias;
    private readonly string _playAlias;
    private readonly Stopwatch _recordWatch = new();
    private readonly System.Timers.Timer _capTimer;
    private SynchronizationContext? _mciContext;
    private bool _isPremiumSession;
    private bool _recOpen;
    private bool _playOpen;
    private bool _disposed;
    private string? _activeFilePath;
    private string? _activeFileName;
    private double _playbackDurationMs;

    public AudioRecorderState State { get; private set; } = AudioRecorderState.Idle;
    public AudioSyncTrack? CurrentTrack { get; private set; }
    public string AudioFolder => _audioFolder;
    public string? ActiveFilePath => _activeFilePath;
    public bool IsRecording => State is AudioRecorderState.Recording or AudioRecorderState.RecordingPaused;
    public bool IsPlaying => State is AudioRecorderState.Playing or AudioRecorderState.PlaybackPaused;

    public event Action<AudioRecorderState>? StateChanged;
    public event Action<AudioSyncTrack>? FreeCapReached;

    [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
    private static extern int mciSendStringW(
        string command,
        StringBuilder? returnValue,
        int returnLength,
        nint winHandle
    );

    [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
    private static extern bool mciGetErrorStringW(
        int errorCode,
        StringBuilder errorText,
        int errorTextSize
    );

    public AudioSyncRecorder(string? audioFolder = null)
    {
        _audioFolder = string.IsNullOrWhiteSpace(audioFolder)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "FluentInk",
                "Audio"
            )
            : audioFolder;
        var tag = Guid.NewGuid().ToString("N")[..8];
        _recAlias = $"fi_rec_{tag}";
        _playAlias = $"fi_play_{tag}";
        _capTimer = new System.Timers.Timer(500) { AutoReset = true };
        _capTimer.Elapsed += OnCapTimerElapsed;
    }

    public string ResolveAudioPath(string audioFileName) =>
        Path.Combine(_audioFolder, Path.GetFileName(audioFileName));

    public AudioSyncTrack Start(bool isPremium, string? preferredName = null, ulong baselineStrokeTimestamp = 0)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Stop();

        Directory.CreateDirectory(_audioFolder);
        _mciContext = SynchronizationContext.Current;
        _isPremiumSession = isPremium;

        var safePrefix = SanitizeFileStem(preferredName);
        var fileName = $"{safePrefix}-{DateTime.Now:yyyyMMdd-HHmmss}.wav";
        _activeFileName = fileName;
        _activeFilePath = Path.Combine(_audioFolder, fileName);

        ExecMci($"open new type waveaudio alias {_recAlias}");
        _recOpen = true;
        try
        {
            ExecMci($"set {_recAlias} time format milliseconds");
            // Request clean 16-bit mono 16kHz PCM; ignore error if driver prefers its native rate.
            TryExecMci($"set {_recAlias} bitspersample 16 channels 1 samplespersec 16000 alignment 2 bytespersec 32000");
            ExecMci($"record {_recAlias}");
        }
        catch
        {
            CloseRecordingAlias();
            throw;
        }

        var now = DateTimeOffset.UtcNow;
        CurrentTrack = new AudioSyncTrack
        {
            AudioFileName = fileName,
            StartedUtc = now,
            DurationMs = 0,
        };
        CurrentTrack.AddSegment(new AudioSyncSegment(fileName, now, 0, baselineStrokeTimestamp, 0));

        _recordWatch.Restart();
        if (!isPremium)
            _capTimer.Start();

        SetState(AudioRecorderState.Recording);
        return CurrentTrack;
    }

    public void Pause()
    {
        if (_disposed)
            return;
        if (State == AudioRecorderState.Recording && _recOpen)
        {
            TryExecMci($"pause {_recAlias}");
            _recordWatch.Stop();
            SetState(AudioRecorderState.RecordingPaused);
        }
        else if (State == AudioRecorderState.Playing && _playOpen)
        {
            TryExecMci($"pause {_playAlias}");
            SetState(AudioRecorderState.PlaybackPaused);
        }
    }

    public void Resume()
    {
        if (_disposed)
            return;
        if (State == AudioRecorderState.RecordingPaused && _recOpen)
        {
            ExecMci($"resume {_recAlias}");
            _recordWatch.Start();
            SetState(AudioRecorderState.Recording);
        }
        else if (State == AudioRecorderState.PlaybackPaused && _playOpen)
        {
            ExecMci($"resume {_playAlias}");
            SetState(AudioRecorderState.Playing);
        }
    }

    public AudioSyncTrack? Stop()
    {
        _capTimer.Stop();
        if (_recOpen)
        {
            _recordWatch.Stop();
            double elapsedMs = Math.Max(0, _recordWatch.Elapsed.TotalMilliseconds);
            if (!_isPremiumSession && elapsedMs > FreeMaxDurationMs)
                elapsedMs = FreeMaxDurationMs;

            TryExecMci($"stop {_recAlias}");
            if (!string.IsNullOrWhiteSpace(_activeFilePath))
            {
                Directory.CreateDirectory(_audioFolder);
                TryExecMci($"save {_recAlias} \"{_activeFilePath}\"");
            }
            CloseRecordingAlias();

            if (CurrentTrack != null)
            {
                CurrentTrack.DurationMs = elapsedMs;
                if (CurrentTrack.Segments.Count > 0)
                {
                    var last = CurrentTrack.Segments[^1];
                    CurrentTrack.Segments[^1] = last with { DurationMs = elapsedMs };
                }
                SaveTrackMetadata(CurrentTrack);
            }

            SetState(AudioRecorderState.Idle);
            return CurrentTrack;
        }

        if (_playOpen)
        {
            TryExecMci($"stop {_playAlias}");
            ClosePlaybackAlias();
            SetState(AudioRecorderState.Idle);
        }

        return CurrentTrack;
    }

    public void Play(string? wavPath = null, double? startMs = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (IsRecording)
            Stop();

        var path = wavPath ?? _activeFilePath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            throw new FileNotFoundException(Loc.T("PowerUp.AudioMissingFile"), path);

        if (_playOpen && !string.Equals(_activeFilePath, path, StringComparison.OrdinalIgnoreCase))
            ClosePlaybackAlias();

        _activeFilePath = path;
        _activeFileName = Path.GetFileName(path);

        if (!_playOpen)
        {
            ExecMci($"open \"{path}\" type waveaudio alias {_playAlias}");
            _playOpen = true;
            ExecMci($"set {_playAlias} time format milliseconds");
            if (TryQueryMci($"status {_playAlias} length", out var lenStr) && double.TryParse(lenStr, out var lenMs))
                _playbackDurationMs = lenMs;
            else
                _playbackDurationMs = CurrentTrack?.DurationMs ?? 0;
        }

        if (startMs is { } ms)
        {
            long clamped = ClampMs(ms);
            ExecMci($"play {_playAlias} from {clamped}");
        }
        else if (State == AudioRecorderState.PlaybackPaused)
        {
            ExecMci($"resume {_playAlias}");
        }
        else
        {
            ExecMci($"play {_playAlias} from 0");
        }

        SetState(AudioRecorderState.Playing);
    }

    public void Seek(double positionMs)
    {
        if (_disposed || !double.IsFinite(positionMs))
            return;
        if (IsRecording)
            return;

        if (!_playOpen)
        {
            if (string.IsNullOrWhiteSpace(_activeFilePath) || !File.Exists(_activeFilePath))
                return;
            Play(_activeFilePath, positionMs);
            return;
        }

        long clamped = ClampMs(positionMs);
        if (State == AudioRecorderState.Playing)
        {
            ExecMci($"play {_playAlias} from {clamped}");
        }
        else
        {
            ExecMci($"seek {_playAlias} to {clamped}");
            SetState(AudioRecorderState.PlaybackPaused);
        }
    }

    public double GetPositionMs()
    {
        if (_disposed)
            return 0;
        if (IsRecording)
            return _recordWatch.Elapsed.TotalMilliseconds;
        if (_playOpen && TryQueryMci($"status {_playAlias} position", out var posStr) && double.TryParse(posStr, out var pos))
        {
            // Automatically transition back to Idle when playback reaches the end.
            if (State == AudioRecorderState.Playing
                && TryQueryMci($"status {_playAlias} mode", out var mode)
                && string.Equals(mode, "stopped", StringComparison.OrdinalIgnoreCase))
            {
                SetState(AudioRecorderState.Idle);
            }
            return pos;
        }
        return 0;
    }

    public double GetDurationMs()
    {
        if (IsRecording)
            return _recordWatch.Elapsed.TotalMilliseconds;
        if (_playbackDurationMs > 0)
            return _playbackDurationMs;
        return CurrentTrack?.DurationMs ?? 0;
    }

    public void RecordStrokeTimestamp(ulong strokeTimestamp)
    {
        if (!IsRecording || CurrentTrack == null || strokeTimestamp == 0)
            return;
        CurrentTrack.RecordAnchor(strokeTimestamp, _recordWatch.Elapsed.TotalMilliseconds, DateTimeOffset.UtcNow);
    }

    public void LoadTrack(AudioSyncTrack track)
    {
        ArgumentNullException.ThrowIfNull(track);
        CurrentTrack = track;
        if (!string.IsNullOrWhiteSpace(track.AudioFileName))
        {
            _activeFileName = Path.GetFileName(track.AudioFileName);
            _activeFilePath = ResolveAudioPath(_activeFileName);
            _playbackDurationMs = track.DurationMs;
        }
    }

    public void SaveTrackMetadata(AudioSyncTrack track)
    {
        if (string.IsNullOrWhiteSpace(track.AudioFileName))
            return;
        try
        {
            Directory.CreateDirectory(_audioFolder);
            string metaPath = ResolveAudioPath(track.AudioFileName) + ".sync.json";
            string temp = metaPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(temp, track.Serialize(), Encoding.UTF8);
            File.Move(temp, metaPath, overwrite: true);
        }
        catch (Exception ex)
        {
            Trace.TraceWarning("AudioSyncRecorder metadata save failed: {0}", ex.Message);
        }
    }

    public string SaveAudioBytesToFolder(string fileName, byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        var safeName = Path.GetFileName(fileName);
        if (string.IsNullOrWhiteSpace(safeName))
            safeName = $"lecture-{DateTime.Now:yyyyMMdd-HHmmss}.wav";
        Directory.CreateDirectory(_audioFolder);
        string dest = Path.Combine(_audioFolder, safeName);
        string temp = dest + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temp, bytes);
            File.Move(temp, dest, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
                File.Delete(temp);
        }
        return dest;
    }

    public AudioSyncTrack? LoadTrackMetadata(string audioFileName)
    {
        if (string.IsNullOrWhiteSpace(audioFileName))
            return null;
        try
        {
            string metaPath = ResolveAudioPath(audioFileName) + ".sync.json";
            if (!File.Exists(metaPath))
                return null;
            return AudioSyncTrack.Deserialize(File.ReadAllText(metaPath, Encoding.UTF8));
        }
        catch
        {
            return null;
        }
    }

    private void OnCapTimerElapsed(object? sender, System.Timers.ElapsedEventArgs e)
    {
        if (_disposed || _isPremiumSession || State != AudioRecorderState.Recording)
            return;
        if (_recordWatch.Elapsed.TotalMilliseconds < FreeMaxDurationMs)
            return;

        _capTimer.Stop();
        void StopForCap()
        {
            if (_disposed || !IsRecording)
                return;
            var track = Stop();
            if (track != null)
                FreeCapReached?.Invoke(track);
        }

        if (_mciContext != null)
            _mciContext.Post(_ => StopForCap(), null);
        else
            StopForCap();
    }

    private long ClampMs(double ms)
    {
        double max = GetDurationMs();
        double clamped = Math.Max(0, ms);
        if (max > 0)
            clamped = Math.Min(clamped, max);
        return (long)Math.Round(clamped);
    }

    private void SetState(AudioRecorderState next)
    {
        if (State == next)
            return;
        State = next;
        StateChanged?.Invoke(next);
    }

    private void CloseRecordingAlias()
    {
        if (!_recOpen)
            return;
        TryExecMci($"close {_recAlias}");
        _recOpen = false;
    }

    private void ClosePlaybackAlias()
    {
        if (!_playOpen)
            return;
        TryExecMci($"close {_playAlias}");
        _playOpen = false;
    }

    private static void ExecMci(string command)
    {
        int code = mciSendStringW(command, null, 0, 0);
        if (code != 0)
            throw new InvalidOperationException(FormatMciError(code, command));
    }

    private static bool TryExecMci(string command) =>
        mciSendStringW(command, null, 0, 0) == 0;

    private static bool TryQueryMci(string command, out string value)
    {
        var sb = new StringBuilder(128);
        int code = mciSendStringW(command, sb, sb.Capacity, 0);
        if (code == 0)
        {
            value = sb.ToString().Trim();
            return true;
        }
        value = "";
        return false;
    }

    private static string FormatMciError(int code, string command)
    {
        var sb = new StringBuilder(256);
        string msg = mciGetErrorStringW(code, sb, sb.Capacity) ? sb.ToString() : $"MCI error {code}";
        return $"{msg} ({command.Split(' ')[0]})";
    }

    private static string SanitizeFileStem(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return "lecture";
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Trim().Select(c => invalid.Contains(c) ? '_' : c).ToArray());
        if (cleaned.Length > 32)
            cleaned = cleaned[..32];
        return string.IsNullOrWhiteSpace(cleaned) ? "lecture" : cleaned;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _capTimer.Elapsed -= OnCapTimerElapsed;
        _capTimer.Stop();
        _capTimer.Dispose();
        try
        {
            if (_recOpen)
            {
                TryExecMci($"stop {_recAlias}");
                CloseRecordingAlias();
            }
            if (_playOpen)
            {
                TryExecMci($"stop {_playAlias}");
                ClosePlaybackAlias();
            }
        }
        catch { }
    }
}
