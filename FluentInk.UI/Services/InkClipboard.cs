using System.Numerics;
using FluentInk.Core;
using Windows.Foundation;
using Windows.UI.Input.Inking;
using Item = FluentInk.Core.SpatialItem<Windows.UI.Input.Inking.InkStroke>;

namespace FluentInk.UI.Services;

internal sealed class InkClipboard
{
    private InkStroke[] _strokes = [];
    private CanvasObject[] _objects = [];
    private Rect _bounds;
    private int _pasteCount;

    public bool HasContent => _strokes.Length > 0 || _objects.Length > 0;

    public void Copy(IReadOnlyList<Item> strokes, IReadOnlyList<CanvasObject>? objects = null)
    {
        if (strokes.Count == 0 && (objects == null || objects.Count == 0))
            return;

        _strokes = strokes.Select(s => s.Value.Clone()).ToArray();
        _objects = objects?.ToArray() ?? [];
        _pasteCount = 0;

        var rect = Rect.Empty;
        foreach (var s in strokes)
            rect.Union(new Rect(s.Envelope.MinX, s.Envelope.MinY, s.Envelope.MaxX - s.Envelope.MinX, s.Envelope.MaxY - s.Envelope.MinY));
        foreach (var o in _objects)
            rect.Union(o.Bounds);
        _bounds = rect;
    }

    public (InkStroke[] Strokes, CanvasObject[] Objects) Paste(Point? targetCenter = null, byte activeLayer = 0)
    {
        if (!HasContent)
            return ([], []);

        _pasteCount++;
        double dx, dy;
        if (targetCenter is { } center)
        {
            dx = center.X - (_bounds.X + _bounds.Width / 2) + (_pasteCount - 1) * 18;
            dy = center.Y - (_bounds.Y + _bounds.Height / 2) + (_pasteCount - 1) * 18;
        }
        else
        {
            dx = _pasteCount * 18;
            dy = _pasteCount * 18;
        }

        var translate = Matrix3x2.CreateTranslation((float)dx, (float)dy);
        var clonedStrokes = _strokes.Select(s =>
        {
            var copy = s.Clone();
            copy.PointTransform *= translate;
            return copy;
        }).ToArray();

        var clonedObjects = _objects.Select(o => o with
        {
            Id = Guid.NewGuid(),
            X = o.X + dx,
            Y = o.Y + dy,
            Layer = activeLayer,
        }).ToArray();

        return (clonedStrokes, clonedObjects);
    }

    public static Matrix3x2 ScaleAround(Point pivot, double sx, double sy) =>
        Matrix3x2.CreateTranslation((float)-pivot.X, (float)-pivot.Y)
        * Matrix3x2.CreateScale((float)sx, (float)sy)
        * Matrix3x2.CreateTranslation((float)pivot.X, (float)pivot.Y);

    public static Matrix3x2 RotateAround(Point pivot, double radians) =>
        Matrix3x2.CreateTranslation((float)-pivot.X, (float)-pivot.Y)
        * Matrix3x2.CreateRotation((float)radians)
        * Matrix3x2.CreateTranslation((float)pivot.X, (float)pivot.Y);

    public static InkStroke TransformStroke(InkStroke stroke, Matrix3x2 transform)
    {
        stroke.PointTransform *= transform;
        return stroke;
    }
}
