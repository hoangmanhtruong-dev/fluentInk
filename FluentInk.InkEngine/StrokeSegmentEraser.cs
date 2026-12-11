using System.Numerics;
using Windows.Foundation;
using Windows.UI.Input.Inking;

namespace FluentInk.InkEngine;

/// <summary>Splits an ink stroke at the intersection with a swept circular eraser.</summary>
internal static class StrokeSegmentEraser
{
    public static InkStroke[]? Cut(InkStroke stroke, Point start, Point end, double radius)
    {
        var points = stroke.GetInkPoints();
        if (points.Count == 0)
            return null;
        var attributes = stroke.DrawingAttributes;
        var transform = stroke.PointTransform;
        var nibTransform = attributes.PenTipTransform * transform;
        var across = Vector2.TransformNormal(
            new Vector2((float)attributes.Size.Width / 2, 0),
            nibTransform
        );
        var down = Vector2.TransformNormal(
            new Vector2(0, (float)attributes.Size.Height / 2),
            nibTransform
        );
        double nib =
            attributes.PenTip == PenTipShape.Rectangle
                ? Math.Max((across + down).Length(), (across - down).Length())
                : Math.Max(across.Length(), down.Length());

        Point World(InkPoint p) =>
            new(
                p.Position.X * transform.M11 + p.Position.Y * transform.M21 + transform.M31,
                p.Position.X * transform.M12 + p.Position.Y * transform.M22 + transform.M32
            );
        double Pressure(InkPoint p) => attributes.IgnorePressure ? 1 : Math.Max(.1, 2 * p.Pressure);
        if (points.Count == 1)
        {
            var p = World(points[0]);
            return Intersect(p, p, start, end, radius + nib * Pressure(points[0])) != null
                ? []
                : null;
        }

        InkStrokeBuilder? builder = null;
        var fragments = new List<InkStroke>();
        var kept = new List<InkPoint>();
        bool changed = false;
        void Append(InkPoint p)
        {
            if (kept.Count == 0 || kept[^1].Position != p.Position)
                kept.Add(p);
        }
        void Flush()
        {
            if (kept.Count >= 2)
            {
                if (builder == null)
                {
                    builder = new InkStrokeBuilder();
                    builder.SetDefaultDrawingAttributes(attributes);
                }
                fragments.Add(builder.CreateStrokeFromInkPoints(kept, transform));
            }
            kept.Clear();
        }

        var a = points[0];
        var worldA = World(a);
        for (int i = 1; i < points.Count; ++i)
        {
            var b = points[i];
            var worldB = World(b);
            var cut = Intersect(
                worldA,
                worldB,
                start,
                end,
                radius + nib * Math.Max(Pressure(a), Pressure(b))
            );
            if (cut is { } inside && inside.End - inside.Start > .000001)
            {
                changed = true;
                if (inside.Start > .000001)
                {
                    Append(a);
                    Append(Interpolate(a, b, inside.Start));
                }
                Flush();
                if (inside.End < .999999)
                {
                    Append(Interpolate(a, b, inside.End));
                    Append(b);
                }
            }
            else
            {
                Append(a);
                Append(b);
            }
            a = b;
            worldA = worldB;
        }
        if (!changed)
            return null;
        Flush();
        return fragments.ToArray();
    }

    private static InkPoint Interpolate(InkPoint a, InkPoint b, double t)
    {
        static double Lerp(double x, double y, double t) => x + (y - x) * t;
        // Interpolate only the timestamp difference to retain precision for large clocks.
        ulong stamp =
            a.Timestamp <= b.Timestamp
                ? a.Timestamp + (ulong)((b.Timestamp - a.Timestamp) * t)
                : a.Timestamp - (ulong)((a.Timestamp - b.Timestamp) * t);
        return new InkPoint(
            new Point(Lerp(a.Position.X, b.Position.X, t), Lerp(a.Position.Y, b.Position.Y, t)),
            (float)Lerp(a.Pressure, b.Pressure, t),
            (float)Lerp(a.TiltX, b.TiltX, t),
            (float)Lerp(a.TiltY, b.TiltY, t),
            stamp
        );
    }

    private static (double Start, double End)? Intersect(
        Point a,
        Point b,
        Point start,
        Point end,
        double radius
    )
    {
        double dx = b.X - a.X,
            dy = b.Y - a.Y;
        double cutterX = end.X - start.X,
            cutterY = end.Y - start.Y;
        double length = Math.Sqrt(cutterX * cutterX + cutterY * cutterY);
        double first = double.PositiveInfinity,
            last = double.NegativeInfinity;

        void Include(double lo, double hi)
        {
            lo = Math.Max(0, lo);
            hi = Math.Min(1, hi);
            if (lo > hi)
                return;
            first = Math.Min(first, lo);
            last = Math.Max(last, hi);
        }
        void Circle(Point c)
        {
            double ax = a.X - c.X,
                ay = a.Y - c.Y;
            double speedSquared = dx * dx + dy * dy;
            double offset = ax * ax + ay * ay - radius * radius;
            if (speedSquared < 1e-14)
            {
                if (offset <= 0)
                    Include(0, 1);
                return;
            }
            double dot = ax * dx + ay * dy;
            double discriminant = dot * dot - speedSquared * offset;
            if (discriminant < 0)
                return;
            double root = Math.Sqrt(discriminant);
            Include((-dot - root) / speedSquared, (-dot + root) / speedSquared);
        }
        static bool Clip(
            double origin,
            double speed,
            double min,
            double max,
            ref double lo,
            ref double hi
        )
        {
            if (Math.Abs(speed) < 1e-14)
                return origin >= min && origin <= max;
            double t1 = (min - origin) / speed,
                t2 = (max - origin) / speed;
            lo = Math.Max(lo, Math.Min(t1, t2));
            hi = Math.Min(hi, Math.Max(t1, t2));
            return lo <= hi;
        }

        Circle(start);
        if (length > 1e-7)
        {
            Circle(end);
            double ux = cutterX / length,
                uy = cutterY / length;
            double ax = a.X - start.X,
                ay = a.Y - start.Y;
            double lo = 0,
                hi = 1;
            if (
                Clip(ax * ux + ay * uy, dx * ux + dy * uy, 0, length, ref lo, ref hi)
                && Clip(-ax * uy + ay * ux, -dx * uy + dy * ux, -radius, radius, ref lo, ref hi)
            )
                Include(lo, hi);
        }
        // A capsule is convex, so its intersection with one line segment is a single interval.
        return first <= last ? (first, last) : null;
    }
}
