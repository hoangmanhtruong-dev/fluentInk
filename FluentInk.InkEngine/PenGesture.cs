using Windows.Foundation;

namespace FluentInk.InkEngine;

public enum PenGestureKind { None, Scratch, Loop }

public static class PenGesture
{
    public static PenGestureKind Classify(IReadOnlyList<Point> points, double scale)
    {
        if (points.Count < 6 || scale <= 0 || !double.IsFinite(scale))
            return PenGestureKind.None;
        var origin = points[0];
        double minX = 0, minY = 0, maxX = 0, maxY = 0, area = 0;
        for (int i = 1; i < points.Count; i++)
        {
            double x = points[i].X - origin.X, y = points[i].Y - origin.Y;
            minX = Math.Min(minX, x);
            maxX = Math.Max(maxX, x);
            minY = Math.Min(minY, y);
            maxY = Math.Max(maxY, y);
            area += (points[i - 1].X - origin.X) * y - (points[i - 1].Y - origin.Y) * x;
        }
        double width = maxX - minX, height = maxY - minY;
        double shortSide = Math.Min(width, height), longSide = Math.Max(width, height);
        var end = points[^1];
        double dx = end.X - origin.X, dy = end.Y - origin.Y;
        if (shortSide * scale >= 32 && longSide * scale >= 46 && shortSide >= longSide * .25
            && dx * dx + dy * dy <= Math.Pow(Math.Min(shortSide * .23, 18 / scale), 2)
            && Math.Abs(area) >= width * height)
            return PenGestureKind.Loop;

        if (longSide * scale < 52 || shortSide * scale < 5 || shortSide > longSide * .68)
            return PenGestureKind.None;
        bool horizontal = width >= height;
        double Pivot(Point p) => horizontal ? p.X : p.Y;
        double threshold = longSide * .48;
        double extreme = Pivot(origin);
        int direction = 0, traversals = 0;
        foreach (var p in points)
        {
            double difference = Pivot(p) - extreme;
            if (direction * difference > 0)
                extreme = Pivot(p);
            else if (Math.Abs(difference) >= threshold)
            {
                direction = Math.Sign(difference);
                extreme = Pivot(p);
                traversals++;
            }
        }
        return traversals >= 4 ? PenGestureKind.Scratch : PenGestureKind.None;
    }
}
