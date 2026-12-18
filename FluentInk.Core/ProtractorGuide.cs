using System.Numerics;

namespace FluentInk.Core;

/// <summary>Screen-space geometry shared by the circular protractor/compass visual and arc guide.</summary>
public readonly record struct ProtractorGuide(Vector2 Center, float Radius)
{
    public bool IsNearRim(Vector2 position, float tolerance) =>
        Math.Abs(Vector2.Distance(position, Center) - Radius) <= tolerance;

    public bool IsInsideBody(Vector2 position, float rimTolerance) =>
        Vector2.Distance(position, Center) < Math.Max(0, Radius - rimTolerance);

    public Vector2 SnapToRim(Vector2 position)
    {
        var delta = position - Center;
        float len = delta.Length();
        if (len < 1e-4f)
            return Center + new Vector2(Radius, 0);
        return Center + delta / len * Radius;
    }

    public double AngleOf(Vector2 position) =>
        Math.Atan2(position.Y - Center.Y, position.X - Center.X);

    private static readonly double[] StandardDegrees =
        [0, 30, 45, 60, 90, 120, 135, 150, 180, -30, -45, -60, -90, -120, -135, -150, -180];

    public static double SnapStandardAngle(double radians, double toleranceDegrees = 2.5)
    {
        double deg = Math.IEEERemainder(radians * 180 / Math.PI, 360);
        foreach (var target in StandardDegrees)
        {
            if (Math.Abs(deg - target) <= toleranceDegrees)
                return Math.IEEERemainder(target * Math.PI / 180, Math.Tau);
        }
        return radians;
    }
}
