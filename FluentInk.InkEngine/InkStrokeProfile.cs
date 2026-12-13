using Windows.Foundation;
using Windows.UI.Input.Inking;

namespace FluentInk.InkEngine;

public static class InkStrokeProfile
{
    public const int NeutralPressure = 50;

    public static float AdjustPressure(float pressure, int sensitivity)
    {
        if (sensitivity == NeutralPressure)
            return pressure;
        double exponent = Math.Pow(2, (NeutralPressure - sensitivity) / 50.0);
        return (float)Math.Pow(Math.Clamp(pressure, 0, 1), exponent);
    }

    // Stabilize the stored stroke while leaving the native Windows Ink preview responsive.
    public static InkStroke Apply(InkStroke source, int smoothing, int sensitivity)
    {
        var attributes = source.DrawingAttributes;
        if (attributes.IgnorePressure)
            sensitivity = NeutralPressure;
        if (smoothing == 0 && sensitivity == NeutralPressure)
            return source.Clone();

        var points = source.GetInkPoints();
        var result = new InkPoint[points.Count];
        for (int i = 0; i < points.Count; i++)
        {
            var sample = points[i];
            var position = sample.Position;
            if (smoothing != 0 && i > 0 && i + 1 < points.Count)
                position = Stabilize(points[i - 1].Position, position, points[i + 1].Position, smoothing / 100.0);
            result[i] = new InkPoint(position, AdjustPressure(sample.Pressure, sensitivity),
                sample.TiltX, sample.TiltY, sample.Timestamp);
        }
        var builder = new InkStrokeBuilder();
        builder.SetDefaultDrawingAttributes(attributes);
        return builder.CreateStrokeFromInkPoints(result, source.PointTransform);
    }

    private static Point Stabilize(Point a, Point b, Point c, double strength)
    {
        double ux = b.X - a.X, uy = b.Y - a.Y;
        double vx = c.X - b.X, vy = c.Y - b.Y;
        double dot = ux * vx + uy * vy;
        double span = Math.Sqrt((ux * ux + uy * uy) * (vx * vx + vy * vy));
        if (dot <= 0 || span == 0)
            return b;

        double dx = c.X - a.X, dy = c.Y - a.Y;
        double t = Math.Clamp((ux * dx + uy * dy) / (dx * dx + dy * dy), 0, 1);
        // Preserve sharp turns and keep the position along the stroke's direction.
        double blend = strength * Math.Clamp((dot / span - .25) / .65, 0, 1);
        return new Point(b.X + (a.X + dx * t - b.X) * blend,
            b.Y + (a.Y + dy * t - b.Y) * blend);
    }
}
