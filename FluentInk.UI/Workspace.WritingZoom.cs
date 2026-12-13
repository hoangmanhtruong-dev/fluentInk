using System.Numerics;
using FluentInk.InkEngine;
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
    private Border? _zoomPanel, _zoomOutline, _zoomPicker;
    private Canvas? _zoomSurface;
    private Image? _zoomPdf;
    private TileLayer? _zoomTiles;
    private InkCanvas? _zoomInk;
    private readonly RectangleGeometry _zoomClip = new();
    private readonly SolidColorBrush _zoomPaper = Brush(Colors.White);
    private Point? _zoomFocus;
    private Point _zoomOrigin, _zoomStrokeOrigin;
    private double _writingMagnification = 2;
    private bool _zoomWriting, _zoomStrokeUsesPressure;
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
        _zoomSurface = new Canvas { Height = 144, Background = _zoomPaper, Clip = _zoomClip };
        _zoomSurface.Children.Add(_zoomPdf);
        _zoomSurface.Children.Add(_zoomTiles.View);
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
            _zoomStrokeUsesPressure = e.CurrentPoint.PointerDevice.PointerDeviceType == PointerDeviceType.Pen;
            _zoomStrokePenId = _zoomStrokeUsesPressure ? ObservePen(e.CurrentPoint) : null;
            _zoomWriting = true;
            UpdateWritingInput();
        };
        presenter.StrokeInput.StrokeCanceled += (_, _) =>
        {
            if (_zoomInk == ink)
                FinishZoomStroke();
        };
        presenter.StrokesCollected += (_, _) => DryZoomStroke(ink, dryer);

        var commands = Row();
        commands.Children.Add(Button("Chọn vùng trên trang", "\uE7C8",
            () => PickWritingRegion(_zoomPicker?.Visibility != Visibility.Visible)));
        commands.Children.Add(Button("←", null, () => MoveWritingRegion(-1, 0)));
        commands.Children.Add(Button("→", null, () => MoveWritingRegion(1, 0)));
        commands.Children.Add(Button("↑", null, () => MoveWritingRegion(0, -1)));
        commands.Children.Add(Button("↓", null, () => MoveWritingRegion(0, 1)));
        var scale = new ComboBox { ItemsSource = new[] { "2×", "3×", "4×" }, SelectedIndex = (int)_writingMagnification - 2 };
        Windows.UI.Xaml.Automation.AutomationProperties.SetName(scale, "Mức phóng to khi viết");
        scale.SelectionChanged += (_, _) =>
        {
            if (CanEdit && scale.SelectedIndex >= 0)
            {
                _writingMagnification = scale.SelectedIndex + 2;
                UpdateWritingZoom();
            }
        };
        commands.Children.Add(scale);
        commands.Children.Add(Button("Đóng khung viết", "\uE894", ToggleWritingZoom));
        var content = new StackPanel { Spacing = 4 };
        content.Children.Add(commands);
        content.Children.Add(_zoomSurface);
        _zoomPanel = Dock(content, HorizontalAlignment.Stretch, VerticalAlignment.Bottom, new Thickness(20, 0, 20, 64));
        _zoomPanel.MaxWidth = 720;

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
            PickWritingRegion(false);
            e.Handled = true;
        };
        View.Children.Add(_zoomPicker);
        View.Children.Add(_zoomPanel);
        Select(_pens.ContainsKey(_tool) ? _tool : Tool.Pen);
        UpdateWritingZoom();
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
        UpdateWritingZoom();
    }

    private void UpdateWritingInput()
    {
        bool pen = !Presenting && !_busy && _pens.ContainsKey(_tool) && _document.Layers.Active.HasValue;
        bool picking = _zoomPicker?.Visibility == Visibility.Visible;
        _ink.InkPresenter.IsInputEnabled = pen && !_zoomWriting && !picking && _templateKind == null;
        if (_zoomInk != null)
            _zoomInk.InkPresenter.IsInputEnabled = !_busy && !_wet && !picking && pen;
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
        bool dark = _paper == Paper.Oled;
        _zoomPaper.Color = dark ? Colors.Black : Colors.White;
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
        _zoomOutline!.Width = width * _zoom;
        _zoomOutline.Height = height * _zoom;
        var outline = (TranslateTransform)_zoomOutline.RenderTransform;
        var position = Screen(_zoomOrigin);
        outline.X = position.X;
        outline.Y = position.Y;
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
        int sensitivity = _zoomStrokeUsesPressure ? PressureForPen(_zoomStrokePenId) : InkStrokeProfile.NeutralPressure;
        _document.Add(batch.Select(source =>
        {
            var stroke = InkStrokeProfile.Apply(source, _penSettings.Smoothing, sensitivity);
            stroke.PointTransform *= Matrix3x2.CreateTranslation((float)origin.X, (float)origin.Y);
            return stroke;
        }));
    }

    private void FinishZoomStroke()
    {
        _zoomWriting = false;
        UpdateWritingInput();
        Refresh();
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
        _zoomPanel = _zoomOutline = _zoomPicker = null;
        _zoomSurface = null;
        _zoomPdf = null;
        _zoomTiles = null;
        _zoomInk = null;
        _zoomFocus = null;
        _zoomWriting = false;
        UpdateWritingInput();
    }
}
