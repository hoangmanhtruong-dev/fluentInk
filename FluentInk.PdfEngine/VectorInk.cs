using System.Numerics;
using System.Text;
using Windows.Foundation;
using Windows.UI.Input.Inking;

namespace FluentInk.PdfEngine;

internal static class VectorInk
{
    internal static void Append(StringBuilder pdf, InkStroke stroke, Func<Vector2, Vector2> toPdf)
    {
        var attr = stroke.DrawingAttributes;
        var segments = stroke.GetRenderingSegments();
        if (segments.Count == 0)
            return;
        Vector2[] tip =
            attr.PenTip == PenTipShape.Rectangle
                ? [new(-1, -1), new(1, -1), new(1, 1), new(-1, 1)]
                : Enumerable
                    .Range(0, 12)
                    .Select(i => new Vector2(
                        MathF.Cos(i * MathF.Tau / 12),
                        MathF.Sin(i * MathF.Tau / 12)
                    ))
                    .ToArray();
        for (int i = 0; i < tip.Length; i++)
            tip[i] = Vector2.TransformNormal(
                Vector2.Transform(
                    tip[i] * new Vector2((float)attr.Size.Width / 2, (float)attr.Size.Height / 2),
                    attr.PenTipTransform
                ),
                stroke.PointTransform
            );
        // Preserve the winding of the swept outlines even if the nib was mirrored.
        if (attr.PenTipTransform.GetDeterminant() * stroke.PointTransform.GetDeterminant() < 0)
            Array.Reverse(tip);

        static Vector2 V(Point p) => new((float)p.X, (float)p.Y);
        Vector2[] Stamp(Vector2 center, float pressure)
        {
            float scale = attr.IgnorePressure ? 1 : Math.Max(.1f, 2 * pressure);
            return tip.Select(p => center + p * scale).ToArray();
        }
        void Polygon(IEnumerable<Vector2> vertices)
        {
            bool first = true;
            foreach (var vertex in vertices)
            {
                // Windows Ink returns rendering segment positions in transformed document coordinates.
                var p = toPdf(vertex);
                pdf.Append(
                    FormattableString.Invariant($"{p.X:0.###} {p.Y:0.###} {(first ? "m" : "l")}\n")
                );
                first = false;
            }
            pdf.AppendLine("h");
        }

        var previous = segments[0];
        var last = Stamp(V(previous.Position), previous.Pressure);
        Polygon(last);
        for (int i = 1; i < segments.Count; i++)
        {
            var segment = segments[i];
            var a = V(previous.Position);
            var b = V(segment.BezierControlPoint1);
            var c = V(segment.BezierControlPoint2);
            var d = V(segment.Position);
            float length = Vector2.Distance(a, b) + Vector2.Distance(b, c) + Vector2.Distance(c, d);
            int steps = attr.FitToCurve ? Math.Clamp((int)Math.Ceiling(length / 5), 1, 64) : 1;
            for (int j = 1; j <= steps; j++)
            {
                float t = j / (float)steps,
                    u = 1 - t;
                var center = attr.FitToCurve
                    ? u * u * u * a + 3 * u * u * t * b + 3 * u * t * t * c + t * t * t * d
                    : d;
                var next = Stamp(
                    center,
                    previous.Pressure + (segment.Pressure - previous.Pressure) * t
                );
                Polygon(Hull(last.Concat(next)));
                last = next;
            }
            previous = segment;
        }
        // A single fill keeps partially transparent ink from darkening where the outline overlaps.
        pdf.AppendLine("f");
    }

    private static IEnumerable<Vector2> Hull(IEnumerable<Vector2> points)
    {
        var sorted = points.Distinct().OrderBy(p => p.X).ThenBy(p => p.Y).ToArray();
        var hull = new List<Vector2>();
        void Add(Vector2 p, int floor)
        {
            while (hull.Count >= floor)
            {
                var a = hull[^1] - hull[^2];
                var b = p - hull[^1];
                if (a.X * b.Y - a.Y * b.X > 0)
                    break;
                hull.RemoveAt(hull.Count - 1);
            }
            hull.Add(p);
        }
        foreach (var p in sorted)
            Add(p, 2);
        int lower = hull.Count + 1;
        for (int i = sorted.Length - 2; i >= 0; i--)
            Add(sorted[i], lower);
        return hull;
    }
}
