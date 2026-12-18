using System.Numerics;
using FluentInk.Core;
using FluentInk.InkEngine;
using Windows.Devices.Input;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.Input;
using Windows.UI.Input.Inking;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Shapes;

namespace FluentInk.UI;

internal sealed partial class Workspace
{
    private const float RulerHalfWidth = 19;
    private const double RulerInputHeight = 64;
    private const float EdgeTolerance = 10;
    private readonly Canvas _rulerLayer = new();
    private readonly Canvas _rulerSurface = new() { Background = Brush(Colors.Transparent) };
    private readonly RotateTransform _rulerRotation = new();
    private readonly Dictionary<uint, Point> _rulerContacts = [];
    private readonly List<InkPoint> _rulerInkPoints = [];
    private Button? _rulerButton;
    private Border? _rulerAngleBadge;
    private TextBlock? _rulerAngleText;
    private RotateTransform? _rulerBadgeInverse;
    private Line? _rulerPreview;
    private InkDrawingAttributes? _rulerAttributes;
    private uint? _rulerInkPointer;
    private Guid? _rulerPenId;
    private bool _rulerEnabled,
        _rulerPositioned,
        _rotateRuler;
    private int _rulerEdge;
    private RulerGuide _ruler;
    private bool RulerIsActive => _rulerInkPointer != null || _rulerContacts.Count != 0;
    private static readonly Color RulerAccent = Color.FromArgb(255, 23, 92, 86);

    private void InitializeRuler()
    {
        _rulerLayer.Visibility = Visibility.Collapsed;
        _rulerSurface.Height = RulerInputHeight;
        _rulerSurface.RenderTransform = _rulerRotation;
        _rulerLayer.Children.Add(_rulerSurface);
        _field.Children.Add(_rulerLayer);
        _rulerSurface.PointerPressed += RulerPressed;
        _rulerSurface.PointerMoved += RulerMoved;
        _rulerSurface.PointerReleased += RulerReleased;
        _rulerSurface.PointerCanceled += RulerCaptureLost;
        _rulerSurface.PointerCaptureLost += RulerCaptureLost;
        _rulerSurface.PointerWheelChanged += RulerWheel;
    }

    private void ToggleRuler()
    {
        if (!CanEdit)
            return;
        _rulerEnabled = !_rulerEnabled;
        RefreshRightSidebarVisuals();
        if (_rulerEnabled && !_pens.ContainsKey(_tool))
            Select(Tool.Pen);
        UpdateRuler();
    }

    private void UpdateRuler()
    {
        bool show = _rulerEnabled && !Presenting;
        _rulerLayer.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show)
            return;
        _rulerSurface.IsHitTestVisible = _pens.ContainsKey(_tool);
        var viewport = new Rect(0, 0, _field.ActualWidth, _field.ActualHeight);
        if (CurrentPageSize.HasValue)
            viewport.Intersect(_pageClip.Rect);
        if (viewport.Width <= 0 || viewport.Height <= 0)
            return;

