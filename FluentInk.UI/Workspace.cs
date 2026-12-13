using FluentInk.InkEngine;
using Windows.Devices.Input;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.Core;
using Windows.UI.Input.Inking;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;

namespace FluentInk.UI;

internal sealed partial class Workspace : IDisposable
{
    private enum Tool
    {
        Pen,
        Fountain,
        Marker,
        Eraser,
        SegmentEraser,
        Lasso,
    }

    private InkDocument _document = new();
    private readonly InkCanvas _ink = new()
    {
        HorizontalAlignment = HorizontalAlignment.Left,
        VerticalAlignment = VerticalAlignment.Top,
    };
    private readonly Grid _field = new() { Background = Brush(Colors.Transparent) };
    private readonly TileLayer _tiles;
    private readonly InkSynchronizer _dryer;
    private readonly Button _undo = new() { Content = "↶  Hoàn tác", IsEnabled = false };
    private readonly Dictionary<Tool, Button> _tools = [];
    private readonly Dictionary<uint, Point> _navigation = [];
    private Tool _tool;
    private uint? _eraser;
    private uint? _inkPanPointer;
    private Point _inkPanPoint;
    private Point _last;
    private double _zoom = 1,
        _x,
        _y;
    private bool _wet,
        _penInRange,
        _framePending;
    public Grid View { get; } =
        new() { RequestedTheme = ElementTheme.Light, Background = Brush(Colors.White) };

    private static SolidColorBrush Brush(Color color) => new(color);

