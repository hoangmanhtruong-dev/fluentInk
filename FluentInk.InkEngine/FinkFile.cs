using System.IO.Compression;
using System.Text.Json;
using Windows.UI.Input.Inking;

namespace FluentInk.InkEngine;

public sealed record NotebookView(
    string Paper,
    bool A4,
    double Zoom,
    double X,
    double Y,
    [property: System.Text.Json.Serialization.JsonIgnore(
        Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    )]
        IReadOnlyList<CanvasFrame>? Frames = null
);

public sealed record Notebook(NotebookView View, IReadOnlyList<InkStroke> Strokes);

public static class FinkFile
{
    private sealed record Manifest(
        int FormatMajor,
        int FormatMinor,
        string Unit,
        string Ink,
        NotebookView View,
        int StrokeCount
    );

    private const string EntryName = "pages/0001.ink";
    private const int ManifestLimit = 256 * 1024;

    public static Task SaveAsync(
        string path,
        NotebookView view,
        IEnumerable<InkStroke> strokes,
        string? previous = null
    ) => SaveSnapshotAsync(path, view, strokes.ToArray(), previous);

    public static async Task SaveSnapshotAsync(
        string path,
        NotebookView view,
        IReadOnlyList<InkStroke> snapshot,
        string? previous = null
    )
    {
        var frames = view.Frames?.ToArray();
        ValidateFrames(frames);
        var metadata = new Manifest(
            1,
            frames == null ? 1 : 2,
            "DIP",
            EntryName,
            view with
            {
                Frames = frames,
            },
            snapshot.Count
        );
        await Task.Run(() =>
        {
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (
                    var file = new FileStream(
                        temp,
                        FileMode.CreateNew,
                        FileAccess.Write,
                        FileShare.None
                    )
                )
                {
                    using (var archive = new ZipArchive(file, ZipArchiveMode.Create, true))
                    {
                        using (var meta = archive.CreateEntry("manifest.json").Open())
                            JsonSerializer.Serialize(meta, metadata);
                        using var dest = archive
                            .CreateEntry(EntryName, CompressionLevel.SmallestSize)
                            .Open();
                        VectorCodec.Write(dest, snapshot);
                    }
                    file.Flush(true);
                }
                Commit(temp, path, previous);
            }
            finally
            {
                if (File.Exists(temp))
                    File.Delete(temp);
            }
        });
    }

    internal static void Commit(string temporary, string target, string? previous)
    {
        if (previous != null && File.Exists(target))
            File.Replace(temporary, target, previous, ignoreMetadataErrors: false);
        else
            File.Move(temporary, target, overwrite: true);
    }

    public static async Task<Notebook> ReadAsync(string path)
    {
        using var archive = ZipFile.OpenRead(path);
        var meta = archive.GetEntry("manifest.json")
            ?? throw new InvalidDataException("Thiếu manifest.");
        if (meta.Length > ManifestLimit)
            throw new InvalidDataException("Manifest quá lớn.");
        using var stream = meta.Open();
        var m = JsonSerializer.Deserialize<Manifest>(stream);
        if (
            m is not { FormatMajor: 1, Unit: "DIP", View: { } v }
            || (m.Ink != EntryName && m.Ink != "pages/0001.isf")
            || m.StrokeCount is < 0 or > 1_000_000
            || !double.IsFinite(v.Zoom)
            || v.Zoom is < 0.125 or > 8
            || !double.IsFinite(v.X)
            || !double.IsFinite(v.Y)
            || Math.Abs(v.X) > 100_000_000
            || Math.Abs(v.Y) > 100_000_000
        )
            throw new InvalidDataException("Định dạng sổ không hợp lệ.");
        ValidateFrames(v.Frames);
        var entry = archive.GetEntry(m.Ink) ?? throw new InvalidDataException("Thiếu dữ liệu nét.");
        if (entry.Length > 256L * 1024 * 1024)
            throw new InvalidDataException("Trang mực quá lớn.");
        if (m.Ink == EntryName)
        {
            using var packed = entry.Open();
            var decoded = await Task.Run(() => VectorCodec.Read(packed, m.StrokeCount));
            return new Notebook(v, decoded);
        }
        var container = new InkStrokeContainer();
        if (entry.Length > 0)
        {
            using var zipped = entry.Open();
            using var bytes = new MemoryStream();
            await zipped.CopyToAsync(bytes);
            bytes.Position = 0;
            using var input = bytes.AsInputStream();
            await container.LoadAsync(input);
        }
        var strokes = container.GetStrokes().ToArray();
        if (strokes.Length != m.StrokeCount)
            throw new InvalidDataException("Sai số lượng nét.");
        return new Notebook(v, strokes);
    }

    private static void ValidateFrames(IReadOnlyList<CanvasFrame>? frames)
    {
        if (
            frames != null
            && (frames.Count > CanvasFrame.Limit || frames.Any(f => f == null || !f.IsValid()))
        )
            throw new InvalidDataException("Khung trình chiếu không hợp lệ.");
    }
}
