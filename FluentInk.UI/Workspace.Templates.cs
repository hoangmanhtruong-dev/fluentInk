using System.IO;
using FluentInk.InkEngine;
using FluentInk.UI.Services;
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
            var allKinds = Enum.GetValues<InkTemplateKind>();
            InkTemplateCategory? activeCategory = null;
            InkTemplateKind? selectedKind = allKinds[0];

            var grid = new Grid
            {
                ColumnSpacing = 8,
                RowSpacing = 8,
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            const int Columns = 4;
            for (int c = 0; c < Columns; c++)
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var gridScroll = new ScrollViewer
            {
                Content = grid,
                MaxHeight = 320,
                MinWidth = 490,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            };

            var catRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 4,
            };
            var catButtons = new List<(InkTemplateCategory? Cat, Button Btn)>();
            ContentDialog? dialog = null;

            FrameworkElement BuildTemplateCard(InkTemplateKind kind, bool selected, Action onSelect, Action onDouble)
            {
                var stack = new StackPanel
                {
                    Spacing = 5,
                    HorizontalAlignment = HorizontalAlignment.Center,
                };
                var previewCanvas = new Canvas
                {
                    Width = 88,
                    Height = 52,
                    IsHitTestVisible = false,
                };

                var paths = InkTemplate.Paths(kind, new Point(10, 6), new Point(78, 46), 0);
                if (paths.Length > 0)
                {
                    double minX = double.MaxValue, minY = double.MaxValue;
                    double maxX = double.MinValue, maxY = double.MinValue;
                    foreach (var path in paths)
                    {
                        foreach (var pt in path)
                        {
                            minX = Math.Min(minX, pt.X);
                            minY = Math.Min(minY, pt.Y);
                            maxX = Math.Max(maxX, pt.X);
                            maxY = Math.Max(maxY, pt.Y);
                        }
                    }
                    double spanW = Math.Max(1, maxX - minX);
                    double spanH = Math.Max(1, maxY - minY);
                    double scale = Math.Min(74.0 / spanW, 42.0 / spanH);
                    double ox = (88.0 - spanW * scale) / 2.0 - minX * scale;
                    double oy = (52.0 - spanH * scale) / 2.0 - minY * scale;

                    var geo = new PathGeometry();
                    foreach (var path in paths)
                    {
                        if (path.Length == 0) continue;
                        var scaled = path.Select(pt => new Point(pt.X * scale + ox, pt.Y * scale + oy)).ToArray();
                        if (scaled.Length == 1)
                        {
                            AddPreviewPath(geo, [scaled[0], new Point(scaled[0].X + 1.5, scaled[0].Y + 0.5)]);
                        }
                        else
                        {
                            AddPreviewPath(geo, scaled);
                        }
                    }
                    previewCanvas.Children.Add(new ShapePath
                    {
                        Data = geo,
                        Stroke = selected ? _theme.AccentBrush : _theme.TextPrimary,
                        StrokeThickness = kind == InkTemplateKind.DotGrid ? 2.6 : 1.7,
                        StrokeStartLineCap = PenLineCap.Round,
                        StrokeEndLineCap = PenLineCap.Round,
                        StrokeLineJoin = PenLineJoin.Round,
                    });
                }

                var label = new TextBlock
                {
                    Text = Loc.T($"Template.{kind}"),
                    FontSize = 11.5,
                    FontWeight = selected ? Windows.UI.Text.FontWeights.SemiBold : Windows.UI.Text.FontWeights.Normal,
                    Foreground = selected ? _theme.TextPrimary : _theme.TextSecondary,
                    TextAlignment = TextAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    MaxWidth = 104,
                };
                stack.Children.Add(previewCanvas);
                stack.Children.Add(label);

                var cardBtn = new Button
                {
                    Content = stack,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Center,
                    Padding = new Thickness(6, 8, 6, 8),
                    CornerRadius = new CornerRadius(10),
                    Background = selected
                        ? _theme.ActiveChip
                        : Brush(Color.FromArgb(_theme.IsDark ? (byte)20 : (byte)10, 128, 140, 148)),
                    BorderBrush = selected ? _theme.AccentBrush : _theme.DockBorder,
                    BorderThickness = new Thickness(selected ? 1.8 : 1),
                };
                cardBtn.Click += (_, _) => onSelect();
                cardBtn.DoubleTapped += (_, e) =>
                {
                    e.Handled = true;
                    onDouble();
                };
                Windows.UI.Xaml.Automation.AutomationProperties.SetName(cardBtn, Loc.T($"Template.{kind}"));
                return cardBtn;
            }

            void RebuildGrid()
            {
                grid.Children.Clear();
                grid.RowDefinitions.Clear();
                var filtered = allKinds
                    .Where(k => !activeCategory.HasValue || InkTemplate.CategoryOf(k) == activeCategory.Value)
                    .ToList();
                if (filtered.Count > 0 && (!selectedKind.HasValue || !filtered.Contains(selectedKind.Value)))
                    selectedKind = filtered[0];

                int rows = (filtered.Count + Columns - 1) / Columns;
                for (int r = 0; r < rows; r++)
                    grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                for (int i = 0; i < filtered.Count; i++)
                {
                    var kind = filtered[i];
                    var card = BuildTemplateCard(
                        kind,
                        selectedKind == kind,
                        onSelect: () =>
                        {
                            selectedKind = kind;
                            RebuildGrid();
                        },
                        onDouble: () =>
                        {
                            if (!_document.Layers.Active.HasValue)
                                return;
                            choice = kind;
                            dialog?.Hide();
                        }
                    );
                    Grid.SetRow(card, i / Columns);
                    Grid.SetColumn(card, i % Columns);
                    grid.Children.Add(card);
                }

                foreach (var (cat, b) in catButtons)
                {
                    bool selected = cat == activeCategory;
                    b.Background = selected ? _theme.ActiveChip : Brush(Colors.Transparent);
                    b.BorderBrush = selected ? _theme.AccentBrush : _theme.DockBorder;
                    b.BorderThickness = new Thickness(1);
                }
            }

            foreach (var (cat, key) in new (InkTemplateCategory?, string)[]
            {
                (null, "Template.CatAll"),
                (InkTemplateCategory.Basic, "Template.CatBasic"),
                (InkTemplateCategory.Geometry, "Template.CatGeometry"),
                (InkTemplateCategory.ArrowsAndDiagrams, "Template.CatDiagrams"),
                (InkTemplateCategory.MathAndScience, "Template.CatMath"),
            })
            {
                var captured = cat;
                var btn = Button(Loc.T(key), null, () =>
                {
                    activeCategory = captured;
                    RebuildGrid();
                });
                btn.FontSize = 12;
                btn.Padding = new Thickness(8, 4, 8, 4);
                btn.MinHeight = 28;
                catButtons.Add((captured, btn));
                catRow.Children.Add(btn);
            }
            RebuildGrid();

            var catScroll = new ScrollViewer
            {
                Content = catRow,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            };

            var snap = new ToggleSwitch
            {
                Header = Loc.T("Template.SnapHeader"),
                IsOn = _snapTemplates,
                OnContent = Loc.T("Common.On"),
                OffContent = Loc.T("Common.Off"),
            };
            var help = new TextBlock
            {
                Text = _document.Layers.Active.HasValue
                    ? Loc.T("Template.HintBody")
                    : Loc.T("Template.HintNoLayer"),
                TextWrapping = TextWrapping.Wrap,
            };
            var panel = new StackPanel { Spacing = 8 };
            panel.Children.Add(catScroll);
            panel.Children.Add(gridScroll);
            panel.Children.Add(snap);
            panel.Children.Add(help);
            dialog = FeatureDialog(
                Loc.T("Template.Title"),
                Loc.T("Sub.Templates"),
                "\uE80A",
                Windows.UI.Color.FromArgb(255, 0, 134, 120),
                panel,
                primary: Loc.T("Template.PlaceBtn"),
                close: Loc.T("Common.Close"),
                defaultButton: ContentDialogButton.Primary,
                minWidth: 530
            );
            dialog.IsPrimaryButtonEnabled = _document.Layers.Active.HasValue;
            var result = await ShowTrackedDialogAsync(dialog);
            SetTemplateSnap(snap.IsOn);
            if (result == ContentDialogResult.Primary && selectedKind.HasValue)
                choice = selectedKind.Value;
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
        _settings?.Update(s => s with { SnapTemplates = enabled });
    }

    private void BeginTemplate(InkTemplateKind kind)
    {
        if (!CanEdit || !_document.Layers.Active.HasValue)
            return;
        ClearSelection();
        CloseWritingZoom();
        _templateKind = kind;
        if (_templateHint.Child is TextBlock hintTb)
            hintTb.Text = Loc.T("Template.HintOverlay");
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
            var size = kind is InkTemplateKind.Check or InkTemplateKind.Star ? 64
                : kind is InkTemplateKind.Axes2D or InkTemplateKind.Cuboid3D or InkTemplateKind.Cylinder3D ? 160
                : kind == InkTemplateKind.NumberLine ? 220
                : 112;
            double width = size / _zoom;
            double height = kind switch
            {
                InkTemplateKind.Arrow => 0,
                InkTemplateKind.Frame => .68 * width,
                InkTemplateKind.NumberLine => .28 * width,
                InkTemplateKind.RightTriangle => .8 * width,
                InkTemplateKind.Cylinder3D => 1.2 * width,
                _ => width,
            };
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
        return ResolveDisplayColor(color);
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
