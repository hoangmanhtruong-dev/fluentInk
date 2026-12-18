using System.Diagnostics;
using FluentInk.UI.Services;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Shapes;

namespace FluentInk.UI;

internal sealed partial class Workspace
{
    private enum PresentationTool
    {
        Laser,
        Spotlight,
        FadingInk,
    }

    private sealed record FadingStroke(Polyline Line, long ReleasedAt);

    private static readonly TimeSpan InkLifetime = TimeSpan.FromSeconds(3);
    private readonly List<UIElement> _editorControls = [];
    private readonly List<FadingStroke> _fading = [];
    private readonly Dictionary<PresentationTool, Button> _presentationButtons = [];
    private FullscreenWindow? _fullscreen;
    private Grid? _presentationLayer;
    private Canvas? _presentationInput,
        _presentationInk,
        _presentationInkClip;
    private CompositeTransform? _presentationCamera;
    private RectangleGeometry? _presentationClip,
        _spotlightBounds;
    private EllipseGeometry? _spotlightHole;
    private Path? _spotlightMask;
    private Ellipse? _laserDot;
    private TextBlock? _presentationPage;
    private Polyline? _liveInk;
    private uint? _presentationPointer,
        _presentationPan;
    private Point? _presentationTip;
    private Point _presentationPanAt;
    private PresentationTool _presentationTool;
    private (double Zoom, double X, double Y, int PdfIndex) _editorCamera;
    private bool _fitPresentationOnResize;
    private bool _restoreHudAfterPresentation;
    private bool Presenting => _fullscreen != null;

