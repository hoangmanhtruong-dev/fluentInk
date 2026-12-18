using System.Diagnostics;
using System.IO;
using FluentInk.InkEngine;
using FluentInk.UI.Services;
using Windows.UI.Xaml;
using W = System.Windows;

namespace FluentInk.UI;

internal sealed partial class Workspace
{
    private readonly DispatcherTimer _draftTimer = new()
    {
        Interval = TimeSpan.FromMilliseconds(300),
    };
    private readonly DraftCheckpoint _notebookDraft = new();
    private readonly DraftCheckpoint _pdfDraft = new();
    private int _lastInkCount;

    private sealed class DraftCheckpoint : IDisposable
    {
        public string? Path { get; private set; }
        private FileStream? _lease;
        private bool _preservePrevious;
        private long _revision,
            _committed,
            _lastEdit,
            _firstEdit,
            _retryAfter;
        public Task? Pending { get; private set; }

        public void Changed(int strokes)
        {
            _lastEdit = Stopwatch.GetTimestamp();
            if (_revision == _committed)
                _firstEdit = _lastEdit;
            _revision += Math.Max(1, strokes);
        }

        public bool Due =>
            Pending == null
            && _revision != _committed
            && Stopwatch.GetTimestamp() >= _retryAfter
            && (
                _revision - _committed >= 32
                || Stopwatch.GetElapsedTime(_lastEdit).TotalSeconds >= 1
                || Stopwatch.GetElapsedTime(_firstEdit).TotalSeconds >= 5
            );

        public void Adopt(string path, FileStream lease, bool previous)
        {
            File.Delete(path + ".clean");
            Path = path;
            _lease = lease;
            _revision = _committed = 0;
            _preservePrevious = previous;
        }

        public async Task Write(string folder, Func<string, string?, Task> save, bool force)
        {
            if (Pending is { } pending)
                await pending;
            if (!force && _revision == _committed && !_preservePrevious)
                return;
            if (Path == null)
            {
                Directory.CreateDirectory(folder);
                string path = System.IO.Path.Combine(
                    folder,
                    Guid.NewGuid().ToString("N") + ".fink"
                );
                _lease = Lease(path);
                Path = path;
            }

            long revision = _revision;
            // Recovery from the older generation must keep it until a valid new primary exists.
            var write = save(Path, _preservePrevious ? null : Path + ".previous");
            Pending = write;
            try
            {
                await write;
                _committed = revision;
                _preservePrevious = false;
                _firstEdit = _lastEdit;
            }
            catch
            {
                _retryAfter = Stopwatch.GetTimestamp() + Stopwatch.Frequency * 2;
                throw;
            }
            finally
            {
                Pending = null;
            }
        }

        public async Task WaitForWrite()
        {
            if (Pending is { } write)
            {
                try
                {
                    await write;
                }
                catch (Exception ex)
                {
                    Trace.TraceWarning("Checkpoint: {0}", ex.Message);
                }
            }
        }

        public void MarkClean()
        {
            if (Path != null && !_preservePrevious && File.Exists(Path))
                File.WriteAllText(Path + ".clean", "");
        }

        public bool OwnsTarget(string target)
        {
            if (Path is not { } primary)
                return false;
            var fullPath = System.IO.Path.GetFullPath(target);
            return fullPath.Equals(primary, StringComparison.OrdinalIgnoreCase)
                || fullPath.Equals(primary + ".previous", StringComparison.OrdinalIgnoreCase);
        }

        public void Delete()
        {
            if (Path != null)
            {
                DeleteFiles(Path);
                Dispose();
            }
            _revision = _committed = _retryAfter = 0;
        }

        public static void DeleteFiles(string path)
        {
            File.Delete(path + ".clean");
            File.Delete(path + ".previous");
            File.Delete(path);
        }

        public void Dispose()
        {
            _lease?.Dispose();
            _lease = null;
            Path = null;
        }
    }

    private static FileStream Lease(string path) =>
        new(
            path + ".lease",
            FileMode.OpenOrCreate,
            FileAccess.ReadWrite,
            FileShare.None,
            1,
            FileOptions.DeleteOnClose
        );

    private bool _openPremiumAfterRun;

    private void MarkNotebookChanged(int strokes = 1)
    {
        bool wasDirty = _dirty;
        _dirty = true;
        _notebookDraft.Changed(strokes);
        if (!wasDirty)
        {
            UpdateWindowTitleWithDirty();
            UpdateSessionBar();
        }
    }

