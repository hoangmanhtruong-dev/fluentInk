using Windows.Foundation;

namespace FluentInk.InkEngine;

public enum InkTemplateKind { Arrow, Frame, Check, Star, DotGrid }

public static class InkTemplate
{
    public static double GridStep(double zoom)
    {
        const double step = 16;
        return step * Math.Pow(2, Math.Max(0, Math.Ceiling(Math.Log2(8 / (zoom * step)))));
    }

    public static Point Snap(Point point, double step) => new(
        Math.Round(point.X / step, MidpointRounding.AwayFromZero) * step,
        Math.Round(point.Y / step, MidpointRounding.AwayFromZero) * step);

    public static Point[][] Paths(InkTemplateKind kind, Point start, Point end, double gridStep = 0)
    {
        if (kind == InkTemplateKind.Arrow)
        {
            double dx = end.X - start.X, dy = end.Y - start.Y;
            double length = Math.Sqrt(dx * dx + dy * dy);
            if (length < .25)
                return [];
            double head = Math.Min(24, length * .28);
            double x = dx / length * head, y = dy / length * head;
            return [[start, end],
                [new(end.X - x + y * .55, end.Y - y - x * .55), end,
                    new(end.X - x - y * .55, end.Y - y + x * .55)]];
        }

        double left = Math.Min(start.X, end.X), top = Math.Min(start.Y, end.Y);
        double width = Math.Abs(end.X - start.X), height = Math.Abs(end.Y - start.Y);
        if (width < .25 || height < .25)
            return [];
        Point At(double x, double y) => new(left + x * width, top + y * height);
        return kind switch
        {
            InkTemplateKind.Frame => [[At(0, 0), At(1, 0), At(1, 1), At(0, 1), At(0, 0)]],
            InkTemplateKind.Check => [[At(0, .55), At(.34, 1), At(1, 0)]],
            InkTemplateKind.Star => [Enumerable.Range(0, 11).Select(i =>
            {
                double angle = i * Math.PI / 5 - Math.PI / 2;
                double radius = i % 2 == 0 ? .5 : .22;
                return At(.5 + Math.Cos(angle) * radius, .5 + Math.Sin(angle) * radius);
            }).ToArray()],
            InkTemplateKind.DotGrid => (
                from x in Axis(left, width, gridStep)
                from y in Axis(top, height, gridStep)
                select new Point[] { new(x, y), new(x + .125, y) }
            ).ToArray(),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
    }

    private static IEnumerable<double> Axis(double start, double length, double step)
    {
        if (step <= 0)
            return Enumerable.Range(0, 5).Select(i => start + i * length / 4);
        int intervals = (int)Math.Round(length / step);
        int stride = Math.Max(1, (int)Math.Ceiling(intervals / 8.0));
        return Enumerable.Range(0, 1 + intervals / stride).Select(i => start + i * stride * step);
    }
}
