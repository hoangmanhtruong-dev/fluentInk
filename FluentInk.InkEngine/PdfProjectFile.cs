using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using Windows.UI.Input.Inking;

namespace FluentInk.InkEngine;

public sealed record PdfProjectPage(
    int? SourceIndex,
    double Width,
    double Height,
    string? Bookmark,
    IReadOnlyList<InkStroke> Strokes,
    IReadOnlyList<byte>? LayerIndices = null
);

public sealed record PdfProjectContent(
    string SourceName,
    int CurrentPage,
    IReadOnlyList<PdfProjectPage> Pages,
    InkLayerState? Layers = null
);

public sealed class PdfProjectAsset : IDisposable
{
    public string SourcePath { get; }
    private readonly FinkProtection? _protection;

    internal PdfProjectAsset(string sourcePath, FinkProtection? protection = null) =>
        (SourcePath, _protection) = (sourcePath, protection);

    public Stream OpenRead() => FinkProtection.OpenRead(SourcePath, _protection);

    public void Dispose()
    {
        _protection?.Dispose();
        File.Delete(SourcePath);
    }
}

public static class PdfProjectFile
{
    private const string ManifestEntry = "pdf-project.json";
    private const string SourceEntry = "assets/source.pdf";
    private const long MaxSourceBytes = 4L * 1024 * 1024 * 1024;
    private const int MaxPages = 20_000;
    private const int MaxStrokes = 1_000_000;
    private const long MaxInkBytes = 256L * 1024 * 1024;
    public const int MaxBookmarkLength = 120;

    private sealed record PageInfo(
        int? SourceIndex,
        double Width,
        double Height,
        string? Bookmark,
        int StrokeCount
    );

