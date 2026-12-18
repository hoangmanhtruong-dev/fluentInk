using FluentInk.InkEngine;
using RBush;
using Windows.Foundation;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace FluentInk.UI;

internal sealed class TileLayer : IDisposable
{
    // 64 BGRA8 tiles of 256 × 256 pixels = 16 MiB of application-owned texels.
    public const int Capacity = 64;

    private readonly record struct Key(int Level, int X, int Y)
    {
        public double Density => Math.Pow(2, Level);
        public double Size => TileRenderer.Pixels / Density;
        public Envelope Bounds => new(X * Size, Y * Size, (X + 1) * Size, (Y + 1) * Size);
    }

    private sealed class Entry(Key key, InkTile tile)
    {
        public Key Key { get; } = key;
        public InkTile Tile { get; } = tile;
        public Image? Image;
        public bool Dirty;
    }

    private InkDocument _document;
    private readonly int _capacity;
    private readonly Lazy<TileRenderer> _renderer = new();
    private readonly Dictionary<Key, LinkedListNode<Entry>> _entries = [];
    private readonly LinkedList<Entry> _lru = [];
    private readonly CompositeTransform _camera = new();
    public Canvas View { get; } = new() { IsHitTestVisible = false };
    private bool _dark;
    public int Cached => _entries.Count;
    public long StrokeSubmissions { get; private set; }

    public TileLayer(InkDocument document, int capacity = Capacity)
    {
        _document = document;
        _capacity = capacity;
        View.RenderTransform = _camera;
        _document.Changed += Invalidate;
    }

    public void Bind(InkDocument document)
    {
        foreach (var key in _entries.Keys.ToArray())
            Drop(key);
        _document.Changed -= Invalidate;
        _document = document;
        _document.Changed += Invalidate;
    }

    private void Invalidate(Envelope bounds)
    {
        foreach (var node in _entries.Values)
            if (node.Value.Key.Bounds.Intersects(bounds))
                node.Value.Dirty = true;
    }

    public void InvalidateVisibility()
    {
        foreach (var node in _entries.Values)
            node.Value.Dirty = true;
    }

    private void Drop(Key key)
    {
        var node = _entries[key];
        Hide(node.Value);
        _entries.Remove(key);
        _lru.Remove(node);
        node.Value.Tile.Dispose();
    }

    private void Hide(Entry entry)
    {
        if (entry.Image is not { } image)
            return;
        View.Children.Remove(image);
        image.Source = null;
        entry.Image = null;
    }

    public void Update(
        double zoom,
        double tx,
        double ty,
        double width,
        double height,
        double dpiScale,
        bool dark = false,
        Size? pageSize = null
    )
    {
        if (_dark != dark)
        {
            foreach (var e in _lru)
                e.Dirty = true;
            _dark = dark;
        }
        int level = (int)Math.Ceiling(Math.Log2(zoom * dpiScale));
        double size;
        int left,
            top,
            right,
            bottom;
        do
        {
            size = new Key(level, 0, 0).Size;
            left = (int)Math.Floor(-tx / zoom / size);
            top = (int)Math.Floor(-ty / zoom / size);
            right = (int)Math.Ceiling((width - tx) / zoom / size);
            bottom = (int)Math.Ceiling((height - ty) / zoom / size);
            if (pageSize is { } page)
            {
                left = Math.Max(0, left);
                top = Math.Max(0, top);
                right = Math.Min(right, (int)Math.Ceiling(page.Width / size));
                bottom = Math.Min(bottom, (int)Math.Ceiling(page.Height / size));
            }
            if ((long)Math.Max(0, right - left) * Math.Max(0, bottom - top) <= _capacity)
                break;
            level--;
        } while (true);
        foreach (var key in _entries.Keys.ToArray())
        {
            if (
                key.Level != level
                || key.X < left - 1
                || key.X > right
                || key.Y < top - 1
                || key.Y > bottom
            )
                Drop(key);
            else if (key.X < left || key.X >= right || key.Y < top || key.Y >= bottom)
                Hide(_entries[key].Value);
        }
        for (int y = top; y < bottom; y++)
        for (int x = left; x < right; x++)
        {
            var key = new Key(level, x, y);
            _entries.TryGetValue(key, out var node);
            if (node == null || node.Value.Dirty)
            {
                var hits = _document.Query(key.Bounds);
                if (hits.Count == 0)
                {
                    if (node != null)
                        Drop(key);
                    continue;
                }
                if (node == null)
                {
                    if (_entries.Count == _capacity)
                        Drop(_lru.First(e => e.Image == null).Key);
                    node = _lru.AddLast(new Entry(key, _renderer.Value.CreateTile()));
                    _entries.Add(key, node);
                }
                try
                {
                    DrawTile(node.Value, hits, x * size, y * size, (float)key.Density, dark);
                }
                catch (GraphicsDeviceLostException)
                {
                    foreach (var stale in _entries.Keys.ToArray())
                        Drop(stale);
                    _renderer.Value.ResetDevice();
                    node = _lru.AddLast(new Entry(key, _renderer.Value.CreateTile()));
                    _entries.Add(key, node);
                    DrawTile(node.Value, hits, x * size, y * size, (float)key.Density, dark);
                }
            }
            _lru.Remove(node);
            _lru.AddLast(node);
            if (node.Value.Image == null)
            {
                var image = new Image
                {
                    Width = size,
                    Height = size,
                    Stretch = Stretch.Fill,
                    Source = node.Value.Tile.Source,
                };
                Canvas.SetLeft(image, x * size);
                Canvas.SetTop(image, y * size);
                View.Children.Add(image);
                node.Value.Image = image;
            }
        }
        _camera.ScaleX = _camera.ScaleY = zoom;
        _camera.TranslateX = tx;
        _camera.TranslateY = ty;
    }

    private void DrawTile(
        Entry entry,
        IReadOnlyList<FluentInk.Core.SpatialItem<Windows.UI.Input.Inking.InkStroke>> hits,
        double x,
        double y,
        float density,
        bool dark
    )
    {
        _renderer.Value.Draw(
            entry.Tile,
            hits.OrderByDescending(s => s.Value.DrawingAttributes.DrawAsHighlighter)
                .ThenBy(s => s.Layer)
                .ThenBy(s => s.PaintOrder)
                .ThenBy(s => s.Order)
                .Select(s => s.Value)
                .ToArray(),
            x,
            y,
            density,
            dark
        );
        StrokeSubmissions += hits.Count;
        entry.Dirty = false;
    }

    public void Dispose()
    {
        _document.Changed -= Invalidate;
        foreach (var key in _entries.Keys.ToArray())
            Drop(key);
        if (_renderer.IsValueCreated)
            _renderer.Value.Dispose();
    }
}
