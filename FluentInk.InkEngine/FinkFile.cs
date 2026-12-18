using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using FluentInk.Core;
using Windows.UI.Input.Inking;

namespace FluentInk.InkEngine;

public sealed record NotebookView(
    string Paper,
    bool A4,
    double Zoom,
    double X,
    double Y,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        IReadOnlyList<CanvasFrame>? Frames = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        string? PageFormat = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        int? CurrentPage = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        int? PageCount = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        string? BoardColor = null
);

public sealed record NotebookPageData(
    IReadOnlyList<InkStroke> Strokes,
    IReadOnlyList<byte>? LayerIndices = null,
    IReadOnlyList<CanvasObject>? Objects = null,
    string? Paper = null
);

public sealed record Notebook(
    NotebookView View,
    IReadOnlyList<InkStroke> Strokes,
    InkLayerState? Layers = null,
    IReadOnlyList<byte>? LayerIndices = null,
    IReadOnlyList<CanvasObject>? Objects = null,
    IReadOnlyDictionary<string, byte[]>? Assets = null,
    IReadOnlyList<NotebookPageData>? Pages = null,
    AudioSyncTrack? AudioTrack = null,
    byte[]? AudioBytes = null
);

public static class FinkFile
{
    public const int MaxPages = 500;
    public const long MaxEmbeddedAudioBytes = 25L * 1024 * 1024;
    private const string EntryName = "pages/0001.ink";
    private const string ImagePrefix = "assets/images/";
    private const string AudioMetaEntry = "audio/track.json";
    private const string AudioDataPrefix = "audio/";
    private const int ManifestLimit = 8 * 1024 * 1024;

    private sealed record PageManifest(
        int StrokeCount,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
            IReadOnlyList<CanvasObject>? Objects = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
            string? Paper = null
    );

