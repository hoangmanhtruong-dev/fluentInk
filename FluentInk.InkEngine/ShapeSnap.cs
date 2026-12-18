using System.Numerics;
using Windows.Foundation;

namespace FluentInk.InkEngine;

public static class ShapeSnap
{
    // Fit in world space using uniformly spaced samples so a pause cannot bias the fit.
    public static Point[]? Fit(IReadOnlyList<Point> input) => Fit(input, linesOnly: false);

    public static Point[]? Fit(IReadOnlyList<Point> input, bool linesOnly)
    {
        if (input.Count < 2)
            return null;
        var raw = input.Select(p => new Vector2((float)p.X, (float)p.Y)).ToArray();
        var lengths = new float[raw.Length];
        for (int i = 1; i < raw.Length; i++)
            lengths[i] = lengths[i - 1] + Vector2.Distance(raw[i - 1], raw[i]);
        float total = lengths[^1];
        if (total < 10)
            return null;
        var p = new Vector2[97];
        int at = 1;
        for (int i = 0; i < p.Length; i++)
        {
            float d = total * i / (p.Length - 1);
            while (at < raw.Length - 1 && lengths[at] < d)
                at++;
            p[i] = Vector2.Lerp(
                raw[at - 1],
                raw[at],
                Math.Clamp(
                    (d - lengths[at - 1]) / Math.Max(.00001f, lengths[at] - lengths[at - 1]),
                    0,
                    1
                )
            );
        }
        static Point[] Points(IEnumerable<Vector2> pts) =>
            pts.Select(v => new Point(v.X, v.Y)).ToArray();
        var start = p[0];
        int tipIndex = Array.IndexOf(p, p.MaxBy(v => Vector2.DistanceSquared(start, v)));
        var tip = p[tipIndex];
        float length = Vector2.Distance(start, tip);
        if (length < 5)
            return null;
        var u = (tip - start) / length;
        var n = new Vector2(-u.Y, u.X);

        // Straight line check first — also allowed in linesOnly mode.
        if (
            Vector2.Distance(start, p[^1]) > total * .89f
            && p.Max(v => Math.Abs(Vector2.Dot(v - start, n))) < length * .085f
        )
            return Points([start, p[^1]]);

        if (linesOnly)
            return null;

        if (tipIndex > 25 && tipIndex < 89)
        {
            var tail = p.Skip(tipIndex).ToArray();
            float wing = tail.Max(v => Math.Abs(Vector2.Dot(v - tip, n)));
            if (
                wing > length * .045f
                && wing < length * .42f
                && tail.Min(v => Vector2.Dot(v - start, u)) > length * .49f
                && tail.Any(v => Vector2.Dot(v - tip, n) > wing * .35f)
                && tail.Any(v => Vector2.Dot(v - tip, n) < -wing * .35f)
                && p.Take(tipIndex).Max(v => Math.Abs(Vector2.Dot(v - start, n))) < length * .1f
            )
            {
                float back = Math.Clamp(wing * 1.8f, length * .14f, length * .38f);
                return Points([
                    start,
                    tip,
                    tip - back * u + wing * n,
                    tip,
                    tip - back * u - wing * n,
                ]);
            }
        }
        if (Vector2.Distance(start, p[^1]) > length * .28f)
            return null;
        // Minimum-area oriented box also supports tilted rectangles & ellipses.
        float area = float.MaxValue;
        Matrix3x2 rotation = default;
        Vector2 low = default,
            high = default;
        for (int deg = 0; deg < 90; deg += 3)
        {
            var r = Matrix3x2.CreateRotation(deg * MathF.PI / 180);
            var min = new Vector2(float.MaxValue);
            var max = new Vector2(float.MinValue);
            foreach (var v in p)
            {
                var q = Vector2.Transform(v - start, r);
                min = Vector2.Min(min, q);
                max = Vector2.Max(max, q);
            }
            float a = (max.X - min.X) * (max.Y - min.Y);
            if (a < area)
            {
                area = a;
                rotation = r;
                low = min;
                high = max;
            }
        }
        var half = (high - low) / 2;
        var center = (high + low) / 2;
        if (Math.Min(half.X, half.Y) < 3)
            return null;
        Matrix3x2.Invert(rotation, out var inverse);
        Vector2 World(Vector2 v) => Vector2.Transform(v, inverse) + start;
        var unit = p.Select(v => (Vector2.Transform(v - start, rotation) - center) / half)
            .ToArray();
        double boxError = unit.Average(v => Math.Min(1 - Math.Abs(v.X), 1 - Math.Abs(v.Y)));
        Vector2[] corners = [new(-1, -1), new(1, -1), new(1, 1), new(-1, 1), new(-1, -1)];
        if (boxError < .12 && corners.All(c => unit.Min(v => Vector2.Distance(c, v)) < .29))
            return Points(corners.Select(v => World(center + half * v)));

        // Triangle detection (before circle/ellipse).
        if (TryFitTriangle(p, Math.Max(half.X, half.Y), out var triVertices))
            return Points([triVertices[0], triVertices[1], triVertices[2], triVertices[0]]);

        if (unit.Average(v => Math.Abs(v.Length() - 1)) > .16)
            return null;
        float maxHalf = Math.Max(half.X, half.Y);
        float minHalf = Math.Min(half.X, half.Y);
        if (maxHalf <= 1.35f * minHalf)
        {
            float radius = (half.X + half.Y) / 2;
            return Points(
                Enumerable
                    .Range(0, 65)
                    .Select(i =>
                        World(
                            center
                                + radius
                                    * new Vector2(
                                        MathF.Cos(i * MathF.Tau / 64),
                                        MathF.Sin(i * MathF.Tau / 64)
                                    )
                        )
                    )
            );
        }
        if (maxHalf <= 4.0f * minHalf)
        {
            return Points(
                Enumerable
                    .Range(0, 65)
                    .Select(i =>
                        World(
                            center
                                + new Vector2(
                                    half.X * MathF.Cos(i * MathF.Tau / 64),
                                    half.Y * MathF.Sin(i * MathF.Tau / 64)
                                )
                        )
                    )
            );
        }
        return null;
    }

