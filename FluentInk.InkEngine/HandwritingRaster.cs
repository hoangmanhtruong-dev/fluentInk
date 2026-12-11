using System.Numerics;
using Microsoft.ML.OnnxRuntime.Tensors;
using Windows.Foundation;
using Windows.UI.Input.Inking;

namespace FluentInk.InkEngine;

internal static class HandwritingRaster
{
    private const int Height = 32;
    private const int MaxWidth = 1536;

    public static DenseTensor<float> Render(
        IReadOnlyList<InkStroke> line,
        Rect bounds,
        CancellationToken cancellationToken
    )
    {
        float scale = (float)
            Math.Min(28 / Math.Max(1, bounds.Height), (MaxWidth - 4) / Math.Max(1, bounds.Width));
        int width = Math.Clamp((int)Math.Ceiling(bounds.Width * scale) + 4, 32, MaxWidth);
        var raster = new float[width * Height];
        Array.Fill(raster, 1);
        float top = (Height - (float)bounds.Height * scale) / 2;
        float left = (width - (float)bounds.Width * scale) / 2;

        Vector2 Pixel(Point world) =>
            new(
                left + (float)(world.X - bounds.X) * scale,
                top + (float)(world.Y - bounds.Y) * scale
            );

        void Draw(Vector2 a, Vector2 b, float radius)
        {
            float margin = radius + .75f;
            int x0 = Math.Max(0, (int)MathF.Floor(Math.Min(a.X, b.X) - margin));
            int y0 = Math.Max(0, (int)MathF.Floor(Math.Min(a.Y, b.Y) - margin));
            int x1 = Math.Min(width - 1, (int)MathF.Ceiling(Math.Max(a.X, b.X) + margin));
            int y1 = Math.Min(Height - 1, (int)MathF.Ceiling(Math.Max(a.Y, b.Y) + margin));
            var delta = b - a;
            float lengthSquared = delta.LengthSquared();
            for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                var p = new Vector2(x + .5f, y + .5f);
                float t =
                    lengthSquared > 0
                        ? Math.Clamp(Vector2.Dot(p - a, delta) / lengthSquared, 0, 1)
                        : 0;
                float distance = Vector2.Distance(p, a + t * delta);
                raster[y * width + x] = Math.Min(
                    raster[y * width + x],
                    Math.Clamp(distance - radius + .5f, 0, 1)
                );
            }
        }

        foreach (var stroke in line)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var segments = stroke.GetRenderingSegments();
            var attributes = stroke.DrawingAttributes;
            float radius = (float)
                Math.Clamp(
                    Math.Min(attributes.Size.Width, attributes.Size.Height) * scale / 2,
                    .65,
                    1.5
                );
            if (segments.Count == 0)
            {
                var samples = stroke.GetInkPoints();
                if (samples.Count == 0)
                    continue;
                var raw = samples[0].Position;
                var world = Vector2.Transform(
                    new Vector2((float)raw.X, (float)raw.Y),
                    stroke.PointTransform
                );
                var dot = Pixel(new Point(world.X, world.Y));
                Draw(dot, dot, Math.Max(1.1f, radius));
                continue;
            }
            var start = Pixel(segments[0].Position);
            // Keep a tapped dot legible at the model's 32-pixel input height.
            if (segments.Count == 1)
                Draw(start, start, Math.Max(1.1f, radius));
            for (int i = 1; i < segments.Count; i++)
            {
                if ((i & 127) == 0)
                    cancellationToken.ThrowIfCancellationRequested();
                var segment = segments[i];
                var end = Pixel(segment.Position);
                if (attributes.FitToCurve)
                {
                    var b = Pixel(segment.BezierControlPoint1);
                    var c = Pixel(segment.BezierControlPoint2);
                    var previous = start;
                    int steps = Math.Clamp(
                        (int)
                            Math.Ceiling(
                                (
                                    Vector2.Distance(start, b)
                                    + Vector2.Distance(b, c)
                                    + Vector2.Distance(c, end)
                                ) / 3
                            ),
                        1,
                        64
                    );
                    for (int j = 1; j <= steps; j++)
                    {
                        float t = j / (float)steps,
                            u = 1 - t;
                        var point =
                            u * u * u * start
                            + 3 * u * u * t * b
                            + 3 * u * t * t * c
                            + t * t * t * end;
                        Draw(previous, point, radius);
                        previous = point;
                    }
                }
                else
                    Draw(start, end, radius);
                start = end;
            }
        }

        var pixels = new float[raster.Length * 3];
        for (int channel = 0; channel < 3; channel++)
            raster.CopyTo(pixels, channel * raster.Length);
        return new DenseTensor<float>(pixels, [1, 3, Height, width]);
    }
}
