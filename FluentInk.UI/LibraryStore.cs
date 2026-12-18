using System.IO;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FluentInk.UI;

internal sealed record LibraryEntry(
    string Path, string Kind, int Page, double Zoom, double X, double Y,
    DateTimeOffset LastOpened, bool Pinned,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Folder = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string[]? Tags = null)
{
    public string Display
    {
        get
        {
            var sb = new StringBuilder();
            if (Pinned) sb.Append("★  ");
            sb.Append(System.IO.Path.GetFileName(Path));
            sb.Append("   ·   ").Append(Kind);
            if (Kind != "Sổ" && Kind != "Notebook")
                sb.Append($"   ·   {Page + 1}");
            if (!string.IsNullOrWhiteSpace(Folder))
                sb.Append($"   ·   [{Folder}]");
            if (Tags is { Length: > 0 })
                sb.Append("   ·   ").Append(string.Join(", ", Tags.Select(t => "#" + t)));
            return sb.ToString();
        }
    }
}

internal enum LibraryFilterKind
{
    All,
    Pinned,
    Notebook,
    Pdf,
    Folder,
}

internal sealed record SnapshotMeta(
    string FileName,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Note,
    bool IsManual,
    DateTimeOffset CreatedUtc
);

internal sealed class LibraryStore(string folder)
{
    public const int DefaultHistoryLimit = 5;

    private string EntryPath(string path) => Path.Combine(folder, Key(path) + ".json");