    private sealed record Manifest(
        int FormatMajor,
        int FormatMinor,
        string Unit,
        string Ink,
        NotebookView View,
        int StrokeCount,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] InkLayerState? Layers = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PageManifest[]? Pages = null
    );

    private static string PageEntry(int index) => $"pages/{index + 1:D4}.ink";

    public static Task SaveAsync(
        string path,
        NotebookView view,
        IEnumerable<InkStroke> strokes,
        string? previous = null,
        InkLayerState? layers = null,
        IReadOnlyList<byte>? layerIndices = null,
        FinkProtection? protection = null,
        IReadOnlyList<CanvasObject>? objects = null,
        IReadOnlyDictionary<string, byte[]>? assets = null,
        IReadOnlyList<NotebookPageData>? pages = null,
        AudioSyncTrack? audioTrack = null,
        byte[]? audioBytes = null
    ) => SaveSnapshotAsync(
        path,
        view,
        strokes is InkDocument.StrokeSnapshot snapshot ? snapshot : strokes.ToArray(),
        previous,
        layers,
        layerIndices,
        protection,
        objects,
        assets,
        pages,
        audioTrack,
        audioBytes
    );

    public static async Task SaveSnapshotAsync(
        string path,
        NotebookView view,
        IReadOnlyList<InkStroke> snapshot,
        string? previous = null,
        InkLayerState? layers = null,
        IReadOnlyList<byte>? layerIndices = null,
        FinkProtection? protection = null,
        IReadOnlyList<CanvasObject>? objects = null,
        IReadOnlyDictionary<string, byte[]>? assets = null,
        IReadOnlyList<NotebookPageData>? pages = null,
        AudioSyncTrack? audioTrack = null,
        byte[]? audioBytes = null
    )
    {
        var frames = view.Frames?.ToArray();
        ValidateFrames(frames);
        if (layers != null)
            InkLayers.Validate(layers);

        int layerCount = layers?.Layers.Count ?? 1;
        bool hasLockedLayer = layers?.Layers.Any(l => l.Locked) == true;
        bool hasMultiPages = pages is { Count: > 1 };
        bool hasObjects = (objects is { Count: > 0 }) || (pages?.Any(p => p.Objects is { Count: > 0 }) == true);
        bool hasV3View = view.PageFormat != null || view.CurrentPage != null || view.PageCount != null || view.BoardColor != null;
        bool hasAudio = audioTrack != null && (!string.IsNullOrWhiteSpace(audioTrack.AudioFileName) || audioTrack.Segments.Count > 0 || audioTrack.Anchors.Count > 0);
        bool useV4 = hasMultiPages || hasObjects || hasV3View || hasLockedLayer || hasAudio;

        IReadOnlyList<NotebookPageData> pageList = pages is { Count: > 0 }
            ? pages
            : [new NotebookPageData(snapshot, layerIndices, objects is { Count: > 0 } ? objects : null)];

        if (pageList.Count > MaxPages)
            throw new InvalidDataException("Số trang sổ vượt quá giới hạn.");

        var referencedAssets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long totalStrokes = 0;
        var pageManifests = new PageManifest[pageList.Count];
        for (int i = 0; i < pageList.Count; i++)
        {
            var page = pageList[i];
            totalStrokes += page.Strokes.Count;
            if (page.Objects != null)
            {
                if (page.Objects.Count > CanvasObject.MaxPerPage)
                    throw new InvalidDataException("Quá nhiều đối tượng trên một trang.");
                foreach (var obj in page.Objects)
                {
                    if (obj == null || !obj.IsValid(layerCount))
                        throw new InvalidDataException("Đối tượng trên trang không hợp lệ.");
                    if (obj.Kind == CanvasObjectKind.Image && obj.AssetName != null)
                        referencedAssets.Add(obj.AssetName);
                }
            }
            pageManifests[i] = new PageManifest(
                page.Strokes.Count,
                page.Objects is { Count: > 0 } ? page.Objects.ToArray() : null,
                page.Paper
            );
        }

        if (totalStrokes > 1_000_000)
            throw new InvalidDataException("Quá nhiều nét trong một sổ.");

        if (referencedAssets.Count > 0)
        {
            long assetBytes = 0;
            foreach (var name in referencedAssets)
            {
                if (assets == null || !assets.TryGetValue(name, out var bytes) || (long)bytes.Length is <= 0 or > CanvasAssetStore.MaxSingleAssetBytes)
                    throw new InvalidDataException("Thiếu hoặc sai dữ liệu ảnh trong sổ.");
                assetBytes += bytes.Length;
                if (assetBytes > CanvasAssetStore.MaxTotalAssetBytes)
                    throw new InvalidDataException("Tổng dung lượng ảnh vượt giới hạn.");
            }
        }

        int minor = useV4 ? 4 : (layers != null ? 3 : frames == null ? 1 : 2);
        var metadata = new Manifest(
            1,
            minor,
            "DIP",
            EntryName,
            view with { Frames = frames },
            (int)totalStrokes,
            layers,
            useV4 ? pageManifests : null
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
                    void WriteArchive(Stream stream)
                    {
                        using var archive = new ZipArchive(stream, ZipArchiveMode.Create, true);
                        using (var meta = archive.CreateEntry("manifest.json").Open())
                            JsonSerializer.Serialize(meta, metadata);

                        if (!useV4)
                        {
                            using var dest = archive
                                .CreateEntry(EntryName, CompressionLevel.SmallestSize)
                                .Open();
                            VectorCodec.Write(dest, snapshot, layers?.Layers.Count ?? 0, layerIndices);
                        }
                        else
                        {
                            for (int i = 0; i < pageList.Count; i++)
                            {
                                var page = pageList[i];
                                if (i > 0 && page.Strokes.Count == 0)
                                    continue;
                                using var dest = archive
                                    .CreateEntry(PageEntry(i), CompressionLevel.SmallestSize)
                                    .Open();
                                VectorCodec.Write(dest, page.Strokes, layers?.Layers.Count ?? 0, page.LayerIndices);
                            }
                            if (assets != null)
                            {
                                foreach (var name in referencedAssets)
                                {
                                    var bytes = assets[name];
                                    using var img = archive
                                        .CreateEntry(ImagePrefix + name, CompressionLevel.NoCompression)
                                        .Open();
                                    img.Write(bytes, 0, bytes.Length);
                                }
                            }
                            if (hasAudio && audioTrack != null)
                            {
                                var trackBytes = Encoding.UTF8.GetBytes(audioTrack.Serialize());
                                using (var metaStream = archive.CreateEntry(AudioMetaEntry, CompressionLevel.Fastest).Open())
                                    metaStream.Write(trackBytes, 0, trackBytes.Length);

                                var safeAudioName = Path.GetFileName(audioTrack.AudioFileName);
                                if (!string.IsNullOrWhiteSpace(safeAudioName)
                                    && audioBytes != null
                                    && (long)audioBytes.Length is > 0 and <= MaxEmbeddedAudioBytes)
                                {
                                    using var audioStream = archive
                                        .CreateEntry(AudioDataPrefix + safeAudioName, CompressionLevel.Fastest)
                                        .Open();
                                    audioStream.Write(audioBytes, 0, audioBytes.Length);
                                }
                            }
                        }
                    }
                    if (protection == null)
                        WriteArchive(file);
                    else
                        protection.Write(file, WriteArchive);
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

    public static async Task<Notebook> ReadAsync(string path, FinkProtection? protection = null)
    {
        using var inputFile = FinkProtection.OpenRead(path, protection);
        using var archive = new ZipArchive(inputFile, ZipArchiveMode.Read);
        var meta = archive.GetEntry("manifest.json")
            ?? throw new InvalidDataException("Thiếu manifest.");
        if (meta.Length > ManifestLimit)
            throw new InvalidDataException("Manifest quá lớn.");
        using var stream = meta.Open();
        var m = JsonSerializer.Deserialize<Manifest>(stream);
        if (
            m is not { FormatMajor: 1, Unit: "DIP", View: { } v }
            || m.FormatMinor is < 1 or > 4
            || (m.Ink != EntryName && m.Ink != "pages/0001.isf")
            || (m.Layers != null && (m.FormatMinor < 3 || m.Ink != EntryName))
            || (m.FormatMinor == 3 && m.Layers == null)
            || (m.FormatMinor == 4 && (m.Pages == null || m.Pages.Length is < 1 or > MaxPages || m.Ink != EntryName))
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
        if (m.Layers != null)
            InkLayers.Validate(m.Layers);

        if (m.FormatMinor == 4 && m.Pages != null)
        {
            return await Task.Run(() => ReadV4Notebook(archive, m, v));
        }

        var entry = archive.GetEntry(m.Ink) ?? throw new InvalidDataException("Thiếu dữ liệu nét.");
        if (entry.Length > 256L * 1024 * 1024)
            throw new InvalidDataException("Trang mực quá lớn.");
        if (m.Ink == EntryName)
        {
            using var packed = entry.Open();
            return await Task.Run(() =>
            {
                var decoded = VectorCodec.Read(packed, m.StrokeCount, m.Layers?.Layers.Count ?? 0, out var indices);
                return new Notebook(v, decoded, m.Layers, indices);
            });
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

    private static Notebook ReadV4Notebook(ZipArchive archive, Manifest m, NotebookView v)
    {
        var pageDefs = m.Pages!;
        int layerCount = m.Layers?.Layers.Count ?? 1;
        long totalStrokes = 0;
        var pages = new NotebookPageData[pageDefs.Length];
        var referencedAssets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < pageDefs.Length; i++)
        {
            var def = pageDefs[i];
            if (def == null || def.StrokeCount < 0)
                throw new InvalidDataException("Thông tin trang sổ không hợp lệ.");
            totalStrokes += def.StrokeCount;
            if (totalStrokes > 1_000_000)
                throw new InvalidDataException("Quá nhiều nét trong sổ.");

            if (def.Objects != null)
            {
                if (def.Objects.Count > CanvasObject.MaxPerPage)
                    throw new InvalidDataException("Quá nhiều đối tượng trên một trang.");
                foreach (var obj in def.Objects)
                {
                    if (obj == null || !obj.IsValid(layerCount))
                        throw new InvalidDataException("Đối tượng trên trang không hợp lệ.");
                    if (obj.Kind == CanvasObjectKind.Image && obj.AssetName != null)
                        referencedAssets.Add(obj.AssetName);
                }
            }

            InkStroke[] strokes = [];
            byte[]? indices = null;
            var entry = archive.GetEntry(PageEntry(i));
            if (def.StrokeCount > 0 || i == 0)
            {
                if (entry == null)
                {
                    if (def.StrokeCount > 0)
                        throw new InvalidDataException("Thiếu dữ liệu nét trang.");
                }
                else
                {
                    if (entry.Length > 256L * 1024 * 1024)
                        throw new InvalidDataException("Trang mực quá lớn.");
                    using var packed = entry.Open();
                    strokes = VectorCodec.Read(packed, def.StrokeCount, m.Layers?.Layers.Count ?? 0, out indices);
                }
            }
            pages[i] = new NotebookPageData(strokes, indices, def.Objects, def.Paper);
        }

        if (totalStrokes != m.StrokeCount)
            throw new InvalidDataException("Sai tổng số lượng nét.");

        Dictionary<string, byte[]>? assets = null;
        if (referencedAssets.Count > 0)
        {
            assets = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            long totalAssetBytes = 0;
            foreach (var name in referencedAssets)
            {
                if (!CanvasAssetStore.IsValidAssetName(name))
                    throw new InvalidDataException("Tên ảnh không hợp lệ.");
                var assetEntry = archive.GetEntry(ImagePrefix + name)
                    ?? throw new InvalidDataException($"Thiếu ảnh {name}.");
                if (assetEntry.Length is <= 0 or > CanvasAssetStore.MaxSingleAssetBytes)
                    throw new InvalidDataException("Dung lượng ảnh không hợp lệ.");
                totalAssetBytes += assetEntry.Length;
                if (totalAssetBytes > CanvasAssetStore.MaxTotalAssetBytes)
                    throw new InvalidDataException("Tổng dung lượng ảnh vượt giới hạn.");
                using var s = assetEntry.Open();
                using var ms = new MemoryStream((int)assetEntry.Length);
                s.CopyTo(ms);
                if (ms.Length != assetEntry.Length)
                    throw new InvalidDataException("Dữ liệu ảnh bị thiếu.");
                assets[name] = ms.ToArray();
            }
        }

        var (audioTrack, audioBytes) = ReadAudioEntries(archive);

        return new Notebook(
            v,
            pages[0].Strokes,
            m.Layers,
            pages[0].LayerIndices,
            pages[0].Objects,
            assets,
            pages,
            audioTrack,
            audioBytes
        );
    }

    private static (AudioSyncTrack? Track, byte[]? Bytes) ReadAudioEntries(ZipArchive archive)
    {
        var metaEntry = archive.GetEntry(AudioMetaEntry);
        if (metaEntry == null || metaEntry.Length <= 0 || metaEntry.Length > 2L * 1024 * 1024)
            return (null, null);

        using var ms = new MemoryStream((int)metaEntry.Length);
        using (var s = metaEntry.Open())
            s.CopyTo(ms);
        var json = Encoding.UTF8.GetString(ms.ToArray());
        var track = AudioSyncTrack.Deserialize(json);
        if (track == null)
            return (null, null);

        byte[]? audioBytes = null;
        var safeName = Path.GetFileName(track.AudioFileName);
        if (!string.IsNullOrWhiteSpace(safeName) && safeName == track.AudioFileName)
        {
            var dataEntry = archive.GetEntry(AudioDataPrefix + safeName);
            if (dataEntry != null && dataEntry.Length > 0 && dataEntry.Length <= MaxEmbeddedAudioBytes)
            {
                using var audioMs = new MemoryStream((int)dataEntry.Length);
                using var audioStream = dataEntry.Open();
                audioStream.CopyTo(audioMs);
                audioBytes = audioMs.ToArray();
            }
        }
        return (track, audioBytes);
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
