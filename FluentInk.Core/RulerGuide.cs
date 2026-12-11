using System.Numerics;

namespace FluentInk.Core;

/// <summary>Screen-space geometry shared by the ruler visual and the inking guide.</summary>
public readonly record struct RulerGuide(
    Vector2 Center,
    double Angle,
    float HalfLength,
    float HalfWidth
)
{
    private Vector2 Axis => new((float)Math.Cos(Angle), (float)Math.Sin(Angle));
    private Vector2 Normal => new(-Axis.Y, Axis.X);

    public Vector2 ToLocal(Vector2 position)
    {
        var delta = position - Center;
        return new(Vector2.Dot(delta, Axis), Vector2.Dot(delta, Normal));
    }

    public int FindEdge(Vector2 position, float tolerance)
    {
        var local = ToLocal(position);
        return
            Math.Abs(local.X) <= HalfLength && Math.Abs(Math.Abs(local.Y) - HalfWidth) <= tolerance
            ? (local.Y < 0 ? -1 : 1)
            : 0;
    }

    public Vector2 Snap(Vector2 position, int edge)
    {
        float along = Math.Clamp(ToLocal(position).X, -HalfLength, HalfLength);
        return Center + along * Axis + edge * HalfWidth * Normal;
    }
}