    private static string Key(string path) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            Path.GetFullPath(path).ToUpperInvariant())));

    public LibraryEntry? Find(string path) => Read(EntryPath(path));

    public LibraryEntry[] List() => !Directory.Exists(folder) ? [] : Directory
        .EnumerateFiles(folder, "*.json").Select(Read).OfType<LibraryEntry>()
        .OrderByDescending(entry => entry.Pinned).ThenByDescending(entry => entry.LastOpened)
        .ToArray();

    public void Delete(string path)
    {
        var target = EntryPath(path);
        if (File.Exists(target))
            File.Delete(target);
    }

    public int ClearRecent()
    {
        if (!Directory.Exists(folder))
            return 0;
        int removed = 0;
        foreach (var file in Directory.EnumerateFiles(folder, "*.json"))
        {
            var entry = Read(file);
            if (entry != null && !entry.Pinned)
            {
                try
                {
                    File.Delete(file);
                    removed++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
        return removed;
    }

    public static bool IsNotebookKind(string? kind) =>
        string.Equals(kind, "Sổ", StringComparison.OrdinalIgnoreCase)
        || string.Equals(kind, "Notebook", StringComparison.OrdinalIgnoreCase);

    public static LibraryEntry[] FilterEntries(
        LibraryEntry[] all,
        LibraryFilterKind filter,
        string? activeFolder,
        string query
    )
    {
        string q = query?.Trim() ?? "";
        return all.Where(entry =>
        {
            switch (filter)
            {
                case LibraryFilterKind.Pinned when !entry.Pinned:
                    return false;
                case LibraryFilterKind.Notebook when !IsNotebookKind(entry.Kind):
                    return false;
                case LibraryFilterKind.Pdf when IsNotebookKind(entry.Kind):
                    return false;
                case LibraryFilterKind.Folder when !string.Equals(entry.Folder, activeFolder, StringComparison.CurrentCultureIgnoreCase):
                    return false;
            }
            if (q.Length == 0)
                return true;
            return Path.GetFileName(entry.Path).Contains(q, StringComparison.CurrentCultureIgnoreCase)
                || (entry.Folder?.Contains(q, StringComparison.CurrentCultureIgnoreCase) == true)
                || (entry.Tags?.Any(t => t.Contains(q, StringComparison.CurrentCultureIgnoreCase)) == true);
        }).ToArray();
    }

    public static string FormatFileSize(long bytes)
    {
        if (bytes < 1024)
            return $"{bytes} B";
        if (bytes < 1024 * 1024)
            return $"{bytes / 1024.0:F1} KB";
        return $"{bytes / (1024.0 * 1024.0):F2} MB";
    }

    public int CleanMissing()
    {
        if (!Directory.Exists(folder))
            return 0;
        int removed = 0;
        foreach (var file in Directory.EnumerateFiles(folder, "*.json"))
        {
            var entry = Read(file);
            if (entry == null || !File.Exists(entry.Path))
            {
                try
                {
                    File.Delete(file);
                    removed++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
        return removed;
    }

    private static LibraryEntry? Read(string path)
    {
        try
        {
            var entry = JsonSerializer.Deserialize<LibraryEntry>(File.ReadAllText(path));
            return entry is { Page: >= 0, Zoom: >= .125 and <= 8 }
                && double.IsFinite(entry.X) && double.IsFinite(entry.Y)
                && !string.IsNullOrWhiteSpace(entry.Path)
                && Path.IsPathFullyQualified(entry.Path) ? entry : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public void Save(LibraryEntry entry)
    {
        Directory.CreateDirectory(folder);
        var target = EntryPath(entry.Path);
        var temporary = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew))
            {
                JsonSerializer.Serialize(stream, entry);
                stream.Flush(true);
            }
            File.Move(temporary, target, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }

    private static string HistoryFolder(string path) => Path.Combine(
        Path.GetDirectoryName(Path.GetFullPath(path))!, ".fluentink-history", Key(path));

    public static string SnapshotNotesPath(string path) => Path.Combine(HistoryFolder(path), "snapshot-notes.json");

    public static Dictionary<string, SnapshotMeta> ReadSnapshotNotes(string path)
    {
        var result = new Dictionary<string, SnapshotMeta>(StringComparer.OrdinalIgnoreCase);
        var notesPath = SnapshotNotesPath(path);
        if (!File.Exists(notesPath))
            return result;
        try
        {
            var items = JsonSerializer.Deserialize<List<SnapshotMeta>>(File.ReadAllText(notesPath));
            if (items != null)
            {
                foreach (var item in items)
                {
                    if (!string.IsNullOrWhiteSpace(item.FileName))
                        result[item.FileName] = item;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
        }
        return result;
    }

    private static void SaveSnapshotNotes(string path, Dictionary<string, SnapshotMeta> notes)
    {
        var notesPath = SnapshotNotesPath(path);
        var dir = Path.GetDirectoryName(notesPath)!;
        Directory.CreateDirectory(dir);
        var temporary = notesPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, notes.Values.OrderByDescending(n => n.CreatedUtc).ToList());
                stream.Flush(true);
            }
            File.Move(temporary, notesPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }

    public static string CreateManualSnapshot(string path, string? note = null, int maxVersions = DefaultHistoryLimit)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException("Source file not found for snapshot.", path);
        var directory = HistoryFolder(path);
        Directory.CreateDirectory(directory);
        var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fffffff", CultureInfo.InvariantCulture);
        var snapshotPath = Path.Combine(directory, $"{stamp}-{Guid.NewGuid():N}.fink");
        RestoreCopy(path, snapshotPath);

        string? cleanNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (cleanNote is { Length: > 160 })
            cleanNote = cleanNote[..160];

        var notes = ReadSnapshotNotes(path);
        string fileName = Path.GetFileName(snapshotPath);
        notes[fileName] = new SnapshotMeta(fileName, cleanNote, IsManual: true, DateTimeOffset.UtcNow);
        SaveSnapshotNotes(path, notes);

        PruneVersions(path, maxVersions);
        return snapshotPath;
    }

    private static void PruneVersions(string path, int maxVersions)
    {
        int limit = Math.Clamp(maxVersions, 1, 50);
        try
        {
            var all = Versions(path);
            foreach (var old in all.Skip(limit))
                File.Delete(old);

            var remaining = new HashSet<string>(
                all.Take(limit).Select(Path.GetFileName).OfType<string>(),
                StringComparer.OrdinalIgnoreCase);
            var notes = ReadSnapshotNotes(path);
            if (notes.Count > 0)
            {
                bool changed = false;
                foreach (var key in notes.Keys.ToList())
                {
                    if (!remaining.Contains(key))
                    {
                        notes.Remove(key);
                        changed = true;
                    }
                }
                if (changed)
                    SaveSnapshotNotes(path, notes);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            System.Diagnostics.Trace.TraceWarning("Version history: {0}", ex.Message);
        }
    }

    public static string[] Versions(string path)
    {
        var directory = HistoryFolder(path);
        return Directory.Exists(directory)
            ? Directory.GetFiles(directory, "*.fink").Where(p => VersionTime(p).HasValue)
                .OrderByDescending(Path.GetFileName, StringComparer.Ordinal).ToArray()
            : [];
    }

    public static DateTime? VersionTime(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        return name.Length == 56 && name[23] == '-' && Guid.TryParseExact(name[24..], "N", out _)
            && DateTime.TryParseExact(name[..23], "yyyyMMdd-HHmmss-fffffff",
                CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time)
            ? time : null;
    }

    public static void RestoreCopy(string source, string target)
    {
        var temporary = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var input = File.OpenRead(source))
            using (var output = new FileStream(temporary, FileMode.CreateNew))
            {
                input.CopyTo(output);
                output.Flush(true);
            }
            File.Move(temporary, target, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }

    public static async Task SaveVersioned(string path, Func<string?, Task> save, int maxVersions = DefaultHistoryLimit)
    {
        string? backup = null;
        if (File.Exists(path))
        {
            var directory = HistoryFolder(path);
            Directory.CreateDirectory(directory);
            var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fffffff", CultureInfo.InvariantCulture);
            backup = Path.Combine(directory, $"{stamp}-{Guid.NewGuid():N}.fink");
        }
        await save(backup);
        if (backup != null)
            PruneVersions(path, maxVersions);
    }
}
