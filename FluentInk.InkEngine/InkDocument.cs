using FluentInk.Core;
using RBush;
using Windows.Foundation;
using Windows.UI.Input.Inking;

namespace FluentInk.InkEngine;

using Item = SpatialItem<InkStroke>;

public sealed class InkDocument(InkLayers? layers = null)
{
    public const int MaxUndoSteps = 200;
    private readonly RBush<Item> _tree = new();
    private readonly int[] _layerCounts = new int[InkLayers.Limit];
    public InkLayers Layers { get; } = layers ?? new();

    private sealed record Edit(Item[] Removed, Item[] Added);

    private readonly LinkedList<Edit> _undo = new();
    private readonly Stack<Edit> _redo = new();
    public int Count { get; private set; }
    public int VisibleCount
    {
        get
        {
            if (Layers.AllVisible)
                return Count;
            int count = 0;
            for (byte i = 0; i < Layers.Items.Count; i++)
                if (Layers.IsVisible(i))
                    count += _layerCounts[i];
            return count;
        }
    }
    public long Revision { get; private set; }
    public bool CanRedo => _redo.Count > 0;
    public IEnumerable<Item> All => InPaintOrder(Visible(_tree.Search()));

    public static IOrderedEnumerable<Item> InPaintOrder(IEnumerable<Item> items) =>
        items.OrderBy(i => i.Layer).ThenBy(i => i.PaintOrder).ThenBy(i => i.Order);

    private readonly HashSet<Item> _eraseRemoved = new(),
        _eraseAdded = new();
    private long _sequence;
    public bool CanUndo => _undo.Count > 0;
    public event Action<Envelope>? Changed;
    public event Action? UndoableCommit;
    public event Action? HistoryCleared;

    private IEnumerable<Item> Visible(IEnumerable<Item> items) =>
        Layers.AllVisible ? items : items.Where(item => Layers.IsVisible(item.Layer));

    public IReadOnlyList<Item> Query(Envelope bounds) => Visible(_tree.Search(bounds)).ToArray();

    public IReadOnlyList<Item> QueryEditable(Envelope bounds) =>
        _tree.Search(bounds).Where(item => Layers.CanWrite(item.Layer)).ToArray();

    public IReadOnlyList<InkStroke> CaptureStrokes() => new StrokeSnapshot(_tree.Search().ToArray());

    public IReadOnlyList<InkStroke> CaptureVisibleStrokes() => new StrokeSnapshot(Visible(_tree.Search()).ToArray());

    public sealed class StrokeSnapshot : IReadOnlyList<InkStroke>
    {
        private readonly Lazy<Item[]> _ordered;

        internal StrokeSnapshot(Item[] items)
        {
            Count = items.Length;
            _ordered = new(() => InPaintOrder(items).ToArray());
        }

        public int Count { get; }
        public InkStroke this[int index] => _ordered.Value[index].Value;
        public byte[]? GetLayerIndices() => _ordered.Value.Any(item => item.Layer != 0)
            ? _ordered.Value.Select(item => item.Layer).ToArray() : null;
        public IEnumerator<InkStroke> GetEnumerator() => _ordered.Value.Select(item => item.Value).GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    public Item[] AddWithItems(IEnumerable<InkStroke> strokes)
    {
        if (Layers.Active is not { } layer)
            return [];
        var items = strokes.Select(s => Create(++_sequence, s, layer)).ToArray();
        if (items.Length > 0)
            Commit(new([], items));
        return items;
    }

    public void Add(IEnumerable<InkStroke> strokes) => _ = AddWithItems(strokes);

    private static Item Create(long order, InkStroke stroke, byte layer, long? paintOrder = null)
    {
        var b = stroke.BoundingRect;
        return new Item(order, stroke, new Envelope(b.Left, b.Top, b.Right, b.Bottom), paintOrder, layer);
    }

    public void Replace(IReadOnlyList<Item> items, Func<InkStroke, InkStroke>? change)
    {
        if (items.Count == 0)
            return;
        var added =
            change == null
                ? Array.Empty<Item>()
                : items
                    .Select(i => Create(i.Order, change(i.Value.Clone()), i.Layer, i.PaintOrder))
                    .ToArray();
        Commit(new(items.ToArray(), added));
    }

    public void MoveToLayer(IReadOnlyList<Item> items, byte targetLayer)
    {
        if (items.Count == 0 || targetLayer >= Layers.Items.Count)
            return;
        var added = items
            .Select(i => Create(i.Order, i.Value.Clone(), targetLayer, i.PaintOrder))
            .ToArray();
        Commit(new(items.ToArray(), added));
    }

    public void RemapLayers(byte[] oldToNew)
    {
        var existing = _tree.Search().ToArray();
        if (existing.Length == 0)
        {
            _undo.Clear();
            _redo.Clear();
            return;
        }
        var updated = new List<Item>(existing.Length);
        var bounds = existing[0].Envelope;
        foreach (var item in existing)
        {
            bounds = bounds.Extend(item.Envelope);
            byte mapped = item.Layer < oldToNew.Length ? oldToNew[item.Layer] : item.Layer;
            if (mapped == byte.MaxValue)
                continue;
            updated.Add(new Item(item.Order, item.Value, item.Envelope, item.PaintOrder, mapped));
        }
        _tree.Clear();
        Array.Clear(_layerCounts);
        if (updated.Count > 0)
        {
            _tree.BulkLoad(updated);
            foreach (var item in updated)
                _layerCounts[item.Layer]++;
        }
        Count = updated.Count;
        _undo.Clear();
        _redo.Clear();
        _eraseRemoved.Clear();
        _eraseAdded.Clear();
        Revision++;
        Changed?.Invoke(bounds);
        HistoryCleared?.Invoke();
    }

