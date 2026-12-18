using System.Numerics;
using FluentInk.InkEngine;
using FluentInk.UI.Services;
using Windows.Devices.Input;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.Core;
using Windows.UI.Input.Inking;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace FluentInk.UI;

internal sealed partial class Workspace
{
    private Border? _zoomPanel, _zoomOutline, _zoomPicker, _zoomAutoZone;
    private Windows.UI.Xaml.Controls.Primitives.ToggleButton? _zoomAutoBtn;
    private Canvas? _zoomSurface;
    private Image? _zoomPdf;
    private TileLayer? _zoomTiles;
    private InkCanvas? _zoomInk;
    private Windows.UI.Xaml.Shapes.Polyline? _zoomWetLine;
    private readonly RectangleGeometry _zoomClip = new();
    private readonly SolidColorBrush _zoomPaper = Brush(Colors.White);
    private Point? _zoomFocus;
    private Point _zoomOrigin, _zoomStrokeOrigin;
    private double _writingMagnification = 2, _zoomStrokeScale = 1;
    private double? _zoomLineStartX;
    private bool _zoomWriting, _zoomStrokeUsesPressure;
    private bool _zoomAutoAdvance = true, _zoomPendingAutoAdvance;
    private Guid? _zoomStrokePenId;

    private void ToggleWritingZoom()
    {
        if (!CanEdit)
            return;
        CancelTemplate();
        if (_zoomPanel != null)
        {
            CloseWritingZoom();
            return;
        }

        _zoomTiles = new TileLayer(_document, capacity: 16);
        _zoomPdf = new Image { Stretch = Stretch.Fill, IsHitTestVisible = false };
        var ink = _zoomInk = new InkCanvas();
        _zoomInk.RenderTransform = new ScaleTransform();
        _zoomWetLine = new Windows.UI.Xaml.Shapes.Polyline
        {
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
        };
        _zoomAutoZone = new Border
        {
            IsHitTestVisible = false,
            Background = Brush(Color.FromArgb(24, 0, 134, 120)),
            BorderBrush = Brush(Color.FromArgb(110, 0, 134, 120)),
            BorderThickness = new Thickness(1.5, 0, 0, 0),
        };
        _zoomSurface = new Canvas { Height = 144, Background = _zoomPaper, Clip = _zoomClip };
        _zoomSurface.Children.Add(_zoomPdf);
        _zoomSurface.Children.Add(_zoomTiles.View);
        _zoomSurface.Children.Add(_zoomAutoZone);
        _zoomSurface.Children.Add(_zoomWetLine);
        _zoomSurface.Children.Add(_zoomInk);
        _zoomSurface.SizeChanged += (_, _) => UpdateWritingZoom();

        var presenter = _zoomInk.InkPresenter;
        presenter.InputDeviceTypes = CoreInputDeviceTypes.Pen | CoreInputDeviceTypes.Mouse;
        presenter.InputProcessingConfiguration.RightDragAction = InkInputRightDragAction.LeaveUnprocessed;
        var dryer = presenter.ActivateCustomDrying();
        presenter.StrokeInput.StrokeStarted += (_, e) =>
        {
            var p = e.CurrentPoint.Properties;
            if (_zoomInk != ink || !CanEdit || p.IsEraser || p.IsInverted || p.IsBarrelButtonPressed)
                return;
            _zoomStrokeOrigin = _zoomOrigin;
            _zoomStrokeScale = _zoom * _writingMagnification;
            _zoomStrokeUsesPressure = e.CurrentPoint.PointerDevice.PointerDeviceType == PointerDeviceType.Pen;
            _zoomStrokePenId = _zoomStrokeUsesPressure ? ObservePen(e.CurrentPoint) : null;
            _zoomWriting = true;
            BeginZoomWetPreview(e.CurrentPoint.Position);
            UpdateWritingInput();
        };
        presenter.StrokeInput.StrokeContinued += (_, e) =>
        {
            if (_zoomInk == ink && _zoomWriting)
                AppendZoomWetPreview(e.CurrentPoint.Position);
        };
        presenter.StrokeInput.StrokeCanceled += (_, _) =>
        {
            if (_zoomInk == ink)
                FinishZoomStroke();
        };
        presenter.StrokesCollected += (_, _) => DryZoomStroke(ink, dryer);

        var commands = Row();
        commands.Children.Add(Button(Loc.T("Zoom.PickRegion"), "\uE7C8",
            () => PickWritingRegion(_zoomPicker?.Visibility != Visibility.Visible)));
        commands.Children.Add(Button("←", null, () => MoveWritingRegion(-1, 0)));
        commands.Children.Add(Button("→", null, () => MoveWritingRegion(1, 0)));
        commands.Children.Add(Button("↑", null, () => MoveWritingRegion(0, -1)));
        commands.Children.Add(Button("↓", null, () => MoveWritingRegion(0, 1)));
        commands.Children.Add(Button("↵", null, WrapWritingLine));
        _zoomAutoBtn = new Windows.UI.Xaml.Controls.Primitives.ToggleButton
        {
            Content = "Auto 80%",
            IsChecked = _zoomAutoAdvance,
            Height = 32,
            Padding = new Thickness(8, 0, 8, 0),
            FontSize = 12,
        };
        _zoomAutoBtn.Click += (_, _) =>
        {
            _zoomAutoAdvance = _zoomAutoBtn.IsChecked == true;
            UpdateWritingAutoZone();
        };
        commands.Children.Add(_zoomAutoBtn);
        var scale = new ComboBox { ItemsSource = new[] { "2×", "3×", "4×" }, SelectedIndex = (int)_writingMagnification - 2 };
        Windows.UI.Xaml.Automation.AutomationProperties.SetName(scale, Loc.T("Zoom.Magnification"));
        scale.SelectionChanged += (_, _) =>
        {
            if (CanEdit && scale.SelectedIndex >= 0)
            {
                _writingMagnification = scale.SelectedIndex + 2;
                UpdateWritingZoom();
            }
        };
        commands.Children.Add(scale);
        commands.Children.Add(Button(Loc.T("Zoom.CloseBox"), "\uE894", ToggleWritingZoom));
        var content = new StackPanel { Spacing = 4 };
        content.Children.Add(commands);
        content.Children.Add(_zoomSurface);
        _zoomPanel = Dock(content, HorizontalAlignment.Stretch, VerticalAlignment.Bottom, new Thickness(20, 0, 20, 64));
        _zoomPanel.MaxWidth = 720;
        _zoomPanel.RequestedTheme = _theme.XamlTheme;

        _zoomOutline = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            BorderBrush = Brush(Accent),
            BorderThickness = new Thickness(2),
            RenderTransform = new TranslateTransform(),
            IsHitTestVisible = false,
        };
        _field.Children.Add(_zoomOutline);
        _zoomPicker = new Border { Background = Brush(Colors.Transparent), Visibility = Visibility.Collapsed };
        _zoomPicker.PointerPressed += (_, e) =>
        {
            _zoomFocus = World(e.GetCurrentPoint(_field).Position);
            _zoomLineStartX = _zoomFocus.Value.X;
            PickWritingRegion(false);
            e.Handled = true;
        };
        View.Children.Add(_zoomPicker);
        View.Children.Add(_zoomPanel);
        Select(_pens.ContainsKey(_tool) ? _tool : Tool.Pen);
        UpdateWritingZoom();
        RefreshRightSidebarVisuals();
    }

    private void PickWritingRegion(bool picking)
    {
        if (_zoomPicker == null || !CanEdit)
            return;
        _zoomPicker.Visibility = picking ? Visibility.Visible : Visibility.Collapsed;
        UpdateWritingInput();
        UpdateWritingZoom();
    }

    private void MoveWritingRegion(int x, int y)
    {
        if (!CanEdit || _zoomFocus is not { } focus || _zoomInk == null)
            return;
        _zoomFocus = new Point(focus.X + x * _zoomInk.Width * .8, focus.Y + y * _zoomInk.Height * .8);
        if (y != 0)
            _zoomLineStartX = _zoomFocus.Value.X;
        UpdateWritingZoom();
    }

    private void WrapWritingLine()
    {
        if (!CanEdit || _zoomFocus is not { } focus || _zoomInk == null)
            return;
        double viewW = _zoomInk.Width;
        double viewH = _zoomInk.Height;
        double targetX = _zoomLineStartX ?? (CurrentPageSize != null ? viewW / 2 : focus.X);
        _zoomFocus = new Point(targetX, focus.Y + viewH * 0.78);
        UpdateWritingZoom();
    }

    private void AdvanceWritingRegion()
    {
        if (!CanEdit || _zoomFocus is not { } focus || _zoomInk == null)
            return;
        double viewW = _zoomInk.Width;
        double viewH = _zoomInk.Height;
        _zoomLineStartX ??= focus.X;
        double stepX = viewW * 0.65;
        if (CurrentPageSize is { } page)
        {
            double maxFocusX = Math.Max(viewW / 2, page.Width - viewW / 2);
            bool atRightEdge = focus.X >= maxFocusX - 4;
            if (atRightEdge)
            {
                double nextX = Math.Clamp(_zoomLineStartX.Value, viewW / 2, maxFocusX);
                double nextY = Math.Min(focus.Y + viewH * 0.78, Math.Max(viewH / 2, page.Height - viewH / 2));
                _zoomFocus = new Point(nextX, nextY);
            }
            else
            {
                _zoomFocus = new Point(Math.Min(focus.X + stepX, maxFocusX), focus.Y);
            }
        }
        else
        {
            _zoomFocus = new Point(focus.X + stepX, focus.Y);
        }
        UpdateWritingZoom();
    }

    private void UpdateWritingAutoZone()
    {
        if (_zoomAutoZone == null || _zoomSurface == null)
            return;
        if (!_zoomAutoAdvance || _zoomSurface.ActualWidth <= 0 || _zoomSurface.ActualHeight <= 0)
        {
            _zoomAutoZone.Visibility = Visibility.Collapsed;
            return;
        }
        double zoneStart = _zoomSurface.ActualWidth * 0.80;
        _zoomAutoZone.Visibility = Visibility.Visible;
        _zoomAutoZone.Width = Math.Max(0, _zoomSurface.ActualWidth - zoneStart);
        _zoomAutoZone.Height = _zoomSurface.ActualHeight;
        Canvas.SetLeft(_zoomAutoZone, zoneStart);
        Canvas.SetTop(_zoomAutoZone, 0);
    }

    private void UpdateWritingInput()
    {
        bool pen = !Presenting && !_busy && !IsGuideOpen && !IsLeftFileDrawerOpen && _pens.ContainsKey(_tool) && _document.Layers.Active.HasValue;
        bool picking = _zoomPicker?.Visibility == Visibility.Visible;
        _ink.InkPresenter.IsInputEnabled = pen && !_zoomWriting && !picking && _templateKind == null && !_audioTapSeekMode;
        if (_zoomInk != null)
            _zoomInk.InkPresenter.IsInputEnabled = !_busy && !_wet && !picking && !IsGuideOpen && pen;
    }

    private void UpdateWritingZoom()
    {
        if (_zoomSurface == null || _zoomInk == null || _zoomWriting
            || _zoomSurface.ActualWidth <= 0 || _zoomSurface.ActualHeight <= 0)
            return;
        double scale = _zoom * _writingMagnification;
        var focus = _zoomFocus ?? World(new Point(_field.ActualWidth / 2, _field.ActualHeight / 2));
        double width = _zoomSurface.ActualWidth / scale, height = _zoomSurface.ActualHeight / scale;
        var page = CurrentPageSize;
        if (page is { } size)
        {
            width = Math.Min(width, size.Width);
            height = Math.Min(height, size.Height);
            focus.X = Math.Clamp(focus.X, width / 2, Math.Max(width / 2, size.Width - width / 2));
            focus.Y = Math.Clamp(focus.Y, height / 2, Math.Max(height / 2, size.Height - height / 2));
        }
        _zoomFocus = focus;
        _zoomOrigin = new Point(focus.X - width / 2, focus.Y - height / 2);
        bool dark = IsDarkBoard;
        var bgRgb = FluentInk.Core.BoardColorInfo.SurfaceRgb(EffectiveBoardColor);
        _zoomPaper.Color = Color.FromArgb(255, bgRgb.R, bgRgb.G, bgRgb.B);
        _zoomClip.Rect = new Rect(0, 0, width * scale, height * scale);
        _zoomInk.Width = width;
        _zoomInk.Height = height;
        var transform = (ScaleTransform)_zoomInk.RenderTransform;
        transform.ScaleX = transform.ScaleY = scale;
        _zoomPdf!.Source = InPdf ? _pdfImage.Source : null;
        if (page is { } pdfSize && _zoomPdf.Source != null)
        {
            _zoomPdf.Width = pdfSize.Width * scale;
            _zoomPdf.Height = pdfSize.Height * scale;
            Canvas.SetLeft(_zoomPdf, -_zoomOrigin.X * scale);
            Canvas.SetTop(_zoomPdf, -_zoomOrigin.Y * scale);
        }
        _zoomTiles!.Update(scale, -_zoomOrigin.X * scale, -_zoomOrigin.Y * scale,
            width * scale, height * scale, _field.XamlRoot?.RasterizationScale ?? 1, dark, page);
        UpdateZoomInkOpacity();
        _zoomOutline!.Width = width * _zoom;
        _zoomOutline.Height = height * _zoom;
        var outline = (TranslateTransform)_zoomOutline.RenderTransform;
        var position = Screen(_zoomOrigin);
        outline.X = position.X;
        outline.Y = position.Y;
        UpdateWritingAutoZone();
    }

    private void DryZoomStroke(InkCanvas ink, InkSynchronizer dryer)
    {
        var strokes = dryer.BeginDry();
        try
        {
            if (_zoomInk == ink)
            {
                if (_zoomWriting)
                    CommitZoomInk(strokes, _zoomStrokeOrigin);
                FinishZoomStroke();
            }
        }
        finally
        {
            dryer.EndDry();
        }
    }

    private void CommitZoomInk(IEnumerable<InkStroke> strokes, Point origin)
    {
        var batch = strokes as IReadOnlyList<InkStroke> ?? strokes.ToArray();
        if (_zoomStrokeUsesPressure && batch.Count == 1
            && TryPenGesture(batch[0], origin, _zoom * _writingMagnification))
            return;
        if (_zoomAutoAdvance && batch.Count > 0 && _zoomSurface != null && _zoomSurface.ActualWidth > 0)
        {
            double maxRightScreenX = batch.Max(s => s.BoundingRect.X + s.BoundingRect.Width) * _zoomStrokeScale;
            if (maxRightScreenX >= _zoomSurface.ActualWidth * 0.80)
                _zoomPendingAutoAdvance = true;
        }
        int sensitivity = _zoomStrokeUsesPressure ? PressureForPen(_zoomStrokePenId) : InkStrokeProfile.NeutralPressure;
        _document.Add(batch.Select(source =>
        {
            var stroke = InkStrokeProfile.Apply(source, _penSettings.Smoothing, sensitivity);
            stroke.PointTransform *= Matrix3x2.CreateTranslation((float)origin.X, (float)origin.Y);
            return FinalizeDryAttributes(stroke);
        }));
    }

    private bool IsZoomInkOversized => _zoomInk != null && (_zoomInk.Width > 3800 || _zoomInk.Height > 3800);

    private void UpdateZoomInkOpacity()
    {
        if (_zoomInk == null)
            return;
        if (IsZoomInkOversized)
            _zoomInk.Opacity = 0.01;
        else
            _zoomInk.Opacity = _tool == Tool.Marker ? (IsDarkBoard ? 0.80 : 0.60) : 1.0;
    }

    private void BeginZoomWetPreview(Point local)
    {
        if (_zoomWetLine == null)
            return;
        if (!IsZoomInkOversized || !_pens.TryGetValue(_tool, out var preset))
        {
            _zoomWetLine.Points.Clear();
            _zoomWetLine.Visibility = Visibility.Collapsed;
            UpdateZoomInkOpacity();
            return;
        }
        _zoomWetLine.Stroke = Brush(ActiveToolDisplayColor());
        _zoomWetLine.Opacity = _tool == Tool.Marker ? (IsDarkBoard ? 0.80 : 0.60) : 1.0;
        _zoomWetLine.StrokeThickness = WetPreviewThickness(_tool, preset.Width, _zoomStrokeScale, _zoomStrokeUsesPressure);
        _zoomWetLine.Points.Clear();
        var p0 = new Point(local.X * _zoomStrokeScale, local.Y * _zoomStrokeScale);
        _zoomWetLine.Points.Add(p0);
        _zoomWetLine.Points.Add(new Point(p0.X + 0.1, p0.Y));
        _zoomWetLine.Visibility = Visibility.Visible;
        UpdateZoomInkOpacity();
    }

    private void AppendZoomWetPreview(Point local)
    {
        if (_zoomWetLine == null || _zoomWetLine.Visibility != Visibility.Visible)
            return;
        var pt = new Point(local.X * _zoomStrokeScale, local.Y * _zoomStrokeScale);
        if (_zoomWetLine.Points.Count == 0 || Distance(pt, _zoomWetLine.Points[^1]) > 0.75)
            _zoomWetLine.Points.Add(pt);
    }

    private void FinishZoomStroke()
    {
        _zoomWriting = false;
        bool shouldAdvance = _zoomPendingAutoAdvance;
        _zoomPendingAutoAdvance = false;
        if (_zoomWetLine != null)
        {
            _zoomWetLine.Points.Clear();
            _zoomWetLine.Visibility = Visibility.Collapsed;
        }
        UpdateZoomInkOpacity();
        UpdateWritingInput();
        Refresh();
        if (shouldAdvance)
            AdvanceWritingRegion();
    }

    private void CloseWritingZoom()
    {
        if (_zoomPanel == null)
            return;
        _zoomInk!.InkPresenter.IsInputEnabled = false;
        View.Children.Remove(_zoomPanel);
        View.Children.Remove(_zoomPicker!);
        _field.Children.Remove(_zoomOutline!);
        _zoomTiles!.Dispose();
        _zoomPanel = _zoomOutline = _zoomPicker = _zoomAutoZone = null;
        _zoomAutoBtn = null;
        _zoomSurface = null;
        _zoomPdf = null;
        _zoomTiles = null;
        _zoomInk = null;
        _zoomWetLine = null;
        _zoomFocus = null;
        _zoomLineStartX = null;
        _zoomWriting = false;
        _zoomPendingAutoAdvance = false;
        UpdateWritingInput();
        RefreshRightSidebarVisuals();
    }
}
