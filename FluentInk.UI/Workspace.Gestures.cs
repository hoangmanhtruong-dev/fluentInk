using System.Diagnostics;
using System.Numerics;
using FluentInk.Core;
using FluentInk.InkEngine;
using FluentInk.UI.Services;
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
    private enum SelectionDragMode
    {
        None,
        Lasso,
        Move,
        ResizeTopLeft,
        ResizeTopRight,
        ResizeBottomRight,
        ResizeBottomLeft,
        Rotate,
    }

    private readonly Canvas _selectionOverlay = new() { IsHitTestVisible = false };
    private readonly Canvas _wetPreviewLayer = new() { IsHitTestVisible = false };
    private readonly TranslateTransform _wetPreviewTransform = new();
    private readonly Polyline _wetPreviewLine = new()
    {
        Visibility = Visibility.Collapsed,
        StrokeStartLineCap = PenLineCap.Round,
        StrokeEndLineCap = PenLineCap.Round,
        StrokeLineJoin = PenLineJoin.Round,
    };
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
    private SelectionDragMode _selectionMode;
    private Rect _selectionOriginBounds;
    private Matrix3x2 _selectionTransform = Matrix3x2.Identity;
    private double _selectionAngle;
    private uint _lastInternalCopySeq;
    private static readonly Color Accent = Color.FromArgb(255, 0, 121, 112);

    private Point Screen(Point p) => new(p.X * _zoom + _x, p.Y * _zoom + _y);

    private static double Distance(Point a, Point b) =>
        Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));

    private void InitializeSmartInput(InkPresenter presenter)
    {
        _wetPreviewLine.RenderTransform = _wetPreviewTransform;
        if (!_wetPreviewLayer.Children.Contains(_wetPreviewLine))
            _wetPreviewLayer.Children.Add(_wetPreviewLine);
        presenter.StrokeInput.StrokeStarted += (_, e) =>
        {
            CancelIdleHandwritingIndex();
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
            BeginWetPreview(e.CurrentPoint.Position);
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
            ClearWetPreview();
            UpdateWritingInput();
            _inkTimer.Stop();
            _snap = null;
            Refresh();
        };
        _inkTimer.Tick += SmartTick;
    }

    private bool IsInkSurfaceOversized => _ink.Width > 3800 || _ink.Height > 3800;

    private void UpdateWetInkOpacity()
    {
        if (IsInkSurfaceOversized)
            _ink.Opacity = 0.01;
        else
            _ink.Opacity = _tool == Tool.Marker
                ? (IsDarkBoard ? 0.80 : 0.60)
                : _tool == Tool.Pencil ? 0.85 : 1.0;
    }

    private Color ActiveToolDisplayColor()
    {
        if (!_pens.TryGetValue(_tool, out var preset))
            return Colors.Black;
        return ResolveDisplayColor(preset.Color);
    }

    private double WetPreviewThickness(Tool tool, double width, double scale, bool usePressure) =>
        tool switch
        {
            Tool.Marker => Math.Max(2.5, 4.5 * width * scale),
            Tool.Fountain => Math.Max(1.5, 1.35 * width * scale),
            _ => usePressure && !IsInkSurfaceOversized
                ? Math.Max(1.2, 0.75 * width * scale)
                : Math.Max(1.5, width * scale),
        };

    private void BeginWetPreview(Point local)
    {
        if (!IsInkSurfaceOversized || !_pens.TryGetValue(_tool, out var preset))
        {
            _wetPreviewLine.Points.Clear();
            _wetPreviewLine.Visibility = Visibility.Collapsed;
            UpdateWetInkOpacity();
            return;
        }
        _wetPreviewLine.Stroke = Brush(ActiveToolDisplayColor());
        _wetPreviewLine.Opacity = _tool == Tool.Marker ? (IsDarkBoard ? 0.80 : 0.60) : 1.0;
        _wetPreviewLine.StrokeThickness = WetPreviewThickness(_tool, preset.Width, _zoom, _strokeUsesPressure);
        _wetPreviewTransform.X = 0;
        _wetPreviewTransform.Y = 0;
        _wetPreviewLine.Points.Clear();
        var p0 = new Point(local.X * _zoom, local.Y * _zoom);
        _wetPreviewLine.Points.Add(p0);
        _wetPreviewLine.Points.Add(new Point(p0.X + 0.1, p0.Y));
        _wetPreviewLine.Visibility = Visibility.Visible;
        UpdateWetInkOpacity();
    }

    private void AppendWetPreview(Point local)
    {
        if (!_wet || (_wetPreviewLine.Visibility != Visibility.Visible && _snap == null))
            return;
        var pt = new Point(local.X * _zoom, local.Y * _zoom);
        if (_wetPreviewLine.Points.Count == 0 || Distance(pt, _wetPreviewLine.Points[^1]) > 0.75)
            _wetPreviewLine.Points.Add(pt);
    }

    private void ClearWetPreview()
    {
        _wetPreviewLine.Points.Clear();
        _wetPreviewLine.Visibility = Visibility.Collapsed;
        _wetPreviewTransform.X = 0;
        _wetPreviewTransform.Y = 0;
        UpdateWetInkOpacity();
    }

    private void TrackTip(Point local)
    {
        var world = new Point(local.X + _origin.X, local.Y + _origin.Y);
        _tipScreen = Screen(world);
        if (_wetSamples.Count == 0 || Distance(world, _wetSamples[^1]) * _zoom > 1)
            _wetSamples.Add(world);
        AppendWetPreview(local);
        if (Distance(_anchor, _tipScreen) > 4)
        {
            _anchor = _tipScreen;
            _motionTime = Stopwatch.GetTimestamp();
            _snapChecked = false;
            if (_snap != null)
            {
                _snap = null;
                if (IsInkSurfaceOversized)
                    _wetPreviewLine.Visibility = Visibility.Visible;
                DrawOverlay();
            }
        }
    }

    private void CheckHold()
    {
        if (_snapChecked || Stopwatch.GetElapsedTime(_motionTime).TotalSeconds < .45)
            return;
        _snapChecked = true;
        bool linesOnly = _settings?.Data.SmartShapeLinesOnly == true;
        _snap = ShapeSnap.Fit(_wetSamples, linesOnly);
        if (_snap != null)
            _wetPreviewLine.Visibility = Visibility.Collapsed;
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

    private InkStroke FinalizeDryAttributes(InkStroke stroke)
    {
        if (_tool == Tool.Marker && !stroke.DrawingAttributes.DrawAsHighlighter)
        {
            var attrs = stroke.DrawingAttributes;
            attrs.DrawAsHighlighter = true;
            stroke.DrawingAttributes = attrs;
        }
        return stroke;
    }

    private InkStroke ToWorldRaw(InkStroke source)
    {
        int sensitivity = _strokeUsesPressure && !source.DrawingAttributes.IgnorePressure
            ? PressureForPen(_strokePenId) : InkStrokeProfile.NeutralPressure;
        var stroke = InkStrokeProfile.Apply(source, _penSettings.Smoothing, sensitivity);
        stroke.PointTransform *= Matrix3x2.CreateTranslation((float)_origin.X, (float)_origin.Y);
        return FinalizeDryAttributes(stroke);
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
            return FinalizeDryAttributes(builder.CreateStrokeFromInkPoints(
                shape.Select(p => new InkPoint(p, pressure)).ToArray(),
                Matrix3x2.Identity
            ));
        }
        var stroke = InkStrokeProfile.Apply(source, _penSettings.Smoothing, sensitivity);
        stroke.PointTransform *= Matrix3x2.CreateTranslation((float)_origin.X, (float)_origin.Y);
        return FinalizeDryAttributes(stroke);
    }

    private void StopSmartInput()
    {
        _inkTimer.Stop();
        _inkTimer.Tick -= SmartTick;
    }

    private SelectionDragMode HitSelectionHandle(Point screen)
    {
        if (_selected.Count == 0)
            return SelectionDragMode.Lasso;
        var b = Bounds();
        var tl = Screen(new Point(b.X, b.Y));
        var tr = Screen(new Point(b.X + b.Width, b.Y));
        var br = Screen(new Point(b.X + b.Width, b.Y + b.Height));
        var bl = Screen(new Point(b.X, b.Y + b.Height));
        var rot = new Point((tl.X + tr.X) / 2, tl.Y - 22);

        if (Distance(screen, rot) <= 13)
            return SelectionDragMode.Rotate;
        if (Distance(screen, tl) <= 12)
            return SelectionDragMode.ResizeTopLeft;
        if (Distance(screen, tr) <= 12)
            return SelectionDragMode.ResizeTopRight;
        if (Distance(screen, br) <= 12)
            return SelectionDragMode.ResizeBottomRight;
        if (Distance(screen, bl) <= 12)
            return SelectionDragMode.ResizeBottomLeft;
        if (b.Contains(World(screen)))
            return SelectionDragMode.Move;
        return SelectionDragMode.Lasso;
    }

    private void BeginSelection(PointerRoutedEventArgs e, Point p)
    {
        _selectionPointer = e.Pointer.PointerId;
        _gestureStart = World(p);
        _delta = default;
        _selectionTransform = Matrix3x2.Identity;
        _selectionAngle = 0;
        _selectionMode = HitSelectionHandle(p);
        _dragSelection = _selectionMode != SelectionDragMode.Lasso;
        if (_dragSelection)
        {
            _selectionOriginBounds = Bounds();
        }
        else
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
        if (_selectionMode == SelectionDragMode.Move || (_dragSelection && _selectionMode == SelectionDragMode.None))
        {
            _delta = new(p.X - _gestureStart.X, p.Y - _gestureStart.Y);
            if (_snapTemplates)
            {
                if (Distance(p, _gestureStart) * _zoom < 3)
                    _delta = default;
                else
                {
                    var bounds = _selectionMode == SelectionDragMode.None ? Bounds() : _selectionOriginBounds;
                    var snapped = InkTemplate.Snap(new Point(bounds.X + _delta.X, bounds.Y + _delta.Y),
                        InkTemplate.GridStep(_zoom));
                    _delta = new Point(snapped.X - bounds.X, snapped.Y - bounds.Y);
                }
            }
            _selectionTransform = Matrix3x2.CreateTranslation((float)_delta.X, (float)_delta.Y);
        }
        else if (_selectionMode == SelectionDragMode.Rotate)
        {
            var center = new Point(
                _selectionOriginBounds.X + _selectionOriginBounds.Width / 2,
                _selectionOriginBounds.Y + _selectionOriginBounds.Height / 2
            );
            double a0 = Math.Atan2(_gestureStart.Y - center.Y, _gestureStart.X - center.X);
            double a1 = Math.Atan2(p.Y - center.Y, p.X - center.X);
            _selectionAngle = a1 - a0;
            _selectionTransform = InkClipboard.RotateAround(center, _selectionAngle);
        }
        else if (_selectionMode is SelectionDragMode.ResizeTopLeft or SelectionDragMode.ResizeTopRight
            or SelectionDragMode.ResizeBottomRight or SelectionDragMode.ResizeBottomLeft)
        {
            var b = _selectionOriginBounds;
            var pivot = _selectionMode switch
            {
                SelectionDragMode.ResizeTopLeft => new Point(b.Right, b.Bottom),
                SelectionDragMode.ResizeTopRight => new Point(b.Left, b.Bottom),
                SelectionDragMode.ResizeBottomRight => new Point(b.Left, b.Top),
                _ => new Point(b.Right, b.Top),
            };
            double origDx = _gestureStart.X - pivot.X;
            double origDy = _gestureStart.Y - pivot.Y;
            double curDx = p.X - pivot.X;
            double curDy = p.Y - pivot.Y;
            double sx = Math.Abs(origDx) > 4 ? Math.Clamp(curDx / origDx, 0.15, 8.0) : 1;
            double sy = Math.Abs(origDy) > 4 ? Math.Clamp(curDy / origDy, 0.15, 8.0) : 1;
            double uniform = (sx + sy) / 2;
            _selectionTransform = InkClipboard.ScaleAround(pivot, uniform, uniform);
        }
        else if (_lasso.Count == 0 || Distance(p, _lasso[^1]) * _zoom > 2)
        {
            _lasso.Add(p);
        }
        DrawOverlay();
    }

    private void EndSelection()
    {
        if (_dragSelection && _selectionTransform != Matrix3x2.Identity)
        {
            var matrix = _selectionTransform;
            var ids = _selected.Select(s => s.Order).ToHashSet();
            _document.Replace(_selected, s => InkClipboard.TransformStroke(s, matrix));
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
        _selectionMode = SelectionDragMode.None;
        _selectionTransform = Matrix3x2.Identity;
        _selectionAngle = 0;
        _lasso.Clear();
        ShowActions();
        Refresh();
    }

    private Item[] SelectWithLoop(IReadOnlyList<Point> path)
    {
        var container = new InkStrokeContainer();
        var probes = _document.QueryEditable(GestureBounds(path))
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

    private void ScaleSelectionWidth(double factor)
    {
        if (!CanEdit || _selected.Count == 0)
            return;
        var ids = _selected.Select(s => s.Order).ToHashSet();
        _document.Replace(_selected, s =>
        {
            var a = s.DrawingAttributes;
            a.Size = new Size(
                Math.Clamp(a.Size.Width * factor, 0.5, 48),
                Math.Clamp(a.Size.Height * factor, 0.5, 48)
            );
            s.DrawingAttributes = a;
            return s;
        });
        _selected.Clear();
        _selected.AddRange(_document.All.Where(i => ids.Contains(i.Order)));
        Refresh();
    }

    private void MoveSelectionToLayer(byte targetLayer)
    {
        if (!CanEdit || _selected.Count == 0)
            return;
        _document.MoveToLayer(_selected, targetLayer);
        ClearSelection();
        Refresh();
    }

    private void CopySelection()
    {
        if (_selected.Count > 0)
        {
            _clipboard.Copy(_selected);
            _lastInternalCopySeq = GetClipboardSequenceNumber();
            ShowToast(Loc.T("Toast.Copied"), NoticeTone.Info);
        }
        else if (_selectedObjectId is { } objId)
        {
            var obj = CurrentObjects.FirstOrDefault(o => o.Id == objId);
            if (obj != null)
            {
                _clipboard.Copy([], [obj]);
                _lastInternalCopySeq = GetClipboardSequenceNumber();
                ShowToast(Loc.T("Toast.Copied"), NoticeTone.Info);
            }
        }
    }

    private void CutSelection()
    {
        if (!CanEdit)
            return;
        if (_selected.Count > 0)
        {
            CopySelection();
            EditSelection(null);
        }
        else if (_selectedObjectId is { } objId)
        {
            CopySelection();
            CurrentObjects.RemoveAll(o => o.Id == objId);
            ClearObjectSelection();
            ObjectsChanged();
        }
    }

    private async void PasteClipboard()
    {
        if (!CanEdit)
            return;
        try
        {
            bool externalNewer = GetClipboardSequenceNumber() != _lastInternalCopySeq;
            if ((externalNewer || !_clipboard.HasContent) && System.Windows.Clipboard.ContainsImage())
            {
                await PasteImageFromWindowsClipboard();
                return;
            }
            if (externalNewer && !_clipboard.HasContent && System.Windows.Clipboard.ContainsText())
            {
                PasteTextFromWindowsClipboard();
                return;
            }
            if (!_clipboard.HasContent)
                return;
            if (_document.Layers.Active is not { } layer)
                return;

            var center = ViewportWorldCenter();
            var (strokes, objects) = _clipboard.Paste(center, layer);
            if (strokes.Length > 0)
            {
                var before = _document.All.Select(i => i.Order).ToHashSet();
                _document.Add(strokes);
                ClearSelection();
                Select(Tool.Lasso);
                _selected.AddRange(_document.All.Where(i => !before.Contains(i.Order)));
                ShowActions();
            }
            if (objects.Length > 0)
            {
                CurrentObjects.AddRange(objects);
                Select(Tool.Lasso);
                _selectedObjectId = objects[^1].Id;
                ShowObjectActions(objects[^1]);
                ObjectsChanged();
                return;
            }
            Refresh();
        }
        catch (Exception ex)
        {
            ErrorDiagnostics.WriteCrashLog(ex, "PasteClipboard");
        }
    }

    private void ClearCurrentPage()
    {
        if (!CanEdit)
            return;
        ClearSelection();
        var editable = _document.QueryEditable(
            new RBush.Envelope(double.NegativeInfinity, double.NegativeInfinity, double.PositiveInfinity, double.PositiveInfinity)
        );
        if (editable.Count > 0)
            _document.Replace(editable, null);

        int removedObjs = CurrentObjects.RemoveAll(o => _document.Layers.CanWrite(o.Layer));
        if (removedObjs > 0)
        {
            ClearObjectSelection();
            ObjectsChanged();
            ShowToast(Loc.T("Toast.PageCleared"), NoticeTone.Warning, Loc.T("Toast.UndoAction"), () => History(false), 3600);
            return;
        }
        ShowToast(Loc.T("Toast.PageCleared"), NoticeTone.Warning, Loc.T("Toast.UndoAction"), () => History(false), 3600);
        Refresh();
    }

    private void DuplicateSelection()
    {
        CopySelection();
        PasteClipboard();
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
        var thinner = Button(Loc.T("Lasso.Thinner"), null, () => ScaleSelectionWidth(0.8));
        thinner.Content = "A-";
        var thicker = Button(Loc.T("Lasso.Thicker"), null, () => ScaleSelectionWidth(1.25));
        thicker.Content = "A+";
        row.Children.Add(thinner);
        row.Children.Add(thicker);
        row.Children.Add(Button(Loc.T("Lasso.Copy"), "\uE8C8", CopySelection));
        row.Children.Add(Button(Loc.T("Lasso.Duplicate"), "\uE710", DuplicateSelection));

        if (_document.Layers.Items.Count > 1)
        {
            var moveLayerBtn = Button(Loc.T("Lasso.MoveLayer"), "\uE81E", () => { });
            moveLayerBtn.Click += (_, _) =>
            {
                var options = new List<(string, Action)>();
                for (byte i = 0; i < _document.Layers.Items.Count; i++)
                {
                    byte idx = i;
                    var layer = _document.Layers.Items[i];
                    if (layer.Visible && !layer.Locked)
                        options.Add((layer.Name, () => MoveSelectionToLayer(idx)));
                }
                if (options.Count > 0)
                    ShowMenu(moveLayerBtn, options.ToArray());
            };
            row.Children.Add(moveLayerBtn);
        }

        row.Children.Add(Button(Loc.T("Lasso.Delete"), "\uE74D", () => EditSelection(null)));
        var recognize = Button(Loc.T("Lasso.Recognize"), "\uE8D2", () => { });
        recognize.Click += (_, _) => ShowMenu(recognize,
            [(Loc.T("Lasso.RecognizeVi"), () => RecognizeSelection(HandwritingLanguage.Vietnamese)),
             (Loc.T("Lasso.RecognizeEn"), () => RecognizeSelection(HandwritingLanguage.English))]);
        row.Children.Add(recognize);
        _actions = Dock(row, HorizontalAlignment.Left, VerticalAlignment.Bottom,
            new Thickness(12, 0, 12, InPdf || _pageFormat != PageFormat.Infinite ? 58 : 12));
        _actions.RequestedTheme = _theme.XamlTheme;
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
            Point TransformPoint(double wx, double wy)
            {
                var v = Vector2.Transform(new Vector2((float)wx, (float)wy), _selectionTransform);
                return Screen(new Point(v.X, v.Y));
            }
            var tl = TransformPoint(b.Left, b.Top);
            var tr = TransformPoint(b.Right, b.Top);
            var br = TransformPoint(b.Right, b.Bottom);
            var bl = TransformPoint(b.Left, b.Bottom);

            var outline = new Polyline
            {
                Stroke = Brush(Accent),
                StrokeThickness = 1.5,
            };
            outline.Points.Add(tl);
            outline.Points.Add(tr);
            outline.Points.Add(br);
            outline.Points.Add(bl);
            outline.Points.Add(tl);
            _selectionOverlay.Children.Add(outline);

            void AddHandle(Point screenPt, Color fill)
            {
                var dot = new Ellipse
                {
                    Width = 10,
                    Height = 10,
                    Fill = Brush(fill),
                    Stroke = Brush(Accent),
                    StrokeThickness = 1.5,
                };
                Canvas.SetLeft(dot, screenPt.X - 5);
                Canvas.SetTop(dot, screenPt.Y - 5);
                _selectionOverlay.Children.Add(dot);
            }
            AddHandle(tl, Colors.White);
            AddHandle(tr, Colors.White);
            AddHandle(br, Colors.White);
            AddHandle(bl, Colors.White);

            var topMid = new Point((tl.X + tr.X) / 2, (tl.Y + tr.Y) / 2);
            var rotHandle = new Point(topMid.X, topMid.Y - 22);
            _selectionOverlay.Children.Add(new Line
            {
                X1 = topMid.X,
                Y1 = topMid.Y,
                X2 = rotHandle.X,
                Y2 = rotHandle.Y,
                Stroke = Brush(Accent),
                StrokeThickness = 1,
            });
            AddHandle(rotHandle, Accent);
        }
        else
        {
            DrawSelectedObjectOverlay();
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
