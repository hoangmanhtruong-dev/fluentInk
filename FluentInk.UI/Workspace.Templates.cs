using System.IO;
using FluentInk.InkEngine;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.Input.Inking;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using ShapePath = Windows.UI.Xaml.Shapes.Path;

namespace FluentInk.UI;

internal sealed partial class Workspace
{
    private readonly Canvas _templateCanvas = new()
    {
        Visibility = Visibility.Collapsed,
        Background = Brush(Colors.Transparent),
    };
    private readonly ShapePath _templateGrid = new()
    {
        IsHitTestVisible = false, Stroke = Brush(Color.FromArgb(72, 0, 112, 106)),
        StrokeThickness = 1,
    };
    private readonly ShapePath _templatePreview = new()
    {
        IsHitTestVisible = false, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
        StrokeLineJoin = PenLineJoin.Round,
    };
    private readonly Border _templateHint = new()
    {
        Background = Brush(Color.FromArgb(238, 245, 251, 248)),
        CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 4, 8, 4),
        Child = new TextBlock { Text = "Chạm hoặc kéo để đặt hình · Esc để hủy" },
        IsHitTestVisible = false,
    };
    private InkTemplateKind? _templateKind;
    private uint? _templatePointer;
    private Point _templateStart, _templateEnd;
    private bool _snapTemplates;
    private (double Width, double Height, double Zoom, double X, double Y)? _templateGridCamera;
    private string TemplateSettingsPath => Path.Combine(_folder, "template-grid.enabled");

    private void InitializeTemplates()
    {
        _templateCanvas.Children.Add(_templateGrid);
        _templateCanvas.Children.Add(_templatePreview);
        Canvas.SetLeft(_templateHint, 16);
        Canvas.SetTop(_templateHint, 86);
        _templateCanvas.Children.Add(_templateHint);
        _field.Children.Add(_templateCanvas);
        _templateCanvas.PointerPressed += (_, e) =>
        {
            e.Handled = true;
            if (_templateKind == null || _templatePointer != null || !CanEdit
                || e.GetCurrentPoint(_field).Properties.IsRightButtonPressed
                || !_templateCanvas.CapturePointer(e.Pointer))
                return;
            _templatePointer = e.Pointer.PointerId;
            _templateStart = _templateEnd = World(e.GetCurrentPoint(_field).Position);
            Refresh();
        };
        _templateCanvas.PointerMoved += (_, e) =>
        {
            if (_templatePointer != e.Pointer.PointerId)
                return;
            e.Handled = true;
            _templateEnd = World(e.GetCurrentPoint(_field).Position);
            ScheduleFrame();
        };
        _templateCanvas.PointerReleased += (_, e) =>
        {
            if (_templatePointer != e.Pointer.PointerId || _templateKind is not { } kind)
                return;
            e.Handled = true;
            var end = World(e.GetCurrentPoint(_field).Position);
            var start = _templateStart;
            CancelTemplate();
            CommitTemplate(kind, start, end);
            Refresh();
        };
        _templateCanvas.PointerCanceled += (_, e) =>
        {
            if (_templatePointer == e.Pointer.PointerId)
                CancelTemplate();
        };
        _templateCanvas.PointerCaptureLost += (_, e) =>
        {
            if (_templatePointer == e.Pointer.PointerId)
                CancelTemplate();
        };
    }

    private async void ShowTemplates()
    {
        if (!CanEdit)
            return;
        InkTemplateKind? choice = null;
        await Run(async () =>
        {
            var list = new ListBox
            {
                ItemsSource = new[] { "→  Mũi tên", "□  Khung", "✓  Dấu kiểm", "☆  Ngôi sao", "⠿  Lưới điểm" },
                SelectedIndex = 0,
                MinWidth = 250,
            };
            var snap = new ToggleSwitch
            {
                Header = "Bắt dính vào lưới", IsOn = _snapTemplates, OnContent = "Bật", OffContent = "Tắt",
            };
            var help = new TextBlock
            {
                Text = _document.Layers.Active.HasValue
                    ? "Chạm để chèn cỡ mặc định, hoặc kéo để chọn kích thước. Esc để hủy."
                    : "Bật một lớp mực để đặt hình.",
                TextWrapping = TextWrapping.Wrap,
            };
            var panel = new StackPanel { Spacing = 8 };
            panel.Children.Add(list);
            panel.Children.Add(snap);
            panel.Children.Add(help);
            var dialog = new ContentDialog
            {
                XamlRoot = View.XamlRoot,
                Title = "Thư viện hình mẫu",
                Content = panel,
                PrimaryButtonText = "Đặt hình",
                IsPrimaryButtonEnabled = _document.Layers.Active.HasValue,
                CloseButtonText = "Đóng",
                DefaultButton = ContentDialogButton.Primary,
            };
            var result = await dialog.ShowAsync();
            SetTemplateSnap(snap.IsOn);
            if (result == ContentDialogResult.Primary && list.SelectedIndex >= 0)
                choice = (InkTemplateKind)list.SelectedIndex;
        });
        if (choice is { } kind && !_closeAfterOperation)
            BeginTemplate(kind);
    }

    private void SetTemplateSnap(bool enabled)
    {
        if (enabled == _snapTemplates)
            return;
        if (enabled)
        {
            Directory.CreateDirectory(_folder);
            using var file = new FileStream(TemplateSettingsPath, FileMode.OpenOrCreate);
        }
        else
            File.Delete(TemplateSettingsPath);
        _snapTemplates = enabled;
    }

    private void BeginTemplate(InkTemplateKind kind)
    {
        if (!CanEdit || !_document.Layers.Active.HasValue)
            return;
        ClearSelection();
        CloseWritingZoom();
        _templateKind = kind;
        _templateCanvas.Visibility = Visibility.Visible;
        UpdateWritingInput();
        Refresh();
    }

    private void CancelTemplate()
    {
        if (_templateKind == null)
            return;
        _templateKind = null;
        _templatePointer = null;
        _templateCanvas.ReleasePointerCaptures();
        _templateCanvas.Visibility = Visibility.Collapsed;
        _templatePreview.Data = _templateGrid.Data = null;
        _templateGridCamera = null;
        UpdateWritingInput();
    }

    private Point[][] TemplatePaths(InkTemplateKind kind, Point start, Point end)
    {
        double step = _snapTemplates ? InkTemplate.GridStep(_zoom) : 0;
        if (Distance(start, end) * _zoom < 6)
        {
            var size = kind is InkTemplateKind.Check or InkTemplateKind.Star ? 64 : 112;
            double width = size / _zoom;
            double height = kind == InkTemplateKind.Arrow ? 0 : (kind == InkTemplateKind.Frame ? .68 : 1) * width;
            if (CurrentPageSize is { } page)
            {
                if (start.X + width > page.Width)
                    start.X = Math.Max(0, page.Width - width - 2);
                if (start.Y + height > page.Height)
                    start.Y = Math.Max(0, page.Height - height - 2);
            }
            end = new(start.X + width, start.Y + height);
        }
        start = PutInsidePage(start, step);
        end = PutInsidePage(end, step);
        return InkTemplate.Paths(kind, start, end, step)
            .Select(path => path.Select(p => PutInsidePage(p, 0)).ToArray()).ToArray();
    }

    private Point PutInsidePage(Point point, double step)
    {
        if (step > 0)
            point = InkTemplate.Snap(point, step);
        if (CurrentPageSize is not { } size)
            return point;
        return new(Limit(point.X, size.Width, step), Limit(point.Y, size.Height, step));

        static double Limit(double value, double extent, double step)
        {
            double margin = Math.Min(2, extent / 2);
            double max = extent - margin;
            if (step > 0)
            {
                double last = Math.Floor(max / step) * step;
                if (last >= step)
                    return Math.Clamp(value, step, last);
            }
            return Math.Clamp(value, margin, max);
        }
    }

    private Color TemplateColor()
    {
        var color = _pens.TryGetValue(_tool, out var pen) && _tool != Tool.Marker ? pen.Color : Palette[0];
        return _paper == Paper.Oled && color == Palette[0] ? Colors.White : color;
    }

    private void CommitTemplate(InkTemplateKind kind, Point start, Point end)
    {
        var paths = TemplatePaths(kind, start, end);
        var builder = new InkStrokeBuilder();
        double width = TemplateStrokeWidth(kind);
        builder.SetDefaultDrawingAttributes(new InkDrawingAttributes
        {
            Color = TemplateColor(), Size = new Size(width, width), FitToCurve = false, IgnorePressure = true,
        });
        _document.Add(paths.Select(builder.CreateStroke).ToArray());
    }

    private void DrawTemplateOverlay(double width, double height)
    {
        if (_templateKind is not { } kind)
            return;
        Canvas.SetLeft(_templateHint, CurrentPageSize.HasValue ? Math.Max(16, _x + 8) : 16);
        Canvas.SetTop(_templateHint, CurrentPageSize.HasValue ? Math.Max(86, _y + 8) : 86);
        var camera = (width, height, _zoom, _x, _y);
        if (_snapTemplates && _templateGridCamera != camera)
        {
            var grid = new PathGeometry();
            double step = InkTemplate.GridStep(_zoom) * _zoom;
            for (double x = ((_x % step) + step) % step; x < width; x += step)
                AddPreviewPath(grid, [new(x, 0), new(x, height)]);
            for (double y = ((_y % step) + step) % step; y < height; y += step)
                AddPreviewPath(grid, [new(0, y), new(width, y)]);
            _templateGrid.Data = grid;
            _templateGridCamera = camera;
        }
        else if (!_snapTemplates)
        {
            _templateGrid.Data = null;
            _templateGridCamera = null;
        }
        if (_templatePointer == null)
            return;
        var preview = new PathGeometry();
        foreach (var path in TemplatePaths(kind, _templateStart, _templateEnd))
            AddPreviewPath(preview, path.Select(Screen).ToArray());
        _templatePreview.Stroke = Brush(TemplateColor());
        _templatePreview.StrokeThickness = Math.Max(1, TemplateStrokeWidth(kind) * _zoom);
        _templatePreview.Data = preview;
    }

    private static double TemplateStrokeWidth(InkTemplateKind kind) =>
        kind == InkTemplateKind.DotGrid ? 4 : 2.6;

    private static void AddPreviewPath(PathGeometry geometry, IReadOnlyList<Point> points)
    {
        var figure = new PathFigure { StartPoint = points[0], IsFilled = false };
        for (int i = 1; i < points.Count; i++)
            figure.Segments.Add(new LineSegment { Point = points[i] });
        geometry.Figures.Add(figure);
    }
}
