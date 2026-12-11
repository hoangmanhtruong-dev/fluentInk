using System.Text.Json.Serialization;
using Windows.Foundation;

namespace FluentInk.InkEngine;

public sealed record CanvasFrame(string Name, double X, double Y, double Width)
{
    public const int Limit = 200;
    public const int NameLimit = 80;
    public const double AspectRatio = 16d / 9;
    public const double MinWidth = 32;
    public const double MaxWidth = 50_000;
    public const double CoordinateLimit = 30_000_000;

    [JsonIgnore]
    public double Height => Width / AspectRatio;

    [JsonIgnore]
    public Rect Bounds => new(X, Y, Width, Height);

    public bool IsValid() =>
        !string.IsNullOrWhiteSpace(Name)
        && Name.Length <= NameLimit
        && double.IsFinite(X)
        && double.IsFinite(Y)
        && Math.Abs(X) <= CoordinateLimit
        && Math.Abs(Y) <= CoordinateLimit
        && Width is >= MinWidth and <= MaxWidth;
}
