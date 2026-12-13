using System.Numerics;
using FluentInk.InkEngine;
using RBush;
using Windows.Foundation;
using Windows.UI.Input.Inking;

namespace FluentInk.UI;

internal sealed partial class Workspace
{
    private bool TryPenGesture(InkStroke source, Point origin, double scale)
    {
        if ((!_penSettings.ScratchToErase && !_penSettings.CircleToSelect)
            || _tool == Tool.Marker || _document.VisibleCount == 0)
            return false;

        var sourcePoints = source.GetInkPoints();
        var path = new List<Point>(Math.Min(128, sourcePoints.Count));
        for (int i = 0; i < sourcePoints.Count; i++)
        {
            Point sample = sourcePoints[i].Position;
            var transformed = Vector2.Transform(new((float)sample.X, (float)sample.Y), source.PointTransform);
            Point world = new(transformed.X + origin.X, transformed.Y + origin.Y);
            if (path.Count > 0 && i != sourcePoints.Count - 1 && Distance(path[^1], world) * scale < 3)
                continue;
            path.Add(world);
            if (path.Count > 160)
                return false;
        }
        var gesture = PenGesture.Classify(path, scale);
        if (gesture == PenGestureKind.Loop && _penSettings.CircleToSelect)
        {
            var enclosed = SelectWithLoop(path);
            if (enclosed.Length == 0)
                return false;
            ClearSelection();
            Select(Tool.Lasso);
            _selected.AddRange(enclosed);
            ShowActions();
            return true;
        }
        if (gesture != PenGestureKind.Scratch || !_penSettings.ScratchToErase)
            return false;

        var candidates = _document.Query(GestureBounds(path));
        if (candidates.Count is 0 or > 256)
            return false;
        var container = new InkStrokeContainer();
        var probes = candidates.Select(item => (Item: item, Stroke: item.Value.Clone())).ToArray();
        container.AddStrokes(probes.Select(probe => probe.Stroke));
        var crossed = new HashSet<FluentInk.Core.SpatialItem<InkStroke>>();
        for (int i = 1; i < path.Count; i++)
        {
            container.SelectWithLine(path[i - 1], path[i]);
            foreach (var probe in probes)
                if (probe.Stroke.Selected)
                    crossed.Add(probe.Item);
        }
        if (crossed.Count == 0)
            return false;
        ClearSelection();
        _document.Replace(crossed.ToArray(), null);
        return true;
    }

    private static Envelope GestureBounds(IReadOnlyList<Point> path) =>
        new(path.Min(p => p.X), path.Min(p => p.Y), path.Max(p => p.X), path.Max(p => p.Y));
}
