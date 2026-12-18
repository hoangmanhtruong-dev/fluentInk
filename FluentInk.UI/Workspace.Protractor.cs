using System.Numerics;
using FluentInk.Core;
using FluentInk.InkEngine;
using FluentInk.UI.Services;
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
    private const float ProtractorMargin = 20;
    private const float ProtractorMinRadius = 60;
    private const float ProtractorMaxRadius = 280;
    private const float ProtractorRimTolerance = 14;
    private readonly Canvas _protractorLayer = new();
    private readonly Canvas _protractorSurface = new() { Background = Brush(Colors.Transparent) };
    private readonly List<InkPoint> _protractorInkPoints = [];
    private Button? _protractorButton;
    private TextBlock? _protractorAngleText;
    private Polyline? _protractorPreview;
    private InkDrawingAttributes? _protractorAttributes;
    private uint? _protractorInkPointer, _protractorDragPointer;
    private Guid? _protractorPenId;
    private Point _protractorDragLast;
    private bool _protractorEnabled, _protractorPositioned, _protractorResizing;
    private double _protractorLastAngle, _protractorSwept;
    private ProtractorGuide _protractor;
    private bool ProtractorIsActive => _protractorInkPointer != null || _protractorDragPointer != null;

    private void InitializeProtractor()
    {
        _protractorLayer.Visibility = Visibility.Collapsed;
        _protractorLayer.Children.Add(_protractorSurface);
        _field.Children.Add(_protractorLayer);
        _protractorSurface.PointerPressed += ProtractorPressed;
        _protractorSurface.PointerMoved += ProtractorMoved;
        _protractorSurface.PointerReleased += ProtractorReleased;
        _protractorSurface.PointerCanceled += ProtractorCaptureLost;
        _protractorSurface.PointerCaptureLost += ProtractorCaptureLost;
        _protractorSurface.PointerWheelChanged += ProtractorWheel;
    }

    private void ToggleProtractor()
    {
        if (!CanEdit)
            return;
        if (!_protractorEnabled && !RequirePremium(Loc.T("Tool.Protractor")))
            return;
        _protractorEnabled = !_protractorEnabled;
        RefreshRightSidebarVisuals();
        if (_protractorEnabled && !_pens.ContainsKey(_tool))
            Select(Tool.Pen);
        UpdateProtractor();
    }

    private void UpdateProtractor()
    {
        bool show = _protractorEnabled && !Presenting;
        _protractorLayer.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show)
            return;
        _protractorSurface.IsHitTestVisible = _pens.ContainsKey(_tool);
        var viewport = new Rect(0, 0, _field.ActualWidth, _field.ActualHeight);
        if (CurrentPageSize.HasValue)
            viewport.Intersect(_pageClip.Rect);
        if (viewport.Width <= 0 || viewport.Height <= 0)
            return;

        if (!_protractorPositioned)
        {
            float defaultRadius = (float)Math.Clamp(Math.Min(viewport.Width, viewport.Height) * .24, 90, 150);
            _protractor = new ProtractorGuide(
                new Vector2((float)(viewport.X + viewport.Width / 2), (float)(viewport.Y + viewport.Height / 2)),
                defaultRadius
            );
            _protractorPositioned = true;
        }
        if (!ProtractorIsActive)
        {
            _protractor = _protractor with
            {
                Center = new Vector2(
                    (float)Math.Clamp(_protractor.Center.X, viewport.Left, viewport.Right),
                    (float)Math.Clamp(_protractor.Center.Y, viewport.Top, viewport.Bottom)
                ),
            };
        }
        double side = 2 * (_protractor.Radius + ProtractorMargin);
        if (Math.Abs(_protractorSurface.Width - side) > .5)
            BuildProtractorFace(_protractor.Radius);
        Canvas.SetLeft(_protractorSurface, _protractor.Center.X - _protractor.Radius - ProtractorMargin);
        Canvas.SetTop(_protractorSurface, _protractor.Center.Y - _protractor.Radius - ProtractorMargin);
    }

    private void BuildProtractorFace(float r)
    {
        double side = 2 * (r + ProtractorMargin);
        double c = r + ProtractorMargin;
        _protractorSurface.Width = side;
        _protractorSurface.Height = side;
        _protractorSurface.Children.Clear();

        var accent = Brush(RulerAccent);
        var ring = new Ellipse
        {
            Width = 2 * r,
            Height = 2 * r,
            Fill = Brush(Color.FromArgb(48, 216, 239, 233)),
            Stroke = accent,
            StrokeThickness = 1.5,
            IsHitTestVisible = false,
        };
        Canvas.SetLeft(ring, ProtractorMargin);
        Canvas.SetTop(ring, ProtractorMargin);
        _protractorSurface.Children.Add(ring);

        var inner = new Ellipse
        {
            Width = 2 * r - 28,
            Height = 2 * r - 28,
            Stroke = Brush(Color.FromArgb(120, RulerAccent.R, RulerAccent.G, RulerAccent.B)),
            StrokeThickness = 1,
            IsHitTestVisible = false,
        };
        Canvas.SetLeft(inner, ProtractorMargin + 14);
        Canvas.SetTop(inner, ProtractorMargin + 14);
        _protractorSurface.Children.Add(inner);

        for (int deg = 0; deg < 360; deg += 5)
        {
            double rad = deg * Math.PI / 180;
            double len = deg % 30 == 0 ? 11 : (deg % 15 == 0 ? 7 : 4);
            double cos = Math.Cos(rad), sin = Math.Sin(rad);
            _protractorSurface.Children.Add(new Line
            {
                X1 = c + (r - len) * cos,
                Y1 = c + (r - len) * sin,
                X2 = c + r * cos,
                Y2 = c + r * sin,
                Stroke = accent,
                StrokeThickness = deg % 30 == 0 ? 1.4 : 0.8,
                IsHitTestVisible = false,
            });
        }

        _protractorSurface.Children.Add(new Line
        {
            X1 = c - 10, Y1 = c, X2 = c + 10, Y2 = c,
            Stroke = accent, StrokeThickness = 1, IsHitTestVisible = false,
        });
        _protractorSurface.Children.Add(new Line
        {
            X1 = c, Y1 = c - 10, X2 = c, Y2 = c + 10,
            Stroke = accent, StrokeThickness = 1, IsHitTestVisible = false,
        });

        var knob = new Ellipse
        {
            Width = 14,
            Height = 14,
            Fill = accent,
            Stroke = Brush(Colors.White),
            StrokeThickness = 1.5,
            IsHitTestVisible = false,
        };
        Canvas.SetLeft(knob, c + r - 7);
        Canvas.SetTop(knob, c - 7);
        _protractorSurface.Children.Add(knob);

        _protractorAngleText = new TextBlock
        {
            Text = $"{Math.Round(r)} px",
            FontSize = 11,
            FontWeight = Windows.UI.Text.FontWeights.SemiBold,
            Foreground = accent,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        var badge = new Border
        {
            Width = 54,
            Height = 22,
            CornerRadius = new CornerRadius(11),
            Background = Brush(Color.FromArgb(235, 248, 252, 250)),
            BorderBrush = accent,
            BorderThickness = new Thickness(1),
            IsHitTestVisible = false,
            Child = _protractorAngleText,
        };
        Canvas.SetLeft(badge, c - 27);
        Canvas.SetTop(badge, c - 28);
        _protractorSurface.Children.Add(badge);
    }

    private void ProtractorPressed(object sender, PointerRoutedEventArgs e)
    {
        e.Handled = true;
        if (_busy || _wet || _eraser != null || _selectionPointer != null || _navigation.Count != 0
            || _inkPanPointer != null || ProtractorIsActive || RulerIsActive)
            return;
        var point = e.GetCurrentPoint(_field);
        if (WantsPenErase(point) || point.Properties.IsMiddleButtonPressed)
            return;
        var pos = Vector(point.Position);
        var knobCenter = _protractor.Center + new Vector2(_protractor.Radius, 0);
        bool onResizeKnob = Vector2.Distance(pos, knobCenter) <= 14;
        bool touch = e.Pointer.PointerDeviceType == PointerDeviceType.Touch;

        if (!_protractorSurface.CapturePointer(e.Pointer))
            return;

        if (!touch && !point.Properties.IsRightButtonPressed && !onResizeKnob && _protractor.IsNearRim(pos, ProtractorRimTolerance))
        {
            _protractorInkPointer = e.Pointer.PointerId;
            _protractorPenId = ObservePen(point);
            BeginProtractorStroke(pos);
            AddProtractorSample(point);
            return;
        }
        _protractorDragPointer = e.Pointer.PointerId;
        _protractorResizing = onResizeKnob || point.Properties.IsRightButtonPressed;
        _protractorDragLast = point.Position;
    }

    private void ProtractorMoved(object sender, PointerRoutedEventArgs e)
    {
        e.Handled = true;
        uint id = e.Pointer.PointerId;
        if (_protractorInkPointer == id)
        {
            var points = e.GetIntermediatePoints(_field);
            for (int i = points.Count - 1; i >= 0; --i)
                AddProtractorSample(points[i]);
            return;
        }
        if (_protractorDragPointer != id)
            return;
        var current = e.GetCurrentPoint(_field).Position;
        if (_protractorResizing)
        {
            float nextRadius = Math.Clamp(Vector2.Distance(Vector(current), _protractor.Center), ProtractorMinRadius, ProtractorMaxRadius);
            _protractor = _protractor with { Radius = nextRadius };
            if (_protractorAngleText != null)
                _protractorAngleText.Text = $"{Math.Round(nextRadius)} px";
        }
        else
        {
            var delta = Vector(current) - Vector(_protractorDragLast);
            _protractor = _protractor with { Center = _protractor.Center + delta };
        }
        _protractorDragLast = current;
        UpdateProtractor();
    }

    private void ProtractorWheel(object sender, PointerRoutedEventArgs e)
    {
        e.Handled = true;
        if (!CanEdit)
            return;
        var delta = e.GetCurrentPoint(_field).Properties.MouseWheelDelta;
        float nextRadius = Math.Clamp(_protractor.Radius + (float)(delta / 120.0 * 8), ProtractorMinRadius, ProtractorMaxRadius);
        _protractor = _protractor with { Radius = nextRadius };
        UpdateProtractor();
        if (_protractorAngleText != null)
            _protractorAngleText.Text = $"{Math.Round(nextRadius)} px";
    }

    private void ProtractorReleased(object sender, PointerRoutedEventArgs e)
    {
        e.Handled = true;
        uint id = e.Pointer.PointerId;
        if (_protractorInkPointer == id)
        {
            AddProtractorSample(e.GetCurrentPoint(_field));
            _protractorInkPointer = null;
            FinishProtractorStroke(commit: true);
        }
        else if (_protractorDragPointer == id)
        {
            _protractorDragPointer = null;
            _protractorResizing = false;
        }
        _protractorSurface.ReleasePointerCapture(e.Pointer);
        UpdateProtractor();
    }

    private void ProtractorCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        e.Handled = true;
        uint id = e.Pointer.PointerId;
        if (_protractorInkPointer == id)
        {
            _protractorInkPointer = null;
            FinishProtractorStroke(commit: false);
        }
        if (_protractorDragPointer == id)
        {
            _protractorDragPointer = null;
            _protractorResizing = false;
        }
        UpdateProtractor();
    }

    private void BeginProtractorStroke(Vector2 startPos)
    {
        _protractorLastAngle = _protractor.AngleOf(startPos);
        _protractorSwept = 0;
        _protractorAttributes = _ink.InkPresenter.CopyDefaultDrawingAttributes();
        _protractorAttributes.FitToCurve = false;
        var color = _protractorAttributes.Color;
        if (_protractorAttributes.DrawAsHighlighter)
            color.A = 145;
        _protractorPreview = new Polyline
        {
            Stroke = Brush(color),
            StrokeThickness = Math.Max(1, _protractorAttributes.Size.Height * _zoom),
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            IsHitTestVisible = false,
        };
        _protractorLayer.Children.Insert(0, _protractorPreview);
    }

    private void AddProtractorSample(PointerPoint point)
    {
        if (_protractorAttributes == null || _protractorPreview == null)
            return;
        bool isPen = point.PointerDevice.PointerDeviceType == PointerDeviceType.Pen;
        float pressure = isPen ? point.Properties.Pressure : .5f;
        if (isPen && _protractorAttributes is { IgnorePressure: false })
            pressure = InkStrokeProfile.AdjustPressure(pressure, PressureForPen(_protractorPenId));

        var pos = Vector(point.Position);
        double curAngle = _protractor.AngleOf(pos);
        double step = Math.IEEERemainder(curAngle - _protractorLastAngle, Math.Tau);
        _protractorSwept += step;
        _protractorLastAngle = curAngle;
        if (_protractorAngleText != null)
            _protractorAngleText.Text = $"{Math.Abs(Math.Round(_protractorSwept * 180 / Math.PI)):0}°";

        var snappedScreen = Position(_protractor.SnapToRim(pos));
        var world = World(snappedScreen);
        if (_protractorInkPoints.Count == 0 || Distance(_protractorInkPoints[^1].Position, world) * _zoom >= .35)
        {
            _protractorInkPoints.Add(new InkPoint(world, pressure, point.Properties.XTilt, point.Properties.YTilt, point.Timestamp));
            _protractorPreview.Points.Add(snappedScreen);
        }
    }

    private void FinishProtractorStroke(bool commit)
    {
        if (_protractorPreview != null)
            _protractorLayer.Children.Remove(_protractorPreview);
        _protractorPreview = null;
        if (commit && _protractorAttributes != null && _protractorInkPoints.Count > 0)
        {
            var builder = new InkStrokeBuilder();
            builder.SetDefaultDrawingAttributes(_protractorAttributes);
            _document.Add([builder.CreateStrokeFromInkPoints(_protractorInkPoints, Matrix3x2.Identity)]);
        }
        _protractorInkPoints.Clear();
        _protractorAttributes = null;
        if (_protractorAngleText != null)
            _protractorAngleText.Text = $"{Math.Round(_protractor.Radius)} px";
        Refresh();
    }

    private bool FromProtractor(PointerRoutedEventArgs e)
    {
        if (!_protractorEnabled)
            return false;
        for (
            var source = e.OriginalSource as DependencyObject;
            source != null && source != _field;
            source = VisualTreeHelper.GetParent(source)
        )
            if (source == _protractorSurface)
                return true;
        return false;
    }
}