    private sealed record Manifest(
        int Version,
        string SourceName,
        int CurrentPage,
        PageInfo[] Pages,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] InkLayerState? Layers = null
    );

    public static bool IsProject(string path, FinkProtection? protection = null)
    {
        using var input = FinkProtection.OpenRead(path, protection);
        using var zip = new ZipArchive(input, ZipArchiveMode.Read);
        return zip.GetEntry(ManifestEntry) != null;
    }

    private static string InkEntry(int index) => $"pages/{index:D5}.ink";

    public static Task SaveAsync(string target, string source, PdfProjectContent content,
        string? previous = null, FinkProtection? protection = null) =>
        SaveAsync(target, () => FinkProtection.OpenFile(source), content, previous, protection);

    public static Task SaveAsync(
        string target, Func<Stream> openSource, PdfProjectContent content,
        string? previous = null, FinkProtection? protection = null) =>
        Task.Run(() =>
        {
            var manifest = new Manifest(
                content.Layers == null ? 1 : 2,
                content.SourceName,
                content.CurrentPage,
                content
                    .Pages.Select(p => new PageInfo(
                        p.SourceIndex,
                        p.Width,
                        p.Height,
                        p.Bookmark,
                        p.Strokes.Count
                    ))
                    .ToArray(),
                content.Layers
            );
            Validate(manifest);
            string temporary = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (
                    var file = new FileStream(
                        temporary,
                        FileMode.CreateNew,
                        FileAccess.Write,
                        FileShare.None
                    )
                )
                {
                    void WriteArchive(Stream stream)
                    {
                        using var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true);
                        using (var metadata = archive.CreateEntry(ManifestEntry).Open())
                            JsonSerializer.Serialize(metadata, manifest);
                        using (var input = openSource())
                        using (
                            var output = archive
                                .CreateEntry(SourceEntry, CompressionLevel.NoCompression)
                                .Open()
                        )
                        {
                            if (input.Length is <= 0 or > MaxSourceBytes)
                                throw new InvalidDataException(
                                    "Dung lượng PDF nguồn nằm ngoài giới hạn dự án."
                                );
                            input.CopyTo(output);
                        }
                        for (int i = 0; i < content.Pages.Count; i++)
                        {
                            var page = content.Pages[i];
                            var strokes = page.Strokes;
                            if (strokes.Count == 0)
                                continue;
                            using var ink = archive
                                .CreateEntry(InkEntry(i), CompressionLevel.Fastest)
                                .Open();
                            VectorCodec.Write(ink, strokes, manifest.Layers?.Layers.Count ?? 0, page.LayerIndices);
                        }
                    }
                    if (protection == null)
                        WriteArchive(file);
                    else
                        protection.Write(file, WriteArchive);
                    file.Flush(true);
                }
                using (var verificationFile = FinkProtection.OpenRead(temporary, protection))
                using (var verification = new ZipArchive(verificationFile, ZipArchiveMode.Read))
                {
                    Entry(verification, ManifestEntry, 8 * 1024 * 1024);
                    if (
                        verification
                            .Entries.Where(entry =>
                                entry.FullName.StartsWith("pages/", StringComparison.Ordinal)
                            )
                            .Sum(entry => entry.Length) > MaxInkBytes
                    )
                        throw new InvalidDataException("Dữ liệu nét PDF vượt giới hạn lưu.");
                }
                FinkFile.Commit(temporary, target, previous);
            }
            finally
            {
                File.Delete(temporary);
            }
        });

    public static Task<(PdfProjectAsset Asset, PdfProjectContent Content)> OpenAsync(
        string path, FinkProtection? protection = null) =>
        Task.Run(() =>
        {
            using var archiveFile = FinkProtection.OpenRead(path, protection);
            using var archive = new ZipArchive(archiveFile, ZipArchiveMode.Read);
            var metadata = Entry(archive, ManifestEntry, 8 * 1024 * 1024);
            Manifest manifest;
            using (var stream = metadata.Open())
                manifest = JsonSerializer.Deserialize<Manifest>(stream)
                    ?? throw new InvalidDataException("Thiếu dữ liệu dự án.");
            Validate(manifest);

            var pages = new PdfProjectPage[manifest.Pages.Length];
            long inkBytes = 0;
            for (int i = 0; i < pages.Length; i++)
            {
                var info = manifest.Pages[i];
                InkStroke[] strokes = [];
                byte[]? indices = null;
                if (info.StrokeCount > 0)
                {
                    var entry = Entry(archive, InkEntry(i), MaxInkBytes - inkBytes);
                    inkBytes += entry.Length;
                    using var ink = entry.Open();
                    strokes = VectorCodec.Read(ink, info.StrokeCount, manifest.Layers?.Layers.Count ?? 0, out indices);
                }
                pages[i] = new(info.SourceIndex, info.Width, info.Height, info.Bookmark, strokes, indices);
            }

            var source = Entry(archive, SourceEntry, MaxSourceBytes);
            if (source.Length == 0)
                throw new InvalidDataException("PDF nguồn bị rỗng.");
            var extracted = Path.Combine(
                Path.GetTempPath(),
                "FluentInk-source-" + Guid.NewGuid().ToString("N") + (protection == null ? ".pdf" : ".cache")
            );
            var assetProtection = protection == null ? null : FinkProtection.Ephemeral();
            try
            {
                using var input = source.Open();
                using var output = new FileStream(
                    extracted,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None
                );
                void CopySource(Stream target)
                {
                    var buffer = new byte[128 * 1024];
                    try
                    {
                        long copied = 0;
                        int read;
                        while ((read = input.Read(buffer)) != 0)
                        {
                            copied += read;
                            if (copied > source.Length)
                                throw new InvalidDataException("Sai dung lượng PDF nguồn.");
                            target.Write(buffer, 0, read);
                        }
                        if (copied != source.Length)
                            throw new InvalidDataException("PDF nguồn bị thiếu dữ liệu.");
                    }
                    finally
                    {
                        if (assetProtection != null)
                            System.Security.Cryptography.CryptographicOperations.ZeroMemory(buffer);
                    }
                }
                if (assetProtection == null)
                    CopySource(output);
                else
                    assetProtection.Write(output, CopySource);
                return (
                    new PdfProjectAsset(extracted, assetProtection),
                    new PdfProjectContent(manifest.SourceName, manifest.CurrentPage, pages, manifest.Layers)
                );
            }
            catch
            {
                assetProtection?.Dispose();
                File.Delete(extracted);
                throw;
            }
        });

    private static ZipArchiveEntry Entry(ZipArchive archive, string name, long limit)
    {
        var entry = archive.GetEntry(name)
            ?? throw new InvalidDataException($"Thiếu thành phần {name}.");
        if (entry.Length > limit)
            throw new InvalidDataException("Thành phần dự án quá lớn.");
        return entry;
    }

    private static void Validate(Manifest manifest)
    {
        if (
            (manifest.Version != 1 && manifest.Version != 2)
            || (manifest.Version == 2) != (manifest.Layers != null)
            || string.IsNullOrWhiteSpace(manifest.SourceName)
            || manifest.SourceName.Length > 255
            || Path.GetFileName(manifest.SourceName) != manifest.SourceName
            || manifest.Pages == null
            || manifest.Pages.Length is < 1 or > MaxPages
            || manifest.CurrentPage < 0
            || manifest.CurrentPage >= manifest.Pages.Length
        )
            throw new InvalidDataException("Định dạng dự án PDF không hợp lệ.");
        if (manifest.Layers != null)
            InkLayers.Validate(manifest.Layers);

        int sourceIndex = 0;
        long strokes = 0;
        foreach (var page in manifest.Pages)
        {
            if (
                page == null
                || !(page.Width is > 0 and <= 1_000_000)
                || !(page.Height is > 0 and <= 1_000_000)
                || page.Bookmark?.Length > MaxBookmarkLength
                || page.StrokeCount < 0
                || (strokes += page.StrokeCount) > MaxStrokes
                || (page.SourceIndex is int index && index != sourceIndex++)
            )
                throw new InvalidDataException("Thông tin trang dự án PDF không hợp lệ.");
        }
        if (sourceIndex == 0)
            throw new InvalidDataException("Dự án thiếu trang PDF nguồn.");
    }
}
