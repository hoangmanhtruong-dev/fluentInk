using Windows.Foundation;

namespace FluentInk.InkEngine;

public enum InkTemplateKind
{
    // Existing 11 templates — DO NOT reorder or rename (0..10 preserved for compatibility).
    Arrow = 0,
    Frame = 1,
    Check = 2,
    Star = 3,
    DotGrid = 4,
    Axes2D = 5,
    NumberLine = 6,
    RightTriangle = 7,
    Circle = 8,
    Cuboid3D = 9,
    Cylinder3D = 10,

    // Geometry (13 new)
    IsoscelesTriangle = 11,
    EquilateralTriangle = 12,
    Parallelogram = 13,
    Trapezoid = 14,
    Rhombus = 15,
    Pentagon = 16,
    Hexagon = 17,
    Ellipse = 18,
    AngleArc = 19,
    CubeWireframe = 20,
    Pyramid3D = 21,
    Cone3D = 22,
    Sphere3D = 23,

    // Arrows & Diagrams (6 new)
    DoubleArrow = 24,
    CurvedArrow = 25,
    SpeechBubble = 26,
    DiamondDecision = 27,
    BracketBrace = 28,
    DividerWave = 29,

    // Math & Science (4 new)
    UnitCircle = 30,
    SineWave = 31,
    Venn2 = 32,
    Table3x3 = 33,
}

public enum InkTemplateCategory
{
    Basic,
    Geometry,
    ArrowsAndDiagrams,
    MathAndScience,
}