    public void Load(IEnumerable<InkStroke> strokes, IReadOnlyList<byte>? indices = null)
    {
        var snapshot = strokes as IReadOnlyList<InkStroke> ?? strokes.ToArray();
        InkLayers.ValidateIndices(indices, snapshot.Count, Layers.Items.Count);
        var added = snapshot.Select((s, i) => Create(++_sequence, s, indices?[i] ?? 0)).ToArray();
        Apply(new(_tree.Search().ToArray(), added));
        _undo.Clear();
        _redo.Clear();
        _eraseRemoved.Clear();
        _eraseAdded.Clear();
        HistoryCleared?.Invoke();
    }

    private void Commit(Edit edit)
    {
        Apply(edit);
        PushUndo(edit);
        _redo.Clear();
        UndoableCommit?.Invoke();
    }

    private void PushUndo(Edit edit)
    {
        _undo.AddLast(edit);
        while (_undo.Count > MaxUndoSteps)
            _undo.RemoveFirst();
    }

    private void Apply(Edit edit)
    {
        foreach (var item in edit.Removed)
        {
            _tree.Delete(item);
            _layerCounts[item.Layer]--;
        }
        if (edit.Added.Length > 64)
            _tree.BulkLoad(edit.Added);
        else
            foreach (var item in edit.Added)
                _tree.Insert(item);
        foreach (var item in edit.Added)
            _layerCounts[item.Layer]++;
        Count += edit.Added.Length - edit.Removed.Length;
        if (edit.Added.Length + edit.Removed.Length == 0)
            return;
        Revision++;
        var bounds = edit
            .Added.Concat(edit.Removed)
            .Select(i => i.Envelope)
            .Aggregate((a, b) => a.Extend(b));
        Changed?.Invoke(bounds);
    }

    public void Erase(Point start, Point end, double radius, bool segments = false)
    {
        var area = new Envelope(
            Math.Min(start.X, end.X) - radius,
            Math.Min(start.Y, end.Y) - radius,
            Math.Max(start.X, end.X) + radius,
            Math.Max(start.Y, end.Y) + radius
        );
        var candidates = QueryEditable(area);
        if (candidates.Count == 0)
            return;
        var removed = new List<Item>();
        var added = new List<Item>();
        foreach (var item in candidates)
        {
            if (segments)
            {
                var fragments = StrokeSegmentEraser.Cut(item.Value, start, end, radius);
                if (fragments == null)
                    continue;
                removed.Add(item);
                foreach (var fragment in fragments)
                    added.Add(Create(++_sequence, fragment, item.Layer, item.PaintOrder));
                continue;
            }
            // Windows Ink performs the narrow-phase lasso hit test on the actual stroke.
            double dx = end.X - start.X,
                dy = end.Y - start.Y;
            double length = Math.Sqrt(dx * dx + dy * dy);
            double ux = length > 0 ? dx / length : 1,
                uy = length > 0 ? dy / length : 0;
            Point Corner(Point p, int along, int across) =>
                new(
                    p.X + radius * (along * ux - across * uy),
                    p.Y + radius * (along * uy + across * ux)
                );
            Point[] corners =
            [
                Corner(start, -1, -1),
                Corner(end, 1, -1),
                Corner(end, 1, 1),
                Corner(start, -1, 1),
            ];
            var tester = new InkStrokeContainer();
            var probe = item.Value.Clone();
            tester.AddStroke(probe);
            tester.SelectWithPolyLine(corners);
            bool hit = probe.Selected;
            for (int i = 0; !hit && i < 4; i++)
            {
                tester.SelectWithLine(corners[i], corners[(i + 1) % 4]);
                hit = probe.Selected;
            }
            if (!hit)
                continue;
            removed.Add(item);
        }
        if (removed.Count == 0)
            return;
        foreach (var item in removed)
            if (!_eraseAdded.Remove(item))
                _eraseRemoved.Add(item);
        _eraseAdded.UnionWith(added);
        Apply(new(removed.ToArray(), added.ToArray()));
    }

    public void FinishErase()
    {
        if (_eraseRemoved.Count == 0)
            return;
        PushUndo(new(_eraseRemoved.ToArray(), _eraseAdded.ToArray()));
        _redo.Clear();
        _eraseRemoved.Clear();
        _eraseAdded.Clear();
        UndoableCommit?.Invoke();
    }

    public void Undo()
    {
        if (_undo.Last is not { } node)
            return;
        var edit = node.Value;
        _undo.RemoveLast();
        Apply(new(edit.Added, edit.Removed));
        _redo.Push(edit);
    }

    public void Redo()
    {
        if (!_redo.TryPop(out var edit))
            return;
        Apply(edit);
        PushUndo(edit);
    }
}