    private static bool TryFitTriangle(Vector2[] p, float maxHalf, out Vector2[] vertices)
    {
        vertices = [];
        if (maxHalf < 6)
            return false;

        Vector2 centroid = Vector2.Zero;
        foreach (var v in p)
            centroid += v;
        centroid /= p.Length;

        var v0 = p.MaxBy(v => Vector2.DistanceSquared(v, centroid));
        var v1 = p.MaxBy(v => Vector2.DistanceSquared(v, v0));
        var v2 = p.MaxBy(v => Math.Abs((v1.X - v0.X) * (v.Y - v0.Y) - (v1.Y - v0.Y) * (v.X - v0.X)));

        float s01 = Vector2.Distance(v0, v1);
        float s12 = Vector2.Distance(v1, v2);
        float s20 = Vector2.Distance(v2, v0);
        float minSide = Math.Min(s01, Math.Min(s12, s20));
        float maxSide = Math.Max(s01, Math.Max(s12, s20));
        if (minSide < maxSide * 0.25f)
            return false;

        float doubleArea = Math.Abs((v1.X - v0.X) * (v2.Y - v0.Y) - (v1.Y - v0.Y) * (v2.X - v0.X));
        if (doubleArea < maxSide * minSide * 0.28f)
            return false;

        static float PointToSegmentDist(Vector2 pt, Vector2 a, Vector2 b)
        {
            var ab = b - a;
            float lenSq = ab.LengthSquared();
            if (lenSq < 1e-4f)
                return Vector2.Distance(pt, a);
            float t = Math.Clamp(Vector2.Dot(pt - a, ab) / lenSq, 0f, 1f);
            return Vector2.Distance(pt, a + t * ab);
        }

        double avgEdgeDist = p.Average(pt =>
            Math.Min(
                PointToSegmentDist(pt, v0, v1),
                Math.Min(PointToSegmentDist(pt, v1, v2), PointToSegmentDist(pt, v2, v0))
            )
        );
        if (avgEdgeDist > maxHalf * 0.145)
            return false;

        // Also ensure each edge has coverage along its midpoint so squares/circles aren't misclassified.
        Vector2[] mids = [(v0 + v1) / 2, (v1 + v2) / 2, (v2 + v0) / 2];
        if (!mids.All(m => p.Min(pt => Vector2.Distance(m, pt)) < maxSide * 0.24f))
            return false;

        vertices = [v0, v1, v2];
        return true;
    }
}