public static class InkTemplate
{
    public static InkTemplateCategory CategoryOf(InkTemplateKind kind) => kind switch
    {
        InkTemplateKind.Frame
            or InkTemplateKind.Check
            or InkTemplateKind.Star
            or InkTemplateKind.DotGrid => InkTemplateCategory.Basic,

        InkTemplateKind.RightTriangle
            or InkTemplateKind.Circle
            or InkTemplateKind.Cuboid3D
            or InkTemplateKind.Cylinder3D
            or InkTemplateKind.IsoscelesTriangle
            or InkTemplateKind.EquilateralTriangle
            or InkTemplateKind.Parallelogram
            or InkTemplateKind.Trapezoid
            or InkTemplateKind.Rhombus
            or InkTemplateKind.Pentagon
            or InkTemplateKind.Hexagon
            or InkTemplateKind.Ellipse
            or InkTemplateKind.AngleArc
            or InkTemplateKind.CubeWireframe
            or InkTemplateKind.Pyramid3D
            or InkTemplateKind.Cone3D
            or InkTemplateKind.Sphere3D => InkTemplateCategory.Geometry,

        InkTemplateKind.Arrow
            or InkTemplateKind.DoubleArrow
            or InkTemplateKind.CurvedArrow
            or InkTemplateKind.SpeechBubble
            or InkTemplateKind.DiamondDecision
            or InkTemplateKind.BracketBrace
            or InkTemplateKind.DividerWave => InkTemplateCategory.ArrowsAndDiagrams,

        InkTemplateKind.Axes2D
            or InkTemplateKind.NumberLine
            or InkTemplateKind.UnitCircle
            or InkTemplateKind.SineWave
            or InkTemplateKind.Venn2
            or InkTemplateKind.Table3x3 => InkTemplateCategory.MathAndScience,

        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    public static double GridStep(double zoom)
    {
        const double step = 16;
        return step * Math.Pow(2, Math.Max(0, Math.Ceiling(Math.Log2(8 / (zoom * step)))));
    }

    public static Point Snap(Point point, double step) => new(
        Math.Round(point.X / step, MidpointRounding.AwayFromZero) * step,
        Math.Round(point.Y / step, MidpointRounding.AwayFromZero) * step);

    public static Point[][] Paths(InkTemplateKind kind, Rect bounds, double gridStep = 0) =>
        Paths(
            kind,
            new Point(bounds.X, bounds.Y),
            new Point(bounds.X + bounds.Width, bounds.Y + bounds.Height),
            gridStep
        );

    public static Point[][] Paths(InkTemplateKind kind, Point start, Point end, double gridStep = 0)
    {
        if (kind is InkTemplateKind.Arrow or InkTemplateKind.DoubleArrow)
            return BuildLinearArrow(start, end, doubleEnded: kind == InkTemplateKind.DoubleArrow);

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
            InkTemplateKind.Axes2D => BuildAxes2D(At),
            InkTemplateKind.NumberLine => BuildNumberLine(At),
            InkTemplateKind.RightTriangle => BuildRightTriangle(At),
            InkTemplateKind.Circle => [EllipsePoints(At, .5, .5, .5, .5, 0, Math.Tau, 64)],
            InkTemplateKind.Cuboid3D => BuildCuboid3D(At),
            InkTemplateKind.Cylinder3D => BuildCylinder3D(At),

            // Geometry (13 new)
            InkTemplateKind.IsoscelesTriangle => BuildIsoscelesTriangle(At),
            InkTemplateKind.EquilateralTriangle => BuildEquilateralTriangle(At),
            InkTemplateKind.Parallelogram => [[At(.2, 0), At(1, 0), At(.8, 1), At(0, 1), At(.2, 0)]],
            InkTemplateKind.Trapezoid => [[At(.22, 0), At(.78, 0), At(1, 1), At(0, 1), At(.22, 0)]],
            InkTemplateKind.Rhombus => [[At(.5, 0), At(1, .5), At(.5, 1), At(0, .5), At(.5, 0)]],
            InkTemplateKind.Pentagon => [RegularPolygon(At, 5, -Math.PI / 2)],
            InkTemplateKind.Hexagon => [RegularPolygon(At, 6, 0)],
            InkTemplateKind.Ellipse => [EllipsePoints(At, .5, .5, .5, .34, 0, Math.Tau, 64)],
            InkTemplateKind.AngleArc => BuildAngleArc(At),
            InkTemplateKind.CubeWireframe => BuildCubeWireframe(At),
            InkTemplateKind.Pyramid3D => BuildPyramid3D(At),
            InkTemplateKind.Cone3D => BuildCone3D(At),
            InkTemplateKind.Sphere3D => BuildSphere3D(At),

            // Arrows & Diagrams (5 remaining; DoubleArrow handled above)
            InkTemplateKind.CurvedArrow => BuildCurvedArrow(At),
            InkTemplateKind.SpeechBubble => BuildSpeechBubble(At),
            InkTemplateKind.DiamondDecision => BuildDiamondDecision(At),
            InkTemplateKind.BracketBrace => BuildBracketBrace(At),
            InkTemplateKind.DividerWave => BuildDividerWave(At),

            // Math & Science (4 new)
            InkTemplateKind.UnitCircle => BuildUnitCircle(At),
            InkTemplateKind.SineWave => BuildSineWave(At),
            InkTemplateKind.Venn2 => BuildVenn2(At),
            InkTemplateKind.Table3x3 => BuildTable3x3(At),

            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
    }

    private static Point[][] BuildLinearArrow(Point start, Point end, bool doubleEnded)
    {
        double dx = end.X - start.X, dy = end.Y - start.Y;
        double length = Math.Sqrt(dx * dx + dy * dy);
        if (length < .25)
            return [];
        double head = Math.Min(24, length * .28);
        double x = dx / length * head, y = dy / length * head;
        Point[] endHead =
        [
            new(end.X - x + y * .55, end.Y - y - x * .55),
            end,
            new(end.X - x - y * .55, end.Y - y + x * .55),
        ];
        if (!doubleEnded)
            return [[start, end], endHead];
        Point[] startHead =
        [
            new(start.X + x + y * .55, start.Y + y - x * .55),
            start,
            new(start.X + x - y * .55, start.Y + y + x * .55),
        ];
        return [[start, end], endHead, startHead];
    }

    private static Point[][] BuildAxes2D(Func<double, double, Point> at)
    {
        var list = new List<Point[]>
        {
            new[] { at(.5, 1), at(.5, 0) },
            new[] { at(.46, .06), at(.5, 0), at(.54, .06) },
            new[] { at(0, .5), at(1, .5) },
            new[] { at(.94, .46), at(1, .5), at(.94, .54) },
        };
        foreach (double f in new[] { .15, .325, .675, .85 })
        {
            list.Add([at(f, .475), at(f, .525)]);
            list.Add([at(.475, f), at(.525, f)]);
        }
        return list.ToArray();
    }

    private static Point[][] BuildNumberLine(Func<double, double, Point> at)
    {
        var list = new List<Point[]>
        {
            new[] { at(0, .5), at(1, .5) },
            new[] { at(.95, .32), at(1, .5), at(.95, .68) },
        };
        for (int i = 0; i <= 6; i++)
        {
            double x = .08 + i * .135;
            double tick = i == 3 ? .18 : .11;
            list.Add([at(x, .5 - tick), at(x, .5 + tick)]);
        }
        return list.ToArray();
    }

    private static Point[][] BuildRightTriangle(Func<double, double, Point> at) =>
    [
        [at(0, 0), at(0, 1), at(1, 1), at(0, 0)],
        [at(0, .86), at(.14, .86), at(.14, 1)],
    ];

    private static Point[][] BuildIsoscelesTriangle(Func<double, double, Point> at) =>
    [
        [at(.5, 0), at(.08, 1), at(.92, 1), at(.5, 0)],
        [at(.25, .49), at(.33, .53)],
        [at(.75, .49), at(.67, .53)],
    ];

    private static Point[][] BuildEquilateralTriangle(Func<double, double, Point> at)
    {
        // Vertices inscribed with exact equilateral aspect ratio inside a square box.
        const double topY = 0.067;
        const double bottomY = 0.933;
        return
        [
            [at(.5, topY), at(0, bottomY), at(1, bottomY), at(.5, topY)],
        ];
    }

    private static Point[] RegularPolygon(Func<double, double, Point> at, int sides, double startAngle) =>
        Enumerable.Range(0, sides + 1)
            .Select(i =>
            {
                double a = startAngle + i * Math.Tau / sides;
                return at(.5 + Math.Cos(a) * .5, .5 + Math.Sin(a) * .5);
            })
            .ToArray();

    private static Point[][] BuildAngleArc(Func<double, double, Point> at)
    {
        const double vx = .12, vy = .88;
        const double rayAngle = -Math.PI / 3; // 60 degrees up from horizontal
        double rx = vx + Math.Cos(rayAngle) * .88;
        double ry = vy + Math.Sin(rayAngle) * .88;
        var arc = Enumerable.Range(0, 21)
            .Select(i =>
            {
                double a = rayAngle * i / 20.0;
                return at(vx + Math.Cos(a) * .30, vy + Math.Sin(a) * .30);
            })
            .ToArray();
        return
        [
            [at(1, vy), at(vx, vy), at(rx, ry)],
            arc,
        ];
    }

    private static Point[][] BuildCuboid3D(Func<double, double, Point> at)
    {
        const double dx = .26, dy = .24;
        var list = new List<Point[]>
        {
            new[] { at(0, dy), at(1 - dx, dy), at(1 - dx, 1), at(0, 1), at(0, dy) },
            new[] { at(0, dy), at(dx, 0), at(1, 0), at(1, 1 - dy), at(1 - dx, 1) },
            new[] { at(1 - dx, dy), at(1, 0) },
        };
        AddDashed(list, at(dx, 0), at(dx, 1 - dy), 5);
        AddDashed(list, at(0, 1), at(dx, 1 - dy), 4);
        AddDashed(list, at(dx, 1 - dy), at(1, 1 - dy), 5);
        return list.ToArray();
    }

    private static Point[][] BuildCubeWireframe(Func<double, double, Point> at)
    {
        const double dx = .28, dy = .28;
        return
        [
            // Front face
            [at(0, dy), at(1 - dx, dy), at(1 - dx, 1), at(0, 1), at(0, dy)],
            // Back face (all edges solid wireframe)
            [at(dx, 0), at(1, 0), at(1, 1 - dy), at(dx, 1 - dy), at(dx, 0)],
            // Four depth edges
            [at(0, dy), at(dx, 0)],
            [at(1 - dx, dy), at(1, 0)],
            [at(1 - dx, 1), at(1, 1 - dy)],
            [at(0, 1), at(dx, 1 - dy)],
        ];
    }

    private static Point[][] BuildPyramid3D(Func<double, double, Point> at)
    {
        var apex = at(.5, 0);
        var fl = at(0, .82);
        var fr = at(.72, 1);
        var br = at(1, .74);
        var bl = at(.28, .58);
        var list = new List<Point[]>
        {
            new[] { fl, fr, br },
            new[] { apex, fl },
            new[] { apex, fr },
            new[] { apex, br },
        };
        AddDashed(list, fl, bl, 4);
        AddDashed(list, bl, br, 5);
        AddDashed(list, apex, bl, 5);
        return list.ToArray();
    }

    private static Point[][] BuildCone3D(Func<double, double, Point> at)
    {
        var list = new List<Point[]>
        {
            new[] { at(0, .84), at(.5, 0), at(1, .84) },
            EllipsePoints(at, .5, .84, .5, .16, 0, Math.PI, 28),
        };
        for (int i = 0; i < 6; i++)
        {
            double a0 = Math.PI + (i + .15) * (Math.PI / 6);
            double a1 = Math.PI + (i + .68) * (Math.PI / 6);
            list.Add(EllipsePoints(at, .5, .84, .5, .16, a0, a1, 4));
        }
        return list.ToArray();
    }

    private static Point[][] BuildSphere3D(Func<double, double, Point> at)
    {
        var list = new List<Point[]>
        {
            EllipsePoints(at, .5, .5, .5, .5, 0, Math.Tau, 64),
            EllipsePoints(at, .5, .5, .5, .16, 0, Math.PI, 28),
            EllipsePoints(at, .5, .5, .16, .5, -Math.PI / 2, Math.PI / 2, 24),
        };
        for (int i = 0; i < 6; i++)
        {
            double a0 = Math.PI + (i + .15) * (Math.PI / 6);
            double a1 = Math.PI + (i + .68) * (Math.PI / 6);
            list.Add(EllipsePoints(at, .5, .5, .5, .16, a0, a1, 4));
        }
        return list.ToArray();
    }

    private static Point[][] BuildCylinder3D(Func<double, double, Point> at)
    {
        var list = new List<Point[]>
        {
            EllipsePoints(at, .5, .14, .5, .14, 0, Math.Tau, 48),
            new[] { at(0, .14), at(0, .86) },
            new[] { at(1, .14), at(1, .86) },
            EllipsePoints(at, .5, .86, .5, .14, 0, Math.PI, 24),
        };
        for (int i = 0; i < 6; i++)
        {
            double a0 = Math.PI + (i + .15) * (Math.PI / 6);
            double a1 = Math.PI + (i + .68) * (Math.PI / 6);
            list.Add(EllipsePoints(at, .5, .86, .5, .14, a0, a1, 4));
        }
        return list.ToArray();
    }

    private static Point[][] BuildCurvedArrow(Func<double, double, Point> at)
    {
        // Quadratic Bezier curve from bottom-left arching up to right.
        const int steps = 28;
        var curve = new Point[steps + 1];
        for (int i = 0; i <= steps; i++)
        {
            double t = (double)i / steps;
            double u = 1 - t;
            double nx = u * u * .04 + 2 * u * t * .42 + t * t * .94;
            double ny = u * u * .86 + 2 * u * t * .02 + t * t * .36;
            curve[i] = at(nx, ny);
        }
        var tip = curve[^1];
        var prev = curve[^3];
        double dx = tip.X - prev.X, dy = tip.Y - prev.Y;
        double len = Math.Max(1e-6, Math.Sqrt(dx * dx + dy * dy));
        double span = Math.Sqrt(Math.Pow(curve[^1].X - curve[0].X, 2) + Math.Pow(curve[^1].Y - curve[0].Y, 2));
        double head = Math.Clamp(span * .22, 6, 22);
        double ux = dx / len * head, uy = dy / len * head;
        Point[] arrowHead =
        [
            new(tip.X - ux + uy * .55, tip.Y - uy - ux * .55),
            tip,
            new(tip.X - ux - uy * .55, tip.Y - uy + ux * .55),
        ];
        return [curve, arrowHead];
    }

    private static Point[][] BuildSpeechBubble(Func<double, double, Point> at)
    {
        var pts = new List<Point>();
        const double r = .12;
        const double bottom = .76;
        // Top-left corner arc
        AddArc(pts, at, r, r, r, r, Math.PI, Math.PI * 1.5, 6);
        // Top-right corner arc
        AddArc(pts, at, 1 - r, r, r, r, Math.PI * 1.5, Math.Tau, 6);
        // Bottom-right corner arc
        AddArc(pts, at, 1 - r, bottom - r, r, r, 0, Math.PI * .5, 6);
        // Callout tail
        pts.Add(at(.36, bottom));
        pts.Add(at(.16, 1));
        pts.Add(at(.22, bottom));
        // Bottom-left corner arc
        AddArc(pts, at, r, bottom - r, r, r, Math.PI * .5, Math.PI, 6);
        pts.Add(pts[0]);
        return [pts.ToArray()];
    }

    private static Point[][] BuildDiamondDecision(Func<double, double, Point> at) =>
    [
        [at(.5, .08), at(.88, .5), at(.5, .92), at(.12, .5), at(.5, .08)],
        [at(.5, 0), at(.5, .08)],
        [at(0, .5), at(.12, .5)],
        [at(.88, .5), at(1, .5)],
        [at(.5, .92), at(.5, 1)],
    ];

    private static Point[][] BuildBracketBrace(Func<double, double, Point> at)
    {
        var pts = new List<Point>();
        // Top hook (right -> spine)
        AddCubic(pts, at, (.86, .02), (.46, .02), (.48, .12), (.48, .22), 8);
        // Upper straight stem -> center tip
        AddCubic(pts, at, (.48, .22), (.48, .42), (.46, .48), (.12, .50), 10);
        // Center tip -> lower straight stem
        AddCubic(pts, at, (.12, .50), (.46, .52), (.48, .58), (.48, .78), 10);
        // Lower hook (spine -> right)
        AddCubic(pts, at, (.48, .78), (.48, .88), (.46, .98), (.86, .98), 8);
        return [pts.ToArray()];
    }

    private static Point[][] BuildDividerWave(Func<double, double, Point> at)
    {
        const int steps = 60;
        var wave = new Point[steps + 1];
        for (int i = 0; i <= steps; i++)
        {
            double x = (double)i / steps;
            double y = .5 + Math.Sin(x * Math.Tau * 3) * .36;
            wave[i] = at(x, y);
        }
        return [wave];
    }

    private static Point[][] BuildUnitCircle(Func<double, double, Point> at)
    {
        const double r = .38;
        double angle = -Math.PI / 4; // 45 deg in screen Y-down coordinates
        double px = .5 + Math.Cos(angle) * r;
        double py = .5 + Math.Sin(angle) * r;
        var list = new List<Point[]>
        {
            // Axes with arrowheads
            new[] { at(.5, 1), at(.5, 0) },
            new[] { at(.47, .05), at(.5, 0), at(.53, .05) },
            new[] { at(0, .5), at(1, .5) },
            new[] { at(.95, .47), at(1, .5), at(.95, .53) },
            // Unit circle
            EllipsePoints(at, .5, .5, r, r, 0, Math.Tau, 64),
            // Radius vector
            new[] { at(.5, .5), at(px, py) },
            // Angle arc
            EllipsePoints(at, .5, .5, .12, .12, angle, 0, 12),
        };
        AddDashed(list, at(px, py), at(px, .5), 4);
        AddDashed(list, at(px, py), at(.5, py), 4);
        return list.ToArray();
    }

    private static Point[][] BuildSineWave(Func<double, double, Point> at)
    {
        const int steps = 64;
        var curve = new Point[steps + 1];
        for (int i = 0; i <= steps; i++)
        {
            double t = (double)i / steps;
            double x = .06 + t * .88;
            double y = .5 - Math.Sin(t * Math.Tau * 2) * .38;
            curve[i] = at(x, y);
        }
        var list = new List<Point[]>
        {
            // X & Y axes
            new[] { at(0, .5), at(1, .5) },
            new[] { at(.95, .45), at(1, .5), at(.95, .55) },
            new[] { at(.06, .95), at(.06, .05) },
            new[] { at(.03, .10), at(.06, .05), at(.09, .10) },
            curve,
        };
        for (int k = 1; k <= 4; k++)
        {
            double tx = .06 + k * .22;
            list.Add([at(tx, .46), at(tx, .54)]);
        }
        return list.ToArray();
    }

    private static Point[][] BuildVenn2(Func<double, double, Point> at) =>
    [
        EllipsePoints(at, .34, .5, .34, .46, 0, Math.Tau, 56),
        EllipsePoints(at, .66, .5, .34, .46, 0, Math.Tau, 56),
    ];

    private static Point[][] BuildTable3x3(Func<double, double, Point> at) =>
    [
        [at(0, 0), at(1, 0), at(1, 1), at(0, 1), at(0, 0)],
        [at(1.0 / 3, 0), at(1.0 / 3, 1)],
        [at(2.0 / 3, 0), at(2.0 / 3, 1)],
        [at(0, 1.0 / 3), at(1, 1.0 / 3)],
        [at(0, 2.0 / 3), at(1, 2.0 / 3)],
    ];

    private static void AddArc(
        List<Point> dest,
        Func<double, double, Point> at,
        double cx,
        double cy,
        double rx,
        double ry,
        double startRad,
        double endRad,
        int steps
    )
    {
        for (int i = 0; i <= steps; i++)
        {
            double a = startRad + (endRad - startRad) * i / steps;
            dest.Add(at(cx + Math.Cos(a) * rx, cy + Math.Sin(a) * ry));
        }
    }

    private static void AddCubic(
        List<Point> dest,
        Func<double, double, Point> at,
        (double X, double Y) p0,
        (double X, double Y) p1,
        (double X, double Y) p2,
        (double X, double Y) p3,
        int steps
    )
    {
        int start = dest.Count > 0 ? 1 : 0;
        for (int i = start; i <= steps; i++)
        {
            double t = (double)i / steps;
            double u = 1 - t;
            double x = u * u * u * p0.X + 3 * u * u * t * p1.X + 3 * u * t * t * p2.X + t * t * t * p3.X;
            double y = u * u * u * p0.Y + 3 * u * u * t * p1.Y + 3 * u * t * t * p2.Y + t * t * t * p3.Y;
            dest.Add(at(x, y));
        }
    }

    private static Point[] EllipsePoints(
        Func<double, double, Point> at,
        double cx,
        double cy,
        double rx,
        double ry,
        double startRad,
        double endRad,
        int steps
    ) =>
        Enumerable.Range(0, steps + 1)
            .Select(i =>
            {
                double a = startRad + (endRad - startRad) * i / steps;
                return at(cx + Math.Cos(a) * rx, cy + Math.Sin(a) * ry);
            })
            .ToArray();

    private static void AddDashed(List<Point[]> list, Point a, Point b, int dashes)
    {
        for (int i = 0; i < dashes; i++)
        {
            double t0 = (double)i / dashes;
            double t1 = (i + .55) / dashes;
            list.Add(
            [
                new Point(a.X + (b.X - a.X) * t0, a.Y + (b.Y - a.Y) * t0),
                new Point(a.X + (b.X - a.X) * t1, a.Y + (b.Y - a.Y) * t1),
            ]);
        }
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