    private Task WriteNotebookDraft(bool force = false)
    {
        var ink = _notebook?.Ink ?? _document;
        var view = _notebook?.View ?? State();
        var layers = ink.Layers.Capture();
        if (_notebook != null)
        {
            var pages = _notebook.Pages.Select(p =>
            {
                var snap = (InkDocument.StrokeSnapshot)p.Ink.CaptureStrokes();
                return new NotebookPageData(
                    snap,
                    snap.GetLayerIndices(),
                    p.Objects.Count > 0 ? p.Objects.ToArray() : null,
                    p.Paper?.ToString()
                );
            }).ToArray();
            bool multi = pages.Length > 1 || pages[0].Objects != null || _notebook.PageFormat is FluentInk.Core.PageFormat.Letter or FluentInk.Core.PageFormat.Slide16x9 || (_boardColor != FluentInk.Core.BoardColor.White && _paper != Paper.Oled);
            return _notebookDraft.Write(
                _folder,
                (path, previous) =>
                    FinkFile.SaveSnapshotAsync(path, view, pages[0].Strokes, previous, layers,
                        pages[0].LayerIndices, _notebookProtection, pages[0].Objects, _notebook.Assets, multi ? pages : null),
                force
            );
        }
        var currentPages = CaptureNotebookPages();
        var assets = CaptureActiveAssets();
        bool useV4 = currentPages.Length > 1 || currentPages[0].Objects != null || _pageFormat is FluentInk.Core.PageFormat.Letter or FluentInk.Core.PageFormat.Slide16x9 || (_boardColor != FluentInk.Core.BoardColor.White && _paper != Paper.Oled) || _audioTrack != null;
        var audioBytes = GetEmbeddableAudioBytes(_audioTrack);
        return _notebookDraft.Write(
            _folder,
            (path, previous) =>
                FinkFile.SaveSnapshotAsync(path, view, currentPages[0].Strokes, previous, layers,
                    currentPages[0].LayerIndices, _notebookProtection, currentPages[0].Objects, assets, useV4 ? currentPages : null, _audioTrack, audioBytes),
            force
        );
    }

    private Task WritePdfDraft(bool force = false)
    {
        if (!InPdf || !_pdfDirty)
            return Task.CompletedTask;
        return _pdfDraft.Write(
            PdfDraftFolder,
            (path, previous) => PdfProjectFile.SaveAsync(path, OpenCurrentPdfSource, SnapshotPdf(),
                previous, _pdfProtection),
            force
        );
    }

    private async void DraftTick(object? sender, object e)
    {
        if (!CanEdit && _layerDialog == null)
            return;
        try
        {
            var notebook = _notebookDraft.Due ? WriteNotebookDraft() : Task.CompletedTask;
            var pdf = _pdfDraft.Due ? WritePdfDraft() : Task.CompletedTask;
            await Task.WhenAll(notebook, pdf);
        }
        catch (Exception ex)
        {
            Trace.TraceWarning("Checkpoint: {0}", ex.Message);
        }
    }

    private async Task RecoverDraft(
        string folder,
        string label,
        DraftCheckpoint draft,
        Func<string, Task> apply
    )
    {
        if (!Directory.Exists(folder))
            return;
        var candidates = Directory
            .EnumerateFiles(folder, "*.fink")
            .Concat(
                Directory
                    .EnumerateFiles(folder, "*.fink.previous")
                    .Select(p => p[..^".previous".Length])
            )
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(p =>
                File.Exists(p)
                    ? File.GetLastWriteTimeUtc(p)
                    : File.GetLastWriteTimeUtc(p + ".previous")
            )
            .ToArray();
        foreach (var path in candidates)
        {
            FileStream? lease;
            try
            {
                lease = Lease(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }
            try
            {
                if (!File.Exists(path + ".clean"))
                {
                    var answer = await ShowNotice(Notice(
                        Loc.T("Draft.RecoverTitle"),
                        Loc.F("Draft.RecoverBody", label),
                        NoticeTone.Warning,
                        Loc.T("Common.Later"),
                        Loc.T("Draft.RecoverBtn"),
                        Loc.T("Draft.DeleteBtn")));
                    if (answer == Windows.UI.Xaml.Controls.ContentDialogResult.None)
                        return;
                    if (answer == Windows.UI.Xaml.Controls.ContentDialogResult.Secondary)
                    {
                        DraftCheckpoint.DeleteFiles(path);
                        continue;
                    }
                }

                Exception? failure = null;
                foreach (bool previous in new[] { false, true })
                {
                    string candidate = previous ? path + ".previous" : path;
                    if (!File.Exists(candidate))
                        continue;
                    try
                    {
                        await apply(candidate);
                    }
                    catch (OperationCanceledException)
                    {
                        return;
                    }
                    catch (PdfPageLimitException limitEx)
                    {
                        var choice = await ShowNotice(Notice(
                            Loc.T("Dialog.PdfLimitTitle"),
                            Loc.F("Dialog.PdfLimitDraftBody", limitEx.PageCount, limitEx.Limit),
                            NoticeTone.Premium,
                            Loc.T("Common.Later"),
                            Loc.T("Dialog.UpgradePremium"),
                            Loc.T("Dialog.DiscardDraft"),
                            subtitle: Loc.T("Sub.Premium")));
                        if (choice == Windows.UI.Xaml.Controls.ContentDialogResult.Secondary)
                            DraftCheckpoint.DeleteFiles(path);
                        else if (choice == Windows.UI.Xaml.Controls.ContentDialogResult.Primary)
                            _openPremiumAfterRun = true;
                        return;
                    }
                    catch (Exception ex)
                        when (ex
                                is IOException
                                    or InvalidDataException
                                    or UnauthorizedAccessException
                                    or System.Text.Json.JsonException
                                    or System.Security.Cryptography.CryptographicException
                                    or System.Runtime.InteropServices.COMException
                        )
                    {
                        failure = ex;
                        continue;
                    }
                    draft.Adopt(path, lease, previous);
                    lease = null;
                    if (previous)
                        await ShowNotice(Notice(
                            Loc.T("Draft.PrevRecoveredTitle"),
                            Loc.F("Draft.PrevRecoveredBody", label),
                            NoticeTone.Warning));
                    return;
                }
                if (failure != null)
                    await ShowError(
                        new IOException(
                            Loc.F("Draft.CorruptError", label, failure.Message),
                            failure
                        )
                    );
            }
            finally
            {
                lease?.Dispose();
            }
        }
    }
}
