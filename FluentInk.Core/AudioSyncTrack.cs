using System.Text.Json;
using System.Text.Json.Serialization;

namespace FluentInk.Core;

public sealed record AudioSyncSegment(
    string AudioFileName,
    DateTimeOffset StartedUtc,
    double DurationMs,
    ulong StartStrokeTimestamp = 0,
    double StartOffsetMs = 0
);

public sealed record AudioStrokeAnchor(
    ulong StrokeTimestamp,
    double AudioOffsetMs,
    DateTimeOffset RecordedUtc
);

public sealed class AudioSyncTrack
{
    public string TrackId { get; set; } = Guid.NewGuid().ToString("N")[..12];
    public string AudioFileName { get; set; } = "";
    public DateTimeOffset StartedUtc { get; set; } = DateTimeOffset.UtcNow;
    public double DurationMs { get; set; }
    public List<AudioSyncSegment> Segments { get; set; } = [];
    public List<AudioStrokeAnchor> Anchors { get; set; } = [];

    [JsonIgnore]
    public bool HasAudio => !string.IsNullOrWhiteSpace(AudioFileName) && DurationMs > 0;

    public void AddSegment(AudioSyncSegment segment)
    {
        ArgumentNullException.ThrowIfNull(segment);
        Segments.Add(segment);
        if (string.IsNullOrWhiteSpace(AudioFileName))
            AudioFileName = segment.AudioFileName;
        if (Segments.Count == 1)
            StartedUtc = segment.StartedUtc;
        DurationMs = Math.Max(DurationMs, segment.StartOffsetMs + Math.Max(0, segment.DurationMs));
    }

    public void RecordAnchor(ulong strokeTimestamp, double audioOffsetMs, DateTimeOffset? recordedUtc = null)
    {
        if (strokeTimestamp == 0 || !double.IsFinite(audioOffsetMs) || audioOffsetMs < 0)
            return;
        var anchor = new AudioStrokeAnchor(strokeTimestamp, audioOffsetMs, recordedUtc ?? DateTimeOffset.UtcNow);
        if (Anchors.Count == 0 || strokeTimestamp >= Anchors[^1].StrokeTimestamp)
        {
            if (Anchors.Count > 0 && Anchors[^1].StrokeTimestamp == strokeTimestamp)
                Anchors[^1] = anchor;
            else
                Anchors.Add(anchor);
            return;
        }

        int insertAt = Anchors.FindIndex(a => a.StrokeTimestamp >= strokeTimestamp);
        if (insertAt < 0)
            Anchors.Add(anchor);
        else if (Anchors[insertAt].StrokeTimestamp == strokeTimestamp)
            Anchors[insertAt] = anchor;
        else
            Anchors.Insert(insertAt, anchor);
    }

    public double? FindAudioOffsetMs(ulong strokeTimestamp)
    {
        if (strokeTimestamp == 0)
            return null;

        if (Anchors.Count > 0)
        {
            // Binary search on sorted StrokeTimestamp values.
            int lo = 0, hi = Anchors.Count - 1;
            while (lo <= hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                ulong midTs = Anchors[mid].StrokeTimestamp;
                if (midTs == strokeTimestamp)
                    return ClampOffset(Anchors[mid].AudioOffsetMs);
                if (midTs < strokeTimestamp)
                    lo = mid + 1;
                else
                    hi = mid - 1;
            }

            // lo is the index of the first anchor > strokeTimestamp; hi = lo - 1 is the last < strokeTimestamp.
            if (hi >= 0 && lo < Anchors.Count)
            {
                var left = Anchors[hi];
                var right = Anchors[lo];
                double span = right.StrokeTimestamp - left.StrokeTimestamp;
                if (span > 0)
                {
                    double fraction = (strokeTimestamp - left.StrokeTimestamp) / span;
                    double interpolated = left.AudioOffsetMs + (right.AudioOffsetMs - left.AudioOffsetMs) * fraction;
                    return ClampOffset(interpolated);
                }
                return ClampOffset(left.AudioOffsetMs);
            }

            // Outside the anchor span: return nearest anchor if within segment bounds, or nearest anchor.
            var nearest = hi < 0 ? Anchors[0] : Anchors[^1];
            return ClampOffset(nearest.AudioOffsetMs);
        }

        // Fall back to segment baseline timestamp (WinRT InkPoint.Timestamp is in microseconds).
        foreach (var seg in Segments)
        {
            if (seg.StartStrokeTimestamp == 0 || strokeTimestamp < seg.StartStrokeTimestamp)
                continue;
            double deltaMs = (strokeTimestamp - seg.StartStrokeTimestamp) / 1000.0;
            if (seg.DurationMs <= 0 || deltaMs <= seg.DurationMs + 250.0)
                return ClampOffset(seg.StartOffsetMs + Math.Min(deltaMs, seg.DurationMs > 0 ? seg.DurationMs : deltaMs));
        }

        return null;
    }