    public Workspace(System.Windows.Window window)
    {
        _window = window;
        _tiles = new TileLayer(_document);
        _field.Children.Add(_paperLayer.View);
        _field.Children.Add(_pdfLayer);
        _field.Children.Add(_tiles.View);
        var wetLayer = new Canvas();
        wetLayer.Children.Add(_ink);
        _field.Children.Add(wetLayer);
        InitializeRuler();
        InitializeTemplates();
        View.Children.Add(_field);
        var presenter = _ink.InkPresenter;
        presenter.InputDeviceTypes = CoreInputDeviceTypes.Pen | CoreInputDeviceTypes.Mouse;
        presenter.InputProcessingConfiguration.RightDragAction =
            InkInputRightDragAction.LeaveUnprocessed;
        var unprocessed = presenter.UnprocessedInput;
        unprocessed.PointerPressed += (_, e) =>
        {
            var point = e.CurrentPoint;
            if (TryBeginPenErase(point, InkLocalToScreen(point.Position)))
                return;
            if (_wet || !point.Properties.IsRightButtonPressed)
                return;
            _inkPanPointer = point.PointerId;
            _inkPanPoint = point.Position;
        };
        unprocessed.PointerMoved += (_, e) =>
        {
            var point = e.CurrentPoint;
            if (MovePenErase(point, InkLocalToScreen(point.Position)))
                return;
            if (_wet || point.PointerId != _inkPanPointer)
                return;
            _x += (point.Position.X - _inkPanPoint.X) * _zoom;
            _y += (point.Position.Y - _inkPanPoint.Y) * _zoom;
            _inkPanPoint = point.Position;
            ScheduleFrame();
        };
        unprocessed.PointerReleased += (_, e) =>
        {
            var point = e.CurrentPoint;
            if (!EndPenErase(point.PointerId, InkLocalToScreen(point.Position)))
                EndInkPan(point.PointerId);
        };
        unprocessed.PointerLost += (_, e) =>
        {
            if (!EndPenErase(e.CurrentPoint.PointerId))
                EndInkPan(e.CurrentPoint.PointerId);
        };
        _dryer = presenter.ActivateCustomDrying();
        InitializeSmartInput(presenter);
        presenter.StrokesCollected += (_, _) => Dry();
        BuildControls();
        InitializeCommands();
        Select(Tool.Pen);
        _field.SizeChanged += (_, _) =>
        {
            if (_fitPresentationOnResize)
            {
                _fitPresentationOnResize = false;
                if (InPdf)
                    FitPdf();
                else if (ActivePresentationFrame is { } frame)
                    FitCanvasFrame(frame);
            }
            Refresh();
        };
        _field.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(Pressed), true);
        _field.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler(Moved), true);
        _field.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler(Released), true);
        _field.PointerCanceled += CaptureEnded;
        _field.PointerCaptureLost += CaptureEnded;
        _field.PointerEntered += (_, e) =>
        {
            if (e.Pointer.PointerDeviceType == PointerDeviceType.Pen)
                _penInRange = true;
        };
        _field.PointerExited += (_, e) =>
        {
            if (e.Pointer.PointerDeviceType == PointerDeviceType.Pen)
                _penInRange = false;
        };
        _field.AddHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler(Wheel), true);
    }

    private void Dry()
    {
        var batch = _dryer.BeginDry();
        try
        {
            if (!_discardNativePenStroke)
                CommitNativeInk(batch);
            _discardNativePenStroke = false;
            _wet = false;
            _snap = null;
            _inkTimer.Stop();
            UpdateWritingInput();
            Refresh();
        }
        finally
        {
            _dryer.EndDry();
        }
    }

    private void CommitNativeInk(IReadOnlyList<InkStroke> batch)
    {
        if (!_strokeUsesPressure || _snap != null || batch.Count != 1
            || !TryPenGesture(batch[0], _origin, _zoom))
            _document.Add(batch.Select(ToWorld).ToArray());
    }

    private Point World(Point p) => new((p.X - _x) / _zoom, (p.Y - _y) / _zoom);

    private void EndInkPan(uint id)
    {
        if (_inkPanPointer == id)
            _inkPanPointer = null;
    }

    private void Pressed(object sender, PointerRoutedEventArgs e)
    {
        if (_zoomWriting || _templateKind != null)
            return;
        var point = e.GetCurrentPoint(_field);
        if (TryBeginPenErase(point, point.Position))
        {
            _field.CapturePointer(e.Pointer);
            e.Handled = true;
            return;
        }
        if (FromRuler(e) || RulerIsActive || _penErasePointer != null)
            return;
        bool touch = e.Pointer.PointerDeviceType == PointerDeviceType.Touch;
        bool erases = _tool is Tool.Eraser or Tool.SegmentEraser;
        if (!erases && point.Properties.IsRightButtonPressed)
            return;
        if (_wet || (touch && _penInRange))
            return;
        if (
            touch
            || point.Properties.IsMiddleButtonPressed
            || point.Properties.IsRightButtonPressed
        )
        {
            if (_eraser != null)
                return;
            _navigation[e.Pointer.PointerId] = point.Position;
        }
        else if (_tool == Tool.Lasso && _selectionPointer == null)
        {
            BeginSelection(e, point.Position);
            return;
        }
        else if (erases && _eraser == null && _navigation.Count == 0)
        {
            if (!_field.CapturePointer(e.Pointer))
                return;
            _eraser = e.Pointer.PointerId;
            _last = World(point.Position);
            EraseAt(_last);
            ScheduleFrame();
            e.Handled = true;
            return;
        }
        else
            return;
        _field.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void Moved(object sender, PointerRoutedEventArgs e)
    {
        if (_zoomWriting || _templateKind != null)
            return;
        var point = e.GetCurrentPoint(_field);
        if (MovePenErase(point, point.Position))
        {
            e.Handled = true;
            return;
        }
        if (FromRuler(e) || RulerIsActive)
            return;
        uint id = e.Pointer.PointerId;
        var p = point.Position;
        if (_selectionPointer == id)
        {
            MoveSelection(p);
            return;
        }
        if (_eraser == id)
        {
            var points = e.GetIntermediatePoints(_field);
            if (points.Count == 0)
                EraseAt(World(p));
            for (int i = points.Count - 1; i >= 0; --i)
                EraseAt(World(points[i].Position));
            ScheduleFrame();
        }
        else if (_navigation.TryGetValue(id, out var old))
        {
            _navigation[id] = p;
            if (_wet || (e.Pointer.PointerDeviceType == PointerDeviceType.Touch && _penInRange))
                return;
            if (_navigation.Count == 2)
            {
                var anchor = _navigation.First(kv => kv.Key != id).Value;
                double Distance(Point a) =>
                    Math.Sqrt(Math.Pow(a.X - anchor.X, 2) + Math.Pow(a.Y - anchor.Y, 2));
                if (Distance(old) > 1)
                    Zoom(anchor, Distance(p) / Distance(old));
            }
            else
            {
                _x += p.X - old.X;
                _y += p.Y - old.Y;
            }
            ScheduleFrame();
        }
    }

    private void EraseAt(Point next)
    {
        _document.Erase(_last, next, 5 / _zoom, segments: _tool == Tool.SegmentEraser);
        _last = next;
    }

    private void Released(object sender, PointerRoutedEventArgs e) => EndPointer(e, true);

    private void CaptureEnded(object sender, PointerRoutedEventArgs e) => EndPointer(e, false);

    private void EndPointer(PointerRoutedEventArgs e, bool released)
    {
        if (EndPenErase(e.Pointer.PointerId, released ? e.GetCurrentPoint(_field).Position : null))
        {
            _field.ReleasePointerCapture(e.Pointer);
            e.Handled = true;
            return;
        }
        if (FromRuler(e))
            return;
        if (_selectionPointer == e.Pointer.PointerId)
        {
            EndSelection();
            _field.ReleasePointerCapture(e.Pointer);
            return;
        }
        bool captured = _navigation.Remove(e.Pointer.PointerId);
        if (_eraser == e.Pointer.PointerId)
        {
            if (released)
                EraseAt(World(e.GetCurrentPoint(_field).Position));
            _eraser = null;
            _document.FinishErase();
            ScheduleFrame();
            _undo.IsEnabled = _document.CanUndo;
            _redo.IsEnabled = _document.CanRedo;
            captured = true;
        }
        if (captured)
            _field.ReleasePointerCapture(e.Pointer);
    }

    private void Wheel(object sender, PointerRoutedEventArgs e)
    {
        if (FromRuler(e) || RulerIsActive || _wet || _zoomWriting || _templatePointer != null
            || _eraser != null || _penErasePointer != null)
            return;
        var p = e.GetCurrentPoint(_field);
        Zoom(p.Position, Math.Pow(1.15, p.Properties.MouseWheelDelta / 120.0));
        ScheduleFrame();
        e.Handled = true;
    }

    private void Zoom(Point anchor, double factor)
    {
        var world = World(anchor);
        _zoom = Math.Clamp(_zoom * factor, 0.125, 8);
        _x = anchor.X - world.X * _zoom;
        _y = anchor.Y - world.Y * _zoom;
    }

    private void ScheduleFrame()
    {
        if (_framePending)
            return;
        _framePending = true;
        CompositionTarget.Rendering += OnFrame;
    }

    private void OnFrame(object? sender, object e)
    {
        CompositionTarget.Rendering -= OnFrame;
        _framePending = false;
        Refresh();
    }

    private void Refresh()
    {
        double w = _field.ActualWidth,
            h = _field.ActualHeight;
        if (w <= 0 || h <= 0)
            return;
        UpdatePaper(w, h);
        var offset = _wet ? Screen(_origin) : new Point(0, 0);
        _ink.Width = (w + Math.Max(0, -offset.X)) / _zoom;
        _ink.Height = (h + Math.Max(0, -offset.Y)) / _zoom;
        _wetTransform.ScaleX = _wetTransform.ScaleY = _zoom;
        _wetTransform.TranslateX = offset.X;
        _wetTransform.TranslateY = offset.Y;
        _ink.RenderTransform = _wetTransform;
        DrawOverlay();
        UpdateSearchHighlight();
        _tiles.Update(
            _zoom,
            _x,
            _y,
            w,
            h,
            _field.XamlRoot?.RasterizationScale ?? 1,
            _paper == Paper.Oled,
            CurrentPageSize
        );
        _undo.IsEnabled = _document.CanUndo;
        _redo.IsEnabled = _document.CanRedo;
        UpdateRuler();
        UpdateFrameVisuals(w, h);
        UpdatePresentationVisuals();
        UpdateWritingZoom();
        DrawTemplateOverlay(w, h);
    }

    public void Dispose()
    {
        CompositionTarget.Rendering -= OnFrame;
        ShutdownCommands();
        CloseWritingZoom();
        _paperLayer.Dispose();
        _tiles.Dispose();
    }
}
