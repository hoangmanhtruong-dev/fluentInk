using System.Numerics;
using Windows.UI;
using Windows.UI.Composition;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Hosting;

namespace FluentInk.UI;

internal enum Paper
{
    White,
    Dots,
    Ruled,
    Grid,
    Oled,
}

internal sealed class PaperLayer : IDisposable
{
    private const int Repeat = 128;
    public Grid View { get; } = new() { IsHitTestVisible = false };
    private readonly Compositor _compositor;
    private readonly ContainerVisual _root;
    private readonly ShapeVisual _pattern;
    private readonly CompositionVisualSurface _surface;
    private readonly CompositionSurfaceBrush _brush;
    private readonly CompositionColorBrush _major,
        _minor;
    private readonly List<SpriteVisual> _copies = [];
    private readonly List<IDisposable> _geometry = [];
    private Paper? _current;

    public PaperLayer()
    {
        _compositor = ElementCompositionPreview.GetElementVisual(View).Compositor;
        _root = _compositor.CreateContainerVisual();
        ElementCompositionPreview.SetElementChildVisual(View, _root);
        _pattern = _compositor.CreateShapeVisual();
        _pattern.Size = new(Repeat, Repeat);
        _major = _compositor.CreateColorBrush();
        _minor = _compositor.CreateColorBrush();
        _surface = _compositor.CreateVisualSurface();
        _surface.SourceVisual = _pattern;
        _surface.SourceSize = _pattern.Size;
        _brush = _compositor.CreateSurfaceBrush(_surface);
    }

    private void Pattern(Paper paper)
    {
        _pattern.Shapes.Clear();
        foreach (var item in _geometry)
            item.Dispose();
        _geometry.Clear();
        for (int i = 0; i < 8; i++)
        {
            if (paper == Paper.Dots)
                for (int j = 0; j < 8; j++)
                {
                    var dot = _compositor.CreateEllipseGeometry();
                    dot.Center = new(i * 16 + 1, j * 16 + 1);
                    dot.Radius = new(0.95f);
                    Add(dot, i % 2 == 0 && j % 2 == 0);
                }
            if (paper is Paper.Grid or Paper.Ruled)
                Line(new(0, 16 * i), new(Repeat, 1), i);
            if (paper == Paper.Grid)
                Line(new(16 * i, 0), new(1, Repeat), i);
        }
        _current = paper;
    }

    private void Line(Vector2 offset, Vector2 size, int index)
    {
        var rect = _compositor.CreateRectangleGeometry();
        rect.Offset = offset;
        rect.Size = size;
        Add(rect, index % 2 == 0);
    }

    private void Add(CompositionGeometry geometry, bool major)
    {
        var shape = _compositor.CreateSpriteShape(geometry);
        shape.FillBrush = major ? _major : _minor;
        _pattern.Shapes.Add(shape);
        _geometry.Add(shape);
        _geometry.Add(geometry);
    }

    public void Update(Paper paper, double zoom, double x, double y, double width, double height)
    {
        if (_current != paper)
            Pattern(paper);
        bool enabled = paper is Paper.Dots or Paper.Ruled or Paper.Grid;
        _root.IsVisible = enabled;
        if (!enabled)
            return;
        double scale = zoom / Math.Pow(2, Math.Floor(Math.Log2(zoom)));
        float size = (float)(Repeat * scale);
        float ox = (float)(((x % size) + size) % size - size),
            oy = (float)(((y % size) + size) % size - size);
        int cols = (int)Math.Ceiling((width - ox) / size),
            rows = (int)Math.Ceiling((height - oy) / size);
        _major.Color = Color.FromArgb(95, 109, 132, 144);
        _minor.Color = Color.FromArgb((byte)(95 * (scale - 1)), 109, 132, 144);
        int count = rows * cols;
        while (_copies.Count < count)
        {
            var copy = _compositor.CreateSpriteVisual();
            copy.Brush = _brush;
            _copies.Add(copy);
            _root.Children.InsertAtTop(copy);
        }
        while (_copies.Count > count)
        {
            var copy = _copies[^1];
            _root.Children.Remove(copy);
            _copies.RemoveAt(_copies.Count - 1);
            copy.Dispose();
        }
        for (int i = 0; i < count; i++)
        {
            _copies[i].Size = new(size);
            _copies[i].Offset = new(ox + i % cols * size, oy + i / cols * size, 0);
        }
    }

    public void Dispose()
    {
        ElementCompositionPreview.SetElementChildVisual(View, null);
        _root.Children.RemoveAll();
        foreach (var copy in _copies)
            copy.Dispose();
        _pattern.Shapes.Clear();
        foreach (var item in _geometry)
            item.Dispose();
        _brush.Dispose();
        _surface.Dispose();
        _pattern.Dispose();
        _major.Dispose();
        _minor.Dispose();
        _root.Dispose();
    }
}