    public double? FindAudioOffsetMs(DateTimeOffset strokeUtc)
    {
        if (Anchors.Count > 0)
        {
            AudioStrokeAnchor? best = null;
            double bestDiff = double.MaxValue;
            foreach (var a in Anchors)
            {
                double diff = Math.Abs((a.RecordedUtc - strokeUtc).TotalMilliseconds);
                if (diff < bestDiff)
                {
                    bestDiff = diff;
                    best = a;
                }
            }
            if (best != null)
                return ClampOffset(best.AudioOffsetMs);
        }

        foreach (var seg in Segments)
        {
            double deltaMs = (strokeUtc - seg.StartedUtc).TotalMilliseconds;
            if (deltaMs >= -250.0 && (seg.DurationMs <= 0 || deltaMs <= seg.DurationMs + 250.0))
                return ClampOffset(seg.StartOffsetMs + Math.Max(0, deltaMs));
        }

        if (DurationMs > 0)
        {
            double deltaMs = (strokeUtc - StartedUtc).TotalMilliseconds;
            if (deltaMs >= -250.0 && deltaMs <= DurationMs + 250.0)
                return ClampOffset(Math.Max(0, deltaMs));
        }

        return null;
    }

    public ulong? FindNearestStrokeTime(double audioMs)
    {
        if (!double.IsFinite(audioMs))
            return null;
        double target = Math.Max(0, audioMs);

        if (Anchors.Count > 0)
        {
            AudioStrokeAnchor best = Anchors[0];
            double bestDist = Math.Abs(best.AudioOffsetMs - target);
            for (int i = 1; i < Anchors.Count; i++)
            {
                double dist = Math.Abs(Anchors[i].AudioOffsetMs - target);
                if (dist < bestDist)
                {
                    bestDist = dist;
                    best = Anchors[i];
                }
            }
            return best.StrokeTimestamp;
        }

        foreach (var seg in Segments)
        {
            if (seg.StartStrokeTimestamp == 0)
                continue;
            double segEnd = seg.StartOffsetMs + Math.Max(0, seg.DurationMs);
            if (target >= seg.StartOffsetMs && (seg.DurationMs <= 0 || target <= segEnd))
            {
                double localMs = target - seg.StartOffsetMs;
                return seg.StartStrokeTimestamp + (ulong)Math.Round(localMs * 1000.0);
            }
        }

        return null;
    }

    private double ClampOffset(double ms)
    {
        if (!double.IsFinite(ms))
            return 0;
        if (ms < 0)
            return 0;
        return DurationMs > 0 ? Math.Min(ms, DurationMs) : ms;
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public string Serialize() => JsonSerializer.Serialize(this, JsonOptions);

    public static AudioSyncTrack? Deserialize(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;
        return JsonSerializer.Deserialize<AudioSyncTrack>(json, JsonOptions);
    }
}
