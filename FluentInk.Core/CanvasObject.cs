using System.Text.Json.Serialization;
using Windows.Foundation;

namespace FluentInk.Core;

public enum PageFormat
{
    Infinite,
    A4,
    Letter,
    Slide16x9,
}

public enum BoardColor
{
    White,
    Cream,
    ChalkGreen,
    OledBlack,
}

public static class BoardColorInfo
{
    public static bool IsDark(BoardColor color) =>
        color is BoardColor.ChalkGreen or BoardColor.OledBlack;

    public static (byte R, byte G, byte B) SurfaceRgb(BoardColor color) => color switch
    {
        BoardColor.Cream => (253, 248, 236),
        BoardColor.ChalkGreen => (27, 59, 43),
        BoardColor.OledBlack => (0, 0, 0),
        _ => (255, 255, 255),
    };
}

public static class PageFormatSizes
{
    public static Size? SizeOf(PageFormat format) => format switch
    {
        PageFormat.A4 => new Size(210 * 96 / 25.4, 297 * 96 / 25.4),
        PageFormat.Letter => new Size(8.5 * 96, 11 * 96),
        PageFormat.Slide16x9 => new Size(1280, 720),
        _ => null,
    };
}

public enum CanvasObjectKind
{
    Text,
    Image,
}

public sealed record CanvasObject(
    Guid Id,
    CanvasObjectKind Kind,
    double X,
    double Y,
    double Width,
    double Height,
    byte Layer = 0,
    double Rotation = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Text = null,
    double FontSize = 18,
    uint ColorArgb = 0xFF1E2B30,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? AssetName = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? FontFamily = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Bold = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Italic = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Underline = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? LatexSource = null
)
{
    public const int MaxPerPage = 500;
    public const int MaxTextLength = 10_000;
    public const double CoordinateLimit = 30_000_000;

    [JsonIgnore]
    public Rect Bounds => new(X, Y, Width, Height);

    public bool IsValid(int layerCount = 32)
    {
        if (
            Id == Guid.Empty
            || !double.IsFinite(X) || !double.IsFinite(Y)
            || !double.IsFinite(Width) || !double.IsFinite(Height)
            || !double.IsFinite(Rotation) || !double.IsFinite(FontSize)
            || Math.Abs(X) > CoordinateLimit || Math.Abs(Y) > CoordinateLimit
            || Width is < 8 or > 50_000
            || Height is < 8 or > 50_000
            || FontSize is < 6 or > 200
            || Layer >= layerCount
        )
            return false;

        if (LatexSource != null && LatexSource.Length > MaxTextLength)
            return false;

        if (Kind == CanvasObjectKind.Text)
            return (Text == null || Text.Length <= MaxTextLength)
                && (FontFamily == null || FontFamily.Length <= 80);

        if (Kind == CanvasObjectKind.Image)
        {
            if (string.IsNullOrWhiteSpace(AssetName) || AssetName.Length > 80 || Path.GetFileName(AssetName) != AssetName)
                return false;
            var ext = Path.GetExtension(AssetName).ToLowerInvariant();
            return ext is ".png" or ".jpg" or ".jpeg";
        }
        return false;
    }
}

public sealed class CanvasAssetStore
{
    public const long MaxSingleAssetBytes = 20L * 1024 * 1024;
    public const long MaxTotalAssetBytes = 100L * 1024 * 1024;

    private readonly Dictionary<string, byte[]> _assets = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyDictionary<string, byte[]> Items => _assets;

    public long TotalBytes => _assets.Values.Sum(v => (long)v.Length);

    public void Clear() => _assets.Clear();

    public void Load(IReadOnlyDictionary<string, byte[]>? assets)
    {
        _assets.Clear();
        if (assets == null)
            return;
        long total = 0;
        foreach (var (name, bytes) in assets)
        {
            if (!IsValidAssetName(name) || (long)bytes.Length is <= 0 or > MaxSingleAssetBytes)
                throw new InvalidDataException("Tài nguyên ảnh trong tài liệu không hợp lệ.");
            total += bytes.Length;
            if (total > MaxTotalAssetBytes)
                throw new InvalidDataException("Tổng dung lượng ảnh vượt quá giới hạn 100 MiB.");
            _assets[name] = bytes;
        }
    }

    public string AddImage(byte[] bytes, string extension)
    {
        if ((long)bytes.Length is <= 0 or > MaxSingleAssetBytes)
            throw new InvalidDataException("Ảnh vượt quá giới hạn 20 MiB hoặc bị rỗng.");
        if (TotalBytes + bytes.Length > MaxTotalAssetBytes)
            throw new InvalidDataException("Tổng dung lượng ảnh trong tài liệu vượt quá giới hạn 100 MiB.");
        var ext = extension.ToLowerInvariant();
        if (ext is not (".png" or ".jpg" or ".jpeg"))
            throw new InvalidDataException("Chỉ hỗ trợ ảnh PNG hoặc JPEG.");
        var name = $"{Guid.NewGuid():N}{ext}";
        _assets[name] = bytes;
        return name;
    }

    public bool TryGet(string name, out byte[] bytes) => _assets.TryGetValue(name, out bytes!);

    public IReadOnlyDictionary<string, byte[]> Snapshot(IEnumerable<string>? referencedNames = null)
    {
        if (referencedNames == null)
            return new Dictionary<string, byte[]>(_assets, StringComparer.OrdinalIgnoreCase);
        var used = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in referencedNames)
            if (_assets.TryGetValue(name, out var data))
                used[name] = data;
        return used;
    }

    public static bool IsValidAssetName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 80 || Path.GetFileName(name) != name)
            return false;
        var ext = Path.GetExtension(name).ToLowerInvariant();
        return ext is ".png" or ".jpg" or ".jpeg";
    }
}
