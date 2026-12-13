using System.Diagnostics;
using System.Numerics;
using FluentInk.Core;
using FluentInk.InkEngine;
using Windows.Devices.Input;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.Input.Inking;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Shapes;
using Item = FluentInk.Core.SpatialItem<Windows.UI.Input.Inking.InkStroke>;

namespace FluentInk.UI;

internal sealed partial class Workspace
{
    private readonly Canvas _selectionOverlay = new() { IsHitTestVisible = false };
    private readonly List<Item> _selected = [];
    private readonly List<Point> _lasso = [];
    private readonly List<Point> _wetSamples = [];
    private readonly DispatcherTimer _inkTimer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private Point _origin,
        _tipScreen,
        _anchor,
        _gestureStart,
        _delta;
    private long _motionTime,
        _tickTime;
    private bool _dragSelection,
        _snapChecked,
        _strokeUsesPressure;
    private Guid? _strokePenId;
    private Point[]? _snap;
    private uint? _selectionPointer;
    private Border? _actions;
    private static readonly Color Accent = Color.FromArgb(255, 0, 121, 112);

    private Point Screen(Point p) => new(p.X * _zoom + _x, p.Y * _zoom + _y);

    private static double Distance(Point a, Point b) =>
        Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));

    private void InitializeSmartInput(InkPresenter presenter)
    {
        presenter.StrokeInput.StrokeStarted += (_, e) =>
        {
            var point = e.CurrentPoint;
            _discardNativePenStroke = TryBeginPenErase(point, InkLocalToScreen(point.Position));
            if (_discardNativePenStroke)
                return;
            _wet = true;
            _strokeUsesPressure = point.PointerDevice.PointerDeviceType == PointerDeviceType.Pen;
            _strokePenId = _strokeUsesPressure ? ObservePen(point) : null;
            UpdateWritingInput();
            _origin = World(new Point(0, 0));
            _snap = null;
            _snapChecked = false;
            _wetSamples.Clear();
            _motionTime = _tickTime = Stopwatch.GetTimestamp();
            TrackTip(e.CurrentPoint.Position);
            _anchor = _tipScreen;
            _inkTimer.Start();
        };
        presenter.StrokeInput.StrokeContinued += (_, e) =>
        {
            var point = e.CurrentPoint;
            if (_discardNativePenStroke)
                MovePenErase(point, InkLocalToScreen(point.Position));
            else
                TrackTip(point.Position);
        };
        presenter.StrokeInput.StrokeEnded += (_, e) =>
        {
            if (_discardNativePenStroke)
            {
                var point = e.CurrentPoint;
                EndPenErase(point.PointerId, InkLocalToScreen(point.Position));
                return;
            }
            TrackTip(e.CurrentPoint.Position);
            CheckHold();
            _inkTimer.Stop();
        };
        presenter.StrokeInput.StrokeCanceled += (_, e) =>
        {
            EndPenErase(e.CurrentPoint.PointerId);
            _discardNativePenStroke = false;
            _wet = false;
            UpdateWritingInput();
            _inkTimer.Stop();
            _snap = null;
            Refresh();
        };
        _inkTimer.Tick += SmartTick;
    }

    private void TrackTip(Point local)
    {
        var world = new Point(local.X + _origin.X, local.Y + _origin.Y);
        _tipScreen = Screen(world);
        if (_wetSamples.Count == 0 || Distance(world, _wetSamples[^1]) * _zoom > 1)
            _wetSamples.Add(world);
        if (Distance(_anchor, _tipScreen) > 4)
        {
            _anchor = _tipScreen;
            _motionTime = Stopwatch.GetTimestamp();
            _snapChecked = false;
            if (_snap != null)
            {
                _snap = null;
                DrawOverlay();
            }
        }
    }

    private void CheckHold()
    {
        if (_snapChecked || Stopwatch.GetElapsedTime(_motionTime).TotalSeconds < .45)
            return;
        _snapChecked = true;
        _snap = ShapeSnap.Fit(_wetSamples);
        DrawOverlay();
    }

    private void SmartTick(object? sender, object e)
    {
        if (!_wet)
            return;
        CheckHold();
        double dt = Math.Min(.05, Stopwatch.GetElapsedTime(_tickTime).TotalSeconds);
        _tickTime = Stopwatch.GetTimestamp();
        if (!_auto || _snap != null)
            return;
        static double Speed(double pos, double extent) =>
            300 * Math.Clamp((pos - (extent - 52)) / 52, 0, 1);
        double dx = Speed(_tipScreen.X, _field.ActualWidth) * dt,
            dy = Speed(_tipScreen.Y, _field.ActualHeight) * dt;
        if (dx + dy < .01)
            return;
        _x -= dx;
        _y -= dy;
        Refresh();
    }

    private InkStroke ToWorld(InkStroke source)
    {
        int sensitivity = _strokeUsesPressure && !source.DrawingAttributes.IgnorePressure
            ? PressureForPen(_strokePenId) : InkStrokeProfile.NeutralPressure;
        if (_snap is { Length: > 1 } shape)
        {
            var builder = new InkStrokeBuilder();
            builder.SetDefaultDrawingAttributes(source.DrawingAttributes);
            float pressure = source.GetInkPoints().Average(p => InkStrokeProfile.AdjustPressure(p.Pressure, sensitivity));
            return builder.CreateStrokeFromInkPoints(
                shape.Select(p => new InkPoint(p, pressure)).ToArray(),
                Matrix3x2.Identity
            );
        }
        var stroke = InkStrokeProfile.Apply(source, _penSettings.Smoothing, sensitivity);
        stroke.PointTransform *= Matrix3x2.CreateTranslation((float)_origin.X, (float)_origin.Y);
        return stroke;
    }

    private void StopSmartInput()
    {
        _inkTimer.Stop();
        _inkTimer.Tick -= SmartTick;
    }

    private void BeginSelection(PointerRoutedEventArgs e, Point p)
    {
        _selectionPointer = e.Pointer.PointerId;
        _gestureStart = World(p);
        _delta = default;
        _dragSelection = _selected.Count > 0 && Bounds().Contains(_gestureStart);
        if (!_dragSelection)
        {
            ClearSelection();
            _lasso.Add(_gestureStart);
        }
        _field.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private Rect Bounds()
    {
        var b = _selected.Select(s => s.Envelope).Aggregate((a, c) => a.Extend(c));
        return new(b.MinX, b.MinY, b.MaxX - b.MinX, b.MaxY - b.MinY);
    }

    private void MoveSelection(Point screen)
    {
        var p = World(screen);
        if (_dragSelection)
        {
            _delta = new(p.X - _gestureStart.X, p.Y - _gestureStart.Y);
            if (_snapTemplates)
            {
                if (Distance(p, _gestureStart) * _zoom < 3)
                    _delta = default;
                else
                {
                    var bounds = Bounds();
                    var snapped = InkTemplate.Snap(new Point(bounds.X + _delta.X, bounds.Y + _delta.Y),
                        InkTemplate.GridStep(_zoom));
                    _delta = new Point(snapped.X - bounds.X, snapped.Y - bounds.Y);
                }
            }
        }
        else if (_lasso.Count == 0 || Distance(p, _lasso[^1]) * _zoom > 2)
            _lasso.Add(p);
        DrawOverlay();
    }

    private void EndSelection()
    {
        if (_dragSelection && Math.Abs(_delta.X) + Math.Abs(_delta.Y) > .01)
        {
            var ids = _selected.Select(s => s.Order).ToHashSet();
            _document.Replace(_selected, s =>
            {
                s.PointTransform *= Matrix3x2.CreateTranslation((float)_delta.X, (float)_delta.Y);
                return s;
            });
            _selected.Clear();
            _selected.AddRange(_document.All.Where(i => ids.Contains(i.Order)));
        }
        else if (!_dragSelection && _lasso.Count >= 3)
        {
            _selected.AddRange(SelectWithLoop(_lasso));
        }
        _selectionPointer = null;
        _delta = default;
        _dragSelection = false;
        _lasso.Clear();
        ShowActions();
        Refresh();
    }

    private Item[] SelectWithLoop(IReadOnlyList<Point> path)
    {
        var container = new InkStrokeContainer();
        var probes = _document.Query(GestureBounds(path))
            .Select(item => (Item: item, Stroke: item.Value.Clone())).ToArray();
        container.AddStrokes(probes.Select(probe => probe.Stroke));
        container.SelectWithPolyLine(path);
        return probes.Where(probe => probe.Stroke.Selected).Select(probe => probe.Item).ToArray();
    }

    private void EditSelection(Color? color)
    {
        if (!CanEdit || _selected.Count == 0)
            return;
        _document.Replace(
            _selected,
            color is { } c
                ? s =>
                {
                    var a = s.DrawingAttributes;
                    a.Color = c;
                    s.DrawingAttributes = a;
                    return s;
                }
                : null
        );
        ClearSelection();
        Refresh();
    }

    private void ShowActions()
    {
        if (_actions != null)
            View.Children.Remove(_actions);
        _actions = null;
        if (_selected.Count == 0)
            return;
        var row = Row();
        foreach (var c in Palette)
        {
            var b = Button("Đổi màu " + c.ToString(), null, () => EditSelection(c));
            b.Content = "●";
            b.Foreground = Brush(c);
            row.Children.Add(b);
        }
        row.Children.Add(Button("Xóa nhóm", "\uE74D", () => EditSelection(null)));
        var recognize = Button("Nhận dạng chữ viết tay", "\uE8D2", () => { });
        recognize.Click += (_, _) => ShowMenu(recognize,
            [("Nhận dạng tiếng Việt", () => RecognizeSelection(HandwritingLanguage.Vietnamese)),
             ("Recognize English", () => RecognizeSelection(HandwritingLanguage.English))]);
        row.Children.Add(recognize);
        _actions = Dock(row, HorizontalAlignment.Left, VerticalAlignment.Bottom,
            new Thickness(12, 0, 12, InPdf ? 58 : 12));
        View.Children.Add(_actions);
    }

    private void ClearSelection()
    {
        ClearSearchHighlight();
        _selected.Clear();
        _lasso.Clear();
        _selectionOverlay.Children.Clear();
        if (_actions != null)
            View.Children.Remove(_actions);
        _actions = null;
    }

    private void DrawOverlay()
    {
        _selectionOverlay.Children.Clear();
        if (_selected.Count > 0)
        {
            var b = Bounds();
            var pos = Screen(new(b.X + _delta.X, b.Y + _delta.Y));
            var box = new Rectangle
            {
                Width = b.Width * _zoom + 4,
                Height = b.Height * _zoom + 4,
                Stroke = Brush(Accent),
                StrokeThickness = 1,
            };
            Canvas.SetLeft(box, pos.X - 2);
            Canvas.SetTop(box, pos.Y - 2);
            _selectionOverlay.Children.Add(box);
        }
        IEnumerable<Point>? path = _snap ?? (_lasso.Count > 0 ? _lasso.ToArray() : null);
        if (path == null)
            return;
        var line = new Polyline { Stroke = Brush(Accent), StrokeThickness = 2 };
        foreach (var p in path)
            line.Points.Add(Screen(p));
        _selectionOverlay.Children.Add(line);
    }
}