        float width = (float)Math.Clamp(viewport.Width - 24, 100, 420);
        if (!_rulerPositioned)
        {
            _ruler = new RulerGuide(
                new Vector2(
                    (float)(viewport.X + viewport.Width / 2),
                    (float)(viewport.Y + viewport.Height / 2)
                ),
                0,
                width / 2,
                RulerHalfWidth
            );
            _rulerPositioned = true;
        }
        if (!RulerIsActive)
        {
            _ruler = _ruler with
            {
                Center = new Vector2(
                    (float)Math.Clamp(_ruler.Center.X, viewport.Left, viewport.Right),
                    (float)Math.Clamp(_ruler.Center.Y, viewport.Top, viewport.Bottom)
                ),
                HalfLength = width / 2,
            };
        }
        double currentWidth = 2 * _ruler.HalfLength;
        if (_rulerSurface.Width != currentWidth)
            BuildRulerFace(currentWidth);
        Canvas.SetLeft(_rulerSurface, _ruler.Center.X - _ruler.HalfLength);
        Canvas.SetTop(_rulerSurface, _ruler.Center.Y - RulerInputHeight / 2);
        _rulerRotation.CenterX = _ruler.HalfLength;
        _rulerRotation.CenterY = RulerInputHeight / 2;
        double angleDeg = _ruler.Angle * 180 / Math.PI;
        _rulerRotation.Angle = angleDeg;
        if (_rulerAngleBadge != null && _rulerAngleText != null && _rulerBadgeInverse != null)
        {
            double displayDeg = Math.Abs(Math.Round(Math.IEEERemainder(angleDeg, 180)));
            _rulerAngleText.Text = $"{displayDeg:0}°";
            _rulerBadgeInverse.Angle = -angleDeg;
            Canvas.SetLeft(_rulerAngleBadge, _ruler.HalfLength - 22);
            Canvas.SetTop(_rulerAngleBadge, RulerInputHeight / 2 - 11);
        }
    }

    private void BuildRulerFace(double width)
    {
        double top = RulerInputHeight / 2 - RulerHalfWidth;
        _rulerSurface.Width = width;
        _rulerSurface.Children.Clear();
        var outline = new Border
        {
            Width = width,
            Height = 2 * RulerHalfWidth,
            CornerRadius = new CornerRadius(5),
            Background = Brush(Color.FromArgb(198, 216, 239, 233)),
            BorderBrush = Brush(RulerAccent),
            BorderThickness = new Thickness(1),
            IsHitTestVisible = false,
        };
        Canvas.SetTop(outline, top);
        _rulerSurface.Children.Add(outline);
        var ticks = Brush(RulerAccent);
        for (int x = 10; x < width - 8; x += 10)
        {
            double height = x % 50 == 0 ? 8 : 4;
            _rulerSurface.Children.Add(
                new Line
                {
                    X1 = x,
                    X2 = x,
                    Y1 = top,
                    Y2 = top + height,
                    Stroke = ticks,
                    StrokeThickness = 1,
                    IsHitTestVisible = false,
                }
            );
            _rulerSurface.Children.Add(
                new Line
                {
                    X1 = x,
                    X2 = x,
                    Y1 = top + 2 * RulerHalfWidth,
                    Y2 = top + 2 * RulerHalfWidth - height,
                    Stroke = ticks,
                    StrokeThickness = 1,
                    IsHitTestVisible = false,
                }
            );
        }
        foreach (double x in new[] { 14, width - 14 })
        {
            var handle = new Ellipse
            {
                Width = 10,
                Height = 10,
                Fill = ticks,
                IsHitTestVisible = false,
            };
            Canvas.SetLeft(handle, x - 5);
            Canvas.SetTop(handle, RulerInputHeight / 2 - 5);
            _rulerSurface.Children.Add(handle);
        }
        _rulerAngleText = new TextBlock
        {
            FontSize = 11,
            FontWeight = Windows.UI.Text.FontWeights.SemiBold,
            Foreground = Brush(RulerAccent),
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        _rulerBadgeInverse = new RotateTransform { CenterX = 22, CenterY = 11 };
        _rulerAngleBadge = new Border
        {
            Width = 44,
            Height = 22,
            CornerRadius = new CornerRadius(11),
            Background = Brush(Color.FromArgb(235, 248, 252, 250)),
            BorderBrush = Brush(RulerAccent),
            BorderThickness = new Thickness(1),
            IsHitTestVisible = false,
            RenderTransform = _rulerBadgeInverse,
            Child = _rulerAngleText,
        };
        _rulerSurface.Children.Add(_rulerAngleBadge);
    }

    private static Vector2 Vector(Point point) => new((float)point.X, (float)point.Y);

    private static Point Position(Vector2 point) => new(point.X, point.Y);

    private void RulerPressed(object sender, PointerRoutedEventArgs e)
    {
        e.Handled = true;
        if (
            _busy
            || _wet
            || _eraser != null
            || _selectionPointer != null
            || _navigation.Count != 0
            || _inkPanPointer != null
            || _rulerInkPointer != null
            || _rulerContacts.Count >= 2
        )
            return;
        var point = e.GetCurrentPoint(_field);
        if (WantsPenErase(point))
            return;
        bool touch = e.Pointer.PointerDeviceType == PointerDeviceType.Touch;
        if (point.Properties.IsMiddleButtonPressed)
            return;
        int edge = _ruler.FindEdge(Vector(point.Position), EdgeTolerance);
        if (!_rulerSurface.CapturePointer(e.Pointer))
            return;

        if (
            _rulerContacts.Count == 0
            && !touch
            && !point.Properties.IsRightButtonPressed
            && edge != 0
        )
        {
            _rulerInkPointer = e.Pointer.PointerId;
            _rulerPenId = ObservePen(point);
            BeginRulerStroke(edge);
            AddRulerSample(point);
            return;
        }
        if (_rulerContacts.Count == 0)
            _rotateRuler =
                point.Properties.IsRightButtonPressed
                || Math.Abs(_ruler.ToLocal(Vector(point.Position)).X) > _ruler.HalfLength - 30;
        _rulerContacts[e.Pointer.PointerId] = point.Position;
    }

    private void RulerMoved(object sender, PointerRoutedEventArgs e)
    {
        e.Handled = true;
        uint id = e.Pointer.PointerId;
        if (_rulerInkPointer == id)
        {
            var points = e.GetIntermediatePoints(_field);
            for (int i = points.Count - 1; i >= 0; --i)
                AddRulerSample(points[i]);
            return;
        }
        MoveRulerContact(id, e.GetCurrentPoint(_field).Position);
    }

    private void MoveRulerContact(uint id, Point point)
    {
        if (!_rulerContacts.TryGetValue(id, out var old))
            return;
        _rulerContacts[id] = point;
        var delta = Vector(point) - Vector(old);
        if (_rulerContacts.Count == 2)
        {
            var anchor = Vector(_rulerContacts.First(entry => entry.Key != id).Value);
            RotateBetween(Vector(old) - anchor, Vector(point) - anchor);
            _ruler = _ruler with { Center = _ruler.Center + delta / 2 };
        }
        else if (_rotateRuler)
            RotateBetween(Vector(old) - _ruler.Center, Vector(point) - _ruler.Center);
        else
            _ruler = _ruler with { Center = _ruler.Center + delta };
        UpdateRuler();
    }

    private void RotateBetween(Vector2 from, Vector2 to)
    {
        if (from.LengthSquared() < 9 || to.LengthSquared() < 9)
            return;
        double turn = Math.Atan2(from.X * to.Y - from.Y * to.X, Vector2.Dot(from, to));
        double next = Math.IEEERemainder(_ruler.Angle + turn, Math.Tau);
        if (GetKeyState(0x10) >= 0)
            next = ProtractorGuide.SnapStandardAngle(next, 2.2);
        _ruler = _ruler with { Angle = next };
    }

    private void RulerWheel(object sender, PointerRoutedEventArgs e)
    {
        e.Handled = true;
        if (!CanEdit)
            return;
        var point = e.GetCurrentPoint(_field);
        double step = (e.KeyModifiers & Windows.System.VirtualKeyModifiers.Shift) != 0 ? 1 : 5;
        _ruler = _ruler with
        {
            Angle = Math.IEEERemainder(
                _ruler.Angle + point.Properties.MouseWheelDelta / 120.0 * step * Math.PI / 180,
                Math.Tau
            ),
        };
        UpdateRuler();
    }

    private void RulerReleased(object sender, PointerRoutedEventArgs e)
    {
        e.Handled = true;
        if (_rulerInkPointer == e.Pointer.PointerId)
        {
            AddRulerSample(e.GetCurrentPoint(_field));
            _rulerInkPointer = null;
            FinishRulerStroke(commit: true);
        }
        _rulerContacts.Remove(e.Pointer.PointerId);
        if (_rulerContacts.Count == 1)
            _rotateRuler = false;
        _rulerSurface.ReleasePointerCapture(e.Pointer);
        UpdateRuler();
    }

    private void RulerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        e.Handled = true;
        if (_rulerInkPointer == e.Pointer.PointerId)
        {
            _rulerInkPointer = null;
            FinishRulerStroke(commit: false);
        }
        _rulerContacts.Remove(e.Pointer.PointerId);
        if (_rulerContacts.Count == 1)
            _rotateRuler = false;
        UpdateRuler();
    }

    private void BeginRulerStroke(int edge)
    {
        _rulerEdge = edge;
        _rulerAttributes = _ink.InkPresenter.CopyDefaultDrawingAttributes();
        _rulerAttributes.FitToCurve = false;
        var color = _rulerAttributes.Color;
        if (_rulerAttributes.DrawAsHighlighter)
            color.A = 145;
        _rulerPreview = new Line
        {
            Stroke = Brush(color),
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            IsHitTestVisible = false,
        };
        _rulerLayer.Children.Insert(0, _rulerPreview);
    }

    private void AddRulerSample(PointerPoint point)
    {
        bool isPen = point.PointerDevice.PointerDeviceType == PointerDeviceType.Pen;
        float pressure = isPen ? point.Properties.Pressure : .5f;
        if (isPen && _rulerAttributes is { IgnorePressure: false })
            pressure = InkStrokeProfile.AdjustPressure(pressure, PressureForPen(_rulerPenId));
        AddRulerInkPoint(
            point.Position,
            pressure,
            point.Properties.XTilt,
            point.Properties.YTilt,
            point.Timestamp
        );
    }

    private void AddRulerInkPoint(
        Point position,
        float pressure,
        float tiltX,
        float tiltY,
        ulong timestamp
    )
    {
        if (_rulerAttributes == null || _rulerPreview == null)
            return;
        var screen = Position(_ruler.Snap(Vector(position), _rulerEdge));
        var world = World(screen);
        if (
            _rulerInkPoints.Count == 0
            || Distance(_rulerInkPoints[^1].Position, world) * _zoom >= .35
        )
        {
            _rulerInkPoints.Add(new InkPoint(world, pressure, tiltX, tiltY, timestamp));
        }
        var start = Screen(_rulerInkPoints[0].Position);
        _rulerPreview.X1 = start.X;
        _rulerPreview.Y1 = start.Y;
        _rulerPreview.X2 = screen.X;
        _rulerPreview.Y2 = screen.Y;
        _rulerPreview.StrokeThickness = Math.Max(
            1,
            _rulerAttributes.Size.Height
                * _zoom
                * (_rulerAttributes.IgnorePressure ? 1 : Math.Max(.1, 2 * pressure))
        );
    }

    private void FinishRulerStroke(bool commit)
    {
        if (_rulerPreview != null)
            _rulerLayer.Children.Remove(_rulerPreview);
        _rulerPreview = null;
        if (commit && _rulerAttributes != null && _rulerInkPoints.Count > 0)
        {
            var builder = new InkStrokeBuilder();
            builder.SetDefaultDrawingAttributes(_rulerAttributes);
            _document.Add([builder.CreateStrokeFromInkPoints(_rulerInkPoints, Matrix3x2.Identity)]);
        }
        _rulerInkPoints.Clear();
        _rulerAttributes = null;
        Refresh();
    }

    private bool FromRuler(PointerRoutedEventArgs e)
    {
        if (!_rulerEnabled)
            return false;
        for (
            var source = e.OriginalSource as DependencyObject;
            source != null && source != _field;
            source = VisualTreeHelper.GetParent(source)
        )
            if (source == _rulerSurface)
                return true;
        return false;
    }
}