    private void IslandKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (!e.Handled && e.Key == Windows.System.VirtualKey.F && GetKeyState(0x11) < 0 && _searchDialog == null)
        {
            e.Handled = true;
            ShowHandwritingSearch();
            return;
        }
        if (!e.Handled && GetKeyState(0x11) >= 0)
            e.Handled = HandlePresentationKey((int)e.Key, e.KeyStatus.WasKeyDown);
    }

    private bool HandlePresentationKey(int key, bool repeated)
    {
        if (key == 0x74)
        {
            if (!repeated)
                TogglePresentation();
        }
        else if (!Presenting)
            return false;
        else if (key == 0x1B)
            ExitPresentation();
        else if (key is >= '1' and <= '3')
            SetPresentationTool((PresentationTool)(key - '1'));
        else if ((InPdf || ActivePresentationFrame != null) && key is 0x21 or 0x22 or 0x25 or 0x27)
            MovePresentationPage(key is 0x21 or 0x25 ? -1 : 1);
        else
            return false;
        return true;
    }

    private async void TogglePresentation()
    {
        if (Presenting)
        {
            ExitPresentation();
            return;
        }
        if (!CanEdit)
            return;
        if (!RequirePremium(Loc.T("Premium.FeatPresentation")))
            return;

        _editorCamera = (_zoom, _x, _y, _pdfIndex);
        try
        {
            _fullscreen = new FullscreenWindow(_window);
        }
        catch (Exception ex)
        {
            await ShowError(ex);
            return;
        }

        ClearSelection();
        CancelTemplate();
        CloseWritingZoom();
        DismissQuickStart(persist: false);
        CloseOnboarding(persist: false);
        CloseTour(persist: false);
        _restoreHudAfterPresentation = _hud != null;
        StopHud();
        _navigation.Clear();
        _inkPanPointer = null;
        _ink.InkPresenter.IsInputEnabled = false;
        _presentationFrameIndex =
            HasFrameCanvas && _frames.Count > 0 ? Math.Max(0, _selectedFrame) : -1;
        foreach (var control in _editorControls)
            control.Visibility = Visibility.Collapsed;
        UpdatePdfNavigation();
        BuildPresentationLayer();
        SetPresentationTool(PresentationTool.Laser);
        _presentationButtons[PresentationTool.Laser].Focus(FocusState.Programmatic);
        if (InPdf)
        {
            FitPdf();
            _fitPresentationOnResize = true;
        }
        else if (ActivePresentationFrame is { } frame)
        {
            FitCanvasFrame(frame);
            _fitPresentationOnResize = true;
        }
        Refresh();
    }

    private void ExitPresentation()
    {
        if (_fullscreen is not { } fullscreen)
            return;
        ClearPresentationEffects();
        View.Children.Remove(_presentationLayer!);
        _presentationLayer = null;
        _presentationInput = _presentationInk = _presentationInkClip = null;
        _presentationCamera = null;
        _presentationClip = _spotlightBounds = null;
        _spotlightHole = null;
        _spotlightMask = null;
        _laserDot = null;
        _presentationPage = null;
        _presentationButtons.Clear();
        _fullscreen = null;
        _presentationFrameIndex = -1;
        _presentationPdfPaneOpen = false;
        foreach (var control in _editorControls)
            control.Visibility = Visibility.Visible;
        UpdateToolbarLayout(_field.ActualWidth);
        UpdatePdfNavigation();
        fullscreen.Restore();
        (_zoom, _x, _y) = (_editorCamera.Zoom, _editorCamera.X, _editorCamera.Y);
        _fitPresentationOnResize = InPdf && _editorCamera.PdfIndex != _pdfIndex;
        if (_fitPresentationOnResize)
            FitPdf();
        UpdateWritingInput();
        if (_restoreHudAfterPresentation)
        {
            _restoreHudAfterPresentation = false;
            ToggleHud();
        }
        Refresh();
    }

    private void BuildPresentationLayer()
    {
        _presentationLayer = new Grid();
        _presentationInput = new Canvas { Background = Brush(Colors.Transparent) };
        _presentationLayer.Children.Add(_presentationInput);
        _spotlightBounds = new RectangleGeometry();
        _spotlightHole = new EllipseGeometry();
        var mask = new GeometryGroup { FillRule = FillRule.EvenOdd };
        mask.Children.Add(_spotlightBounds);
        mask.Children.Add(_spotlightHole);
        _spotlightMask = new Path
        {
            Data = mask,
            Fill = Brush(Color.FromArgb(172, 0, 0, 0)),
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed,
        };
        _presentationInput.Children.Add(_spotlightMask);

        _presentationClip = new RectangleGeometry();
        _presentationInkClip = new Canvas { IsHitTestVisible = false, Clip = _presentationClip };
        _presentationCamera = new CompositeTransform();
        _presentationInk = new Canvas { RenderTransform = _presentationCamera };
        _presentationInkClip.Children.Add(_presentationInk);
        _presentationInput.Children.Add(_presentationInkClip);
        _laserDot = new Ellipse
        {
            Width = 14,
            Height = 14,
            Fill = Brush(Colors.Red),
            Stroke = Brush(Colors.White),
            StrokeThickness = 2,
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed,
        };
        _presentationInput.Children.Add(_laserDot);

        _presentationInput.PointerPressed += PresentationPressed;
        _presentationInput.PointerMoved += PresentationMoved;
        _presentationInput.PointerReleased += PresentationReleased;
        _presentationInput.PointerCanceled += PresentationCanceled;
        _presentationInput.PointerCaptureLost += PresentationCanceled;
        _presentationInput.PointerExited += (_, _) =>
        {
            _presentationTip = null;
            UpdatePresentationVisuals();
        };
        _presentationInput.PointerWheelChanged += (_, e) =>
        {
            if (
                _busy
                || ActivePresentationFrame != null
                || _presentationPointer != null
                || _presentationPan != null
            )
                return;
            var point = e.GetCurrentPoint(_presentationInput);
            Zoom(point.Position, Math.Pow(1.15, point.Properties.MouseWheelDelta / 120.0));
            ScheduleFrame();
            e.Handled = true;
        };

        var tools = Row();
        foreach (
            var (tool, label) in new[]
            {
                (PresentationTool.Laser, Loc.T("Present.Laser")),
                (PresentationTool.Spotlight, Loc.T("Present.Spotlight")),
                (PresentationTool.FadingInk, Loc.T("Present.FadingInk")),
            }
        )
        {
            var button = Button(label, null, () => SetPresentationTool(tool));
            _presentationButtons.Add(tool, button);
            tools.Children.Add(button);
        }
        tools.Children.Add(Button(Loc.T("Present.Exit"), null, ExitPresentation));
        var toolsDock = Dock(tools, HorizontalAlignment.Center, VerticalAlignment.Bottom, new Thickness(12));
        toolsDock.RequestedTheme = _theme.XamlTheme;
        _presentationLayer.Children.Add(toolsDock);
        if (InPdf || ActivePresentationFrame != null)
        {
            var pages = Row();
            if (InPdf)
                pages.Children.Add(Button(Loc.T("Present.PdfPages"), "\uE8A9", TogglePdfPages));
            pages.Children.Add(Button(Loc.T("Present.PrevPage"), "\uE76B", () => MovePresentationPage(-1)));
            _presentationPage = new TextBlock
            {
                VerticalAlignment = VerticalAlignment.Center,
                MaxWidth = 220,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            pages.Children.Add(_presentationPage);
            pages.Children.Add(Button(Loc.T("Present.NextPage"), "\uE76C", () => MovePresentationPage(1)));
            var pagesDock = Dock(pages, HorizontalAlignment.Right, VerticalAlignment.Top, new Thickness(12));
            pagesDock.RequestedTheme = _theme.XamlTheme;
            _presentationLayer.Children.Add(pagesDock);
        }
        View.Children.Add(_presentationLayer);
    }

    private void MovePresentationPage(int delta)
    {
        if (InPdf)
            NavigatePdf(_pdfIndex + delta);
        else
            MovePresentationFrame(delta);
    }

    private void SetPresentationTool(PresentationTool tool)
    {
        if (!Presenting)
            return;
        CancelPresentationPointer();
        _presentationTool = tool;
        foreach (var (item, button) in _presentationButtons)
            button.Background = item == tool ? _theme.ActiveButton : Brush(Colors.Transparent);
        UpdatePresentationVisuals();
    }

    private void PresentationPressed(object sender, PointerRoutedEventArgs e)
    {
        if (
            _busy
            || _presentationInput == null
            || _presentationPointer != null
            || _presentationPan != null
        )
            return;
        var pointer = e.GetCurrentPoint(_presentationInput);
        _presentationTip = pointer.Position;
        if (pointer.Properties.IsRightButtonPressed || pointer.Properties.IsMiddleButtonPressed)
        {
            if (ActivePresentationFrame != null)
                return;
            if (_presentationInput.CapturePointer(e.Pointer))
            {
                _presentationPan = e.Pointer.PointerId;
                _presentationPanAt = pointer.Position;
            }
        }
        else if (
            _presentationTool == PresentationTool.FadingInk
            && pointer.IsInContact
            && (
                (CurrentPageSize == null && ActivePresentationFrame == null)
                || _pageClip.Rect.Contains(pointer.Position)
            )
            && _presentationInput.CapturePointer(e.Pointer)
        )
        {
            _presentationPointer = e.Pointer.PointerId;
            BeginFadingStroke(pointer.Position);
        }
        UpdatePresentationVisuals();
        e.Handled = true;
    }

    private void PresentationMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_busy || _presentationInput == null)
            return;
        var point = e.GetCurrentPoint(_presentationInput).Position;
        _presentationTip = point;
        if (_presentationPan == e.Pointer.PointerId)
        {
            _x += point.X - _presentationPanAt.X;
            _y += point.Y - _presentationPanAt.Y;
            _presentationPanAt = point;
            ScheduleFrame();
        }
        if (_presentationPointer == e.Pointer.PointerId)
        {
            var points = e.GetIntermediatePoints(_presentationInput);
            for (int i = points.Count - 1; i >= 0; i--)
                AddFadingPoint(points[i].Position);
        }
        UpdatePresentationVisuals();
    }

    private void PresentationReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_presentationInput == null)
            return;
        uint id = e.Pointer.PointerId;
        if (_presentationPointer == id)
        {
            AddFadingPoint(e.GetCurrentPoint(_presentationInput).Position);
            _presentationPointer = null;
            FinishFadingStroke();
        }
        else if (_presentationPan == id)
            _presentationPan = null;
        else
            return;
        _presentationInput.ReleasePointerCapture(e.Pointer);
    }

    private void PresentationCanceled(object sender, PointerRoutedEventArgs e)
    {
        if (_presentationPointer == e.Pointer.PointerId || _presentationPan == e.Pointer.PointerId)
            CancelPresentationPointer();
    }

    private void BeginFadingStroke(Point screen)
    {
        _liveInk = new Polyline
        {
            Stroke = Brush(Colors.Crimson),
            StrokeThickness = 4 / _zoom,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
        };
        _presentationInk!.Children.Add(_liveInk);
        AddFadingPoint(screen);
    }

    private void AddFadingPoint(Point screen)
    {
        if (_liveInk == null)
            return;
        var world = World(screen);
        if (_liveInk.Points.Count == 0 || Distance(world, _liveInk.Points[^1]) * _zoom >= .5)
            _liveInk.Points.Add(world);
    }

    private void FinishFadingStroke()
    {
        if (_liveInk == null)
            return;
        if (_liveInk.Points.Count == 1)
        {
            var p = _liveInk.Points[0];
            _liveInk.Points.Add(new Point(p.X + .1 / _zoom, p.Y));
        }
        if (_fading.Count == 0)
            CompositionTarget.Rendering += FadeFrame;
        _fading.Add(new FadingStroke(_liveInk, Stopwatch.GetTimestamp()));
        _liveInk = null;
    }

    private void FadeFrame(object? sender, object e)
    {
        long now = Stopwatch.GetTimestamp();
        for (int i = _fading.Count - 1; i >= 0; i--)
        {
            var stroke = _fading[i];
            var elapsed = Stopwatch.GetElapsedTime(stroke.ReleasedAt, now);
            if (elapsed >= InkLifetime)
            {
                _presentationInk!.Children.Remove(stroke.Line);
                _fading.RemoveAt(i);
            }
            else
                stroke.Line.Opacity = 1 - elapsed.TotalSeconds / InkLifetime.TotalSeconds;
        }
        if (_fading.Count == 0)
            CompositionTarget.Rendering -= FadeFrame;
    }

    private void CancelPresentationPointer()
    {
        _presentationPointer = _presentationPan = null;
        _presentationInput?.ReleasePointerCaptures();
        if (_liveInk != null)
            _presentationInk?.Children.Remove(_liveInk);
        _liveInk = null;
    }

    private void ClearPresentationEffects()
    {
        CancelPresentationPointer();
        _presentationTip = null;
        _fading.Clear();
        _presentationInk?.Children.Clear();
        CompositionTarget.Rendering -= FadeFrame;
        UpdatePresentationVisuals();
    }

    private void UpdatePresentationVisuals()
    {
        if (_presentationLayer == null)
            return;
        double width = View.ActualWidth,
            height = View.ActualHeight;
        var viewport = new Rect(0, 0, width, height);
        var clip = viewport;
        if (CurrentPageSize != null || ActivePresentationFrame != null)
            clip.Intersect(_pageClip.Rect);
        _presentationClip!.Rect = clip;
        _presentationCamera!.ScaleX = _presentationCamera.ScaleY = _zoom;
        _presentationCamera.TranslateX = _x;
        _presentationCamera.TranslateY = _y;
        if (_presentationPage != null)
            _presentationPage.Text = ActivePresentationFrame is { } frame
                ? $"{_presentationFrameIndex + 1} / {_frames.Count} · {frame.Name}"
                : $"{_pdfIndex + 1} / {_pdfPages.Count}";

        bool laser = _presentationTip.HasValue && _presentationTool == PresentationTool.Laser;
        bool spotlight =
            _presentationTip.HasValue && _presentationTool == PresentationTool.Spotlight;
        _laserDot!.Visibility = laser ? Visibility.Visible : Visibility.Collapsed;
        _spotlightMask!.Visibility = spotlight ? Visibility.Visible : Visibility.Collapsed;
        if (_presentationTip is not { } point)
            return;
        if (laser)
        {
            Canvas.SetLeft(_laserDot, point.X - _laserDot.Width / 2);
            Canvas.SetTop(_laserDot, point.Y - _laserDot.Height / 2);
        }
        if (spotlight)
        {
            _spotlightBounds!.Rect = viewport;
            _spotlightHole!.Center = point;
            _spotlightHole.RadiusX = _spotlightHole.RadiusY = Math.Clamp(
                Math.Min(width, height) * .13,
                60,
                145
            );
        }
    }
}
