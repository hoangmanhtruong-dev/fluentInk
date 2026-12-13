using System.IO;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace FluentInk.UI;

internal sealed record LibraryEntry(
    string Path, string Kind, int Page, double Zoom, double X, double Y,
    DateTimeOffset LastOpened, bool Pinned)
{
    public string Display => $"{(Pinned ? "★  " : "")}{System.IO.Path.GetFileName(Path)}   ·   {Kind}"
        + (Kind == "Sổ" ? "" : $"   ·   Trang {Page + 1}");
}

internal sealed class LibraryStore(string folder)
{
    private const int HistoryLimit = 5;

    private string EntryPath(string path) => Path.Combine(folder, Key(path) + ".json");

    private static string Key(string path) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            Path.GetFullPath(path).ToUpperInvariant())));

    public LibraryEntry? Find(string path) => Read(EntryPath(path));

    public LibraryEntry[] List() => !Directory.Exists(folder) ? [] : Directory
        .EnumerateFiles(folder, "*.json").Select(Read).OfType<LibraryEntry>()
        .OrderByDescending(entry => entry.Pinned).ThenByDescending(entry => entry.LastOpened)
        .ToArray();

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
            File.Delete(temporary);
        }
    }

    private static string HistoryFolder(string path) => Path.Combine(
        Path.GetDirectoryName(Path.GetFullPath(path))!, ".fluentink-history", Key(path));

    public static string[] Versions(string path)
    {
        var directory = HistoryFolder(path);
        return Directory.Exists(directory)
            ? Directory.GetFiles(directory, "*.fink").Where(path => VersionTime(path).HasValue)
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
            File.Move(temporary, target);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    public static async Task SaveVersioned(string path, Func<string?, Task> save)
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
        {
            try
            {
                foreach (var old in Versions(path).Skip(HistoryLimit))
                    File.Delete(old);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                System.Diagnostics.Trace.TraceWarning("Version history: {0}", ex.Message);
            }
        }
    }
}
