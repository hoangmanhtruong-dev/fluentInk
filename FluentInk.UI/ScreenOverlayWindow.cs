using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using FluentInk.UI.Services;

namespace FluentInk.UI;

/// <summary>
/// Full-screen transparent Topmost WPF annotation overlay allowing teachers to draw
/// directly over PowerPoint, Zoom, Meet, or browser slides with instant
/// Draw Mode ↔ Click-Through Mode (WS_EX_TRANSPARENT) toggling via an always-clickable
/// floating control pill or the global Ctrl+Shift+O hotkey.
/// </summary>
public sealed class ScreenOverlayWindow : Window
{
    public enum OverlayTool
    {
        Pen,
        Highlighter,
        Laser,
        Eraser,
    }

    private sealed record UndoAction(Stroke[] Added, Stroke[] Removed);
    private sealed record LaserTrail(Polyline Line, long ReleasedAt);

    private const int GwlExStyle = -20;
    private const int WsExTransparent = 0x00000020;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExLayered = 0x00080000;

    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpFrameChanged = 0x0020;

    private const int WmHotkey = 0x0312;
    private const int ToggleHotkeyId = 0x4649; // "FI"
    private const uint ModControl = 0x0002;
    private const uint ModShift = 0x0004;
    private const uint ModNoRepeat = 0x4000;
    private const uint VkO = 0x4F;

    private static readonly TimeSpan LaserLifetime = TimeSpan.FromSeconds(2.5);
    private static readonly SolidColorBrush CaptureBrush = CreateFrozenBrush(Color.FromArgb(1, 0, 0, 0));
    private static readonly SolidColorBrush TealBrush = CreateFrozenBrush(Color.FromRgb(0, 134, 120));
    private static readonly SolidColorBrush AmberBrush = CreateFrozenBrush(Color.FromRgb(202, 114, 24));
    private static readonly SolidColorBrush PillBgBrush = CreateFrozenBrush(Color.FromArgb(242, 24, 28, 32));
    private static readonly SolidColorBrush PillBorderBrush = CreateFrozenBrush(Color.FromArgb(220, 68, 78, 86));
    private static readonly SolidColorBrush ActiveToolBrush = CreateFrozenBrush(Color.FromArgb(190, 0, 134, 120));
    private static readonly SolidColorBrush HoverMutedBrush = CreateFrozenBrush(Color.FromArgb(40, 255, 255, 255));

    private static readonly Color[] QuickColors =
    [
        Color.FromRgb(224, 49, 49),   // Crimson Red
        Color.FromRgb(0, 168, 150),   // FluentInk Teal
        Color.FromRgb(37, 99, 235),   // Royal Blue
        Color.FromRgb(245, 158, 11),  // Gold / Yellow
        Color.FromRgb(255, 255, 255), // White
    ];

    private readonly InkCanvas _inkCanvas;
    private readonly Canvas _laserLayer;
    private readonly Ellipse _laserDot;
    private readonly List<LaserTrail> _laserTrails = [];
    private readonly Stack<UndoAction> _undoStack = new();
    private readonly Dictionary<OverlayTool, Button> _toolButtons = [];
    private readonly List<(Button Button, Color Color)> _colorButtons = [];

    private Window? _pillWindow;
    private Button? _modeButton;
    private TextBlock? _modeText;
    private Ellipse? _modeDot;
    private Button? _undoButton;
    private HwndSource? _pillHwndSource;
    private DispatcherTimer? _laserTimer;
    private Polyline? _activeLaserLine;

    private OverlayTool _activeTool = OverlayTool.Pen;
    private Color _penColor = QuickColors[0];
    private Color _highlighterColor = QuickColors[3];
    private int _monitorIndex;
    private bool _clickThrough;
    private bool _excludeToolbarFromCapture;
    private bool _hotkeyRegistered;
    private bool _replayingUndo;
    private bool _closing;

    public bool IsClickThrough => _clickThrough;
    public OverlayTool ActiveTool => _activeTool;

    public ScreenOverlayWindow()
    {
        Title = Loc.T("Live.Overlay");
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        Topmost = true;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.Manual;

        var root = new Grid { Background = Brushes.Transparent };

        _inkCanvas = new InkCanvas
        {
            Background = CaptureBrush,
            EditingMode = InkCanvasEditingMode.Ink,
            UseCustomCursor = false,
        };
        _inkCanvas.Strokes.StrokesChanged += OnStrokesChanged;

        _laserLayer = new Canvas
        {
            Background = Brushes.Transparent,
            IsHitTestVisible = false,
        };
        _laserDot = new Ellipse
        {
            Width = 14,
            Height = 14,
            Fill = CreateFrozenBrush(Color.FromRgb(239, 68, 68)),
            Stroke = Brushes.White,
            StrokeThickness = 2,
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed,
        };
        _laserLayer.Children.Add(_laserDot);
        _laserLayer.MouseLeftButtonDown += OnLaserDown;
        _laserLayer.MouseMove += OnLaserMove;
        _laserLayer.MouseLeftButtonUp += OnLaserUp;
        _laserLayer.MouseLeave += (_, _) => _laserDot.Visibility = Visibility.Collapsed;

        root.Children.Add(_inkCanvas);
        root.Children.Add(_laserLayer);
        Content = root;

        ApplyTool(OverlayTool.Pen);

        SourceInitialized += OnOverlaySourceInitialized;
        Loaded += OnOverlayLoaded;
        KeyDown += OnOverlayKeyDown;
        Closing += OnOverlayClosing;
    }

    /// <summary>
    /// Positions the overlay across the monitor currently hosting <paramref name="referenceWindow"/>.
    /// </summary>
    public void MoveToMonitorContaining(Window? referenceWindow)
    {
        int idx = PresenterWindow.GetMonitorIndexForWindow(referenceWindow);
        MoveToMonitor(idx);
    }

    /// <summary>
    /// Positions the full-screen transparent overlay on the specified display monitor index.
    /// </summary>
    public bool MoveToMonitor(int monitorIndex)
    {
        var monitors = PresenterWindow.GetMonitors();
        if (monitorIndex < 0 || monitorIndex >= monitors.Count)
            return false;

        _monitorIndex = monitorIndex;
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != nint.Zero)
        {
            ApplyOverlayMonitorBounds(hwnd, monitors[monitorIndex]);
            PositionPillWindow(monitors[monitorIndex]);
        }
        return true;
    }

    /// <summary>
    /// Switches immediately between Draw Mode (<c>false</c>) and Click-Through Mode (<c>true</c>)
    /// using Win32 <c>WS_EX_TRANSPARENT</c> + <c>WS_EX_LAYERED</c>, while keeping the floating
    /// control pill clickable.
    /// </summary>
    public void SetClickThrough(bool clickThrough)
    {
        _clickThrough = clickThrough;
        ApplyWindowStyles();
        UpdateInteractionSurface();
        UpdateModeIndicator();
    }

    /// <summary>
    /// Toggles between Draw Mode and Click-Through Mode.
    /// </summary>
    public void ToggleClickThrough() => SetClickThrough(!_clickThrough);

    /// <summary>
    /// Selects the active overlay drawing tool. Automatically enters Draw Mode when a drawing tool is picked.
    /// </summary>
    public void SelectTool(OverlayTool tool)
    {
        ApplyTool(tool);
        if (_clickThrough)
            SetClickThrough(false);
    }

    /// <summary>
    /// Clears all annotations on the transparent overlay (can be undone via Undo).
    /// </summary>
    public void ClearAnnotations()
    {
        if (_inkCanvas.Strokes.Count > 0)
            _inkCanvas.Strokes.Clear();
        ClearLaserTrails();
    }

    /// <summary>
    /// Undoes the most recent stroke addition, erase, or clear action.
    /// </summary>
    public void UndoLastAction()
    {
        if (_undoStack.Count == 0)
            return;

        var action = _undoStack.Pop();
        _replayingUndo = true;
        try
        {
            foreach (var added in action.Added)
                if (_inkCanvas.Strokes.Contains(added))
                    _inkCanvas.Strokes.Remove(added);

            foreach (var removed in action.Removed)
                if (!_inkCanvas.Strokes.Contains(removed))
                    _inkCanvas.Strokes.Add(removed);
        }
        finally
        {
            _replayingUndo = false;
        }
        UpdateUndoButtonState();
    }

    /// <summary>
    /// Applies <see cref="DisplayCaptureGuard"/> to the floating control pill so viewers on
    /// Zoom / OBS see only the annotations without the control toolbar.
    /// </summary>
    public void SetExcludeToolbarFromCapture(bool exclude)
    {
        _excludeToolbarFromCapture = exclude;
        if (_pillWindow != null)
            DisplayCaptureGuard.SetExcludedFromCapture(_pillWindow, exclude);
    }

    private void OnOverlaySourceInitialized(object? sender, EventArgs e)
    {
        var monitors = PresenterWindow.GetMonitors();
        if (monitors.Count > 0)
        {
            int idx = Math.Clamp(_monitorIndex, 0, monitors.Count - 1);
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != nint.Zero)
                ApplyOverlayMonitorBounds(hwnd, monitors[idx]);
        }
        ApplyWindowStyles();
    }

    private void OnOverlayLoaded(object sender, RoutedEventArgs e)
    {
        EnsurePillWindow();
    }

    private void OnOverlayKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && !_clickThrough)
        {
            SetClickThrough(true);
            e.Handled = true;
        }
        else if (e.Key == Key.Z && (Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            UndoLastAction();
            e.Handled = true;
        }
    }

    private void OnOverlayClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_closing)
            return;
        _closing = true;
        StopLaserTimer();
        UnregisterGlobalHotkey();

        var pill = _pillWindow;
        _pillWindow = null;
        if (pill != null)
        {
            try
            {
                pill.Close();
            }
            catch
            {
                // Ignore shutdown race.
            }
        }
    }

    private void ApplyWindowStyles()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == nint.Zero)
            return;

        int exStyle = GetWindowLong(hwnd, GwlExStyle);
        exStyle |= WsExLayered | WsExToolWindow;
        if (_clickThrough)
            exStyle |= WsExTransparent;
        else
            exStyle &= ~WsExTransparent;

        SetWindowLong(hwnd, GwlExStyle, exStyle);
    }

    private void UpdateInteractionSurface()
    {
        if (_clickThrough)
        {
            _inkCanvas.IsHitTestVisible = false;
            _inkCanvas.Background = Brushes.Transparent;
            _laserLayer.IsHitTestVisible = false;
            _laserLayer.Background = Brushes.Transparent;
            _laserDot.Visibility = Visibility.Collapsed;
            return;
        }

        bool isLaser = _activeTool == OverlayTool.Laser;
        _inkCanvas.IsHitTestVisible = !isLaser;
        _inkCanvas.Background = isLaser ? Brushes.Transparent : CaptureBrush;
        _laserLayer.IsHitTestVisible = isLaser;
        _laserLayer.Background = isLaser ? CaptureBrush : Brushes.Transparent;
        if (!isLaser)
            _laserDot.Visibility = Visibility.Collapsed;
    }

    private void ApplyTool(OverlayTool tool)
    {
        _activeTool = tool;
        switch (tool)
        {
            case OverlayTool.Pen:
                _inkCanvas.EditingMode = InkCanvasEditingMode.Ink;
                _inkCanvas.DefaultDrawingAttributes = new DrawingAttributes
                {
                    Color = _penColor,
                    Width = 3.5,
                    Height = 3.5,
                    FitToCurve = true,
                    IgnorePressure = false,
                    IsHighlighter = false,
                    StylusTip = StylusTip.Ellipse,
                };
                break;

            case OverlayTool.Highlighter:
                _inkCanvas.EditingMode = InkCanvasEditingMode.Ink;
                _inkCanvas.DefaultDrawingAttributes = new DrawingAttributes
                {
                    Color = _highlighterColor,
                    Width = 20,
                    Height = 20,
                    FitToCurve = true,
                    IgnorePressure = true,
                    IsHighlighter = true,
                    StylusTip = StylusTip.Rectangle,
                };
                break;

            case OverlayTool.Eraser:
                _inkCanvas.EditingMode = InkCanvasEditingMode.EraseByStroke;
                break;

            case OverlayTool.Laser:
                _inkCanvas.EditingMode = InkCanvasEditingMode.None;
                break;
        }

        UpdateInteractionSurface();
        UpdatePillToolHighlights();
    }

    private void SelectColor(Color color)
    {
        if (_activeTool == OverlayTool.Highlighter)
            _highlighterColor = color;
        else
        {
            _penColor = color;
            if (_activeTool is OverlayTool.Eraser or OverlayTool.Laser)
                _activeTool = OverlayTool.Pen;
        }
        ApplyTool(_activeTool);
        if (_clickThrough)
            SetClickThrough(false);
    }

    private void OnStrokesChanged(object sender, StrokeCollectionChangedEventArgs e)
    {
        if (_replayingUndo)
            return;
        if (e.Added.Count == 0 && e.Removed.Count == 0)
            return;
        _undoStack.Push(new UndoAction(e.Added.ToArray(), e.Removed.ToArray()));
        UpdateUndoButtonState();
    }

    private void OnLaserDown(object sender, MouseButtonEventArgs e)
    {
        if (_clickThrough || _activeTool != OverlayTool.Laser)
            return;
        var pos = e.GetPosition(_laserLayer);
        UpdateLaserDot(pos);
        _activeLaserLine = new Polyline
        {
            Stroke = CreateFrozenBrush(Color.FromRgb(239, 68, 68)),
            StrokeThickness = 4,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            IsHitTestVisible = false,
        };
        _activeLaserLine.Points.Add(pos);
        _laserLayer.Children.Insert(0, _activeLaserLine);
        _laserLayer.CaptureMouse();
        e.Handled = true;
    }

    private void OnLaserMove(object sender, MouseEventArgs e)
    {
        if (_clickThrough || _activeTool != OverlayTool.Laser)
            return;
        var pos = e.GetPosition(_laserLayer);
        UpdateLaserDot(pos);
        if (_activeLaserLine != null && e.LeftButton == MouseButtonState.Pressed)
            _activeLaserLine.Points.Add(pos);
    }

    private void OnLaserUp(object sender, MouseButtonEventArgs e)
    {
        if (_activeLaserLine == null)
            return;
        _laserLayer.ReleaseMouseCapture();
        if (_activeLaserLine.Points.Count == 1)
        {
            var p = _activeLaserLine.Points[0];
            _activeLaserLine.Points.Add(new Point(p.X + 0.5, p.Y));
        }
        _laserTrails.Add(new LaserTrail(_activeLaserLine, Stopwatch.GetTimestamp()));
        _activeLaserLine = null;
        EnsureLaserTimer();
        e.Handled = true;
    }

    private void UpdateLaserDot(Point pos)
    {
        _laserDot.Visibility = Visibility.Visible;
        Canvas.SetLeft(_laserDot, pos.X - _laserDot.Width / 2);
        Canvas.SetTop(_laserDot, pos.Y - _laserDot.Height / 2);
    }

    private void EnsureLaserTimer()
    {
        if (_laserTimer != null)
        {
            if (!_laserTimer.IsEnabled)
                _laserTimer.Start();
            return;
        }
        _laserTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        _laserTimer.Tick += OnLaserTimerTick;
        _laserTimer.Start();
    }

    private void StopLaserTimer()
    {
        if (_laserTimer == null)
            return;
        _laserTimer.Stop();
        _laserTimer.Tick -= OnLaserTimerTick;
        _laserTimer = null;
    }

    private void OnLaserTimerTick(object? sender, EventArgs e)
    {
        long now = Stopwatch.GetTimestamp();
        for (int i = _laserTrails.Count - 1; i >= 0; i--)
        {
            var trail = _laserTrails[i];
            var elapsed = Stopwatch.GetElapsedTime(trail.ReleasedAt, now);
            if (elapsed >= LaserLifetime)
            {
                _laserLayer.Children.Remove(trail.Line);
                _laserTrails.RemoveAt(i);
            }
            else
            {
                trail.Line.Opacity = Math.Max(0, 1.0 - elapsed.TotalSeconds / LaserLifetime.TotalSeconds);
            }
        }
        if (_laserTrails.Count == 0)
            _laserTimer?.Stop();
    }

    private void ClearLaserTrails()
    {
        if (_activeLaserLine != null)
        {
            _laserLayer.Children.Remove(_activeLaserLine);
            _activeLaserLine = null;
        }
        foreach (var trail in _laserTrails)
            _laserLayer.Children.Remove(trail.Line);
        _laserTrails.Clear();
        _laserTimer?.Stop();
    }

    private void EnsurePillWindow()
    {
        if (_pillWindow != null || _closing)
            return;

        _toolButtons.Clear();
        _colorButtons.Clear();

        var pill = new Window
        {
            Title = Loc.T("Live.Overlay"),
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            ResizeMode = ResizeMode.NoResize,
            SizeToContent = SizeToContent.WidthAndHeight,
            Topmost = true,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Owner = this,
        };

        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
        };

        // Drag handle
        var grip = new TextBlock
        {
            Text = "⋮⋮",
            FontSize = 13,
            Foreground = CreateFrozenBrush(Color.FromArgb(165, 220, 228, 234)),
            VerticalAlignment = VerticalAlignment.Center,
            Padding = new Thickness(6, 4, 6, 4),
            Cursor = Cursors.SizeAll,
        };
        grip.MouseLeftButtonDown += (_, e) =>
        {
            if (e.LeftButton == MouseButtonState.Pressed)
            {
                try
                {
                    pill.DragMove();
                }
                catch
                {
                    // Ignore drag interruption.
                }
            }
        };
        row.Children.Add(grip);

        // Mode toggle button (Draw Mode <-> Click-Through Mode)
        _modeDot = new Ellipse
        {
            Width = 8,
            Height = 8,
            Fill = Brushes.White,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 6, 0),
        };
        _modeText = new TextBlock
        {
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.White,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var modeContent = new StackPanel { Orientation = Orientation.Horizontal };
        modeContent.Children.Add(_modeDot);
        modeContent.Children.Add(_modeText);

        _modeButton = new Button
        {
            Content = modeContent,
            Padding = new Thickness(10, 5, 10, 5),
            Margin = new Thickness(2, 0, 6, 0),
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
            ToolTip = Loc.T("Live.OverlayToggleTip"),
        };
        _modeButton.Template = BuildRoundedButtonTemplate(12);
        _modeButton.Click += (_, _) => ToggleClickThrough();
        row.Children.Add(_modeButton);

        row.Children.Add(MakePillDivider());

        // Tools: Pen, Highlighter, Laser, Eraser
        AddToolButton(row, OverlayTool.Pen, "\uED63", Loc.T("Live.OverlayPen"));
        AddToolButton(row, OverlayTool.Highlighter, "\uE7E6", Loc.T("Live.OverlayHighlighter"));
        AddToolButton(row, OverlayTool.Laser, "\uE95D", Loc.T("Live.OverlayLaser"));
        AddToolButton(row, OverlayTool.Eraser, "\uE75C", Loc.T("Live.OverlayEraser"));

        row.Children.Add(MakePillDivider());

        // Quick colors
        foreach (var c in QuickColors)
        {
            var swatchColor = c;
            var dot = new Ellipse
            {
                Width = 14,
                Height = 14,
                Fill = CreateFrozenBrush(swatchColor),
                Stroke = CreateFrozenBrush(Color.FromArgb(140, 255, 255, 255)),
                StrokeThickness = 1,
            };
            var btn = new Button
            {
                Content = dot,
                Width = 24,
                Height = 24,
                Margin = new Thickness(2, 0, 2, 0),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
            };
            btn.Template = BuildRoundedButtonTemplate(12);
            btn.Click += (_, _) => SelectColor(swatchColor);
            _colorButtons.Add((btn, swatchColor));
            row.Children.Add(btn);
        }

        row.Children.Add(MakePillDivider());

        // Undo, Clear, Close
        _undoButton = MakeGlyphButton("\uE7A7", Loc.T("Live.OverlayUndo"), UndoLastAction);
        row.Children.Add(_undoButton);
        row.Children.Add(MakeGlyphButton("\uE74D", Loc.T("Live.OverlayClear"), ClearAnnotations));

        var closeBtn = MakeGlyphButton("\uE8BB", Loc.T("Common.Close"), Close);
        closeBtn.Foreground = CreateFrozenBrush(Color.FromRgb(248, 113, 113));
        row.Children.Add(closeBtn);

        pill.Content = new Border
        {
            Background = PillBgBrush,
            BorderBrush = PillBorderBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(18),
            Padding = new Thickness(6, 5, 8, 5),
            Child = row,
        };

        pill.SourceInitialized += OnPillSourceInitialized;
        pill.Closed += (_, _) =>
        {
            UnregisterGlobalHotkey();
            if (!_closing)
            {
                _pillWindow = null;
                Close();
            }
        };

        _pillWindow = pill;
        if (_excludeToolbarFromCapture)
            DisplayCaptureGuard.SetExcludedFromCapture(pill, true);

        UpdateModeIndicator();
        UpdatePillToolHighlights();
        UpdateUndoButtonState();

        var monitors = PresenterWindow.GetMonitors();
        if (monitors.Count > 0)
        {
            int idx = Math.Clamp(_monitorIndex, 0, monitors.Count - 1);
            PositionPillWindow(monitors[idx]);
        }

        pill.Show();
    }

    private void OnPillSourceInitialized(object? sender, EventArgs e)
    {
        if (_pillWindow == null)
            return;
        var hwnd = new WindowInteropHelper(_pillWindow).Handle;
        if (hwnd == nint.Zero)
            return;

        int exStyle = GetWindowLong(hwnd, GwlExStyle);
        SetWindowLong(hwnd, GwlExStyle, exStyle | WsExToolWindow);

        if (_excludeToolbarFromCapture)
            DisplayCaptureGuard.SetExcludedFromCapture(hwnd, true);

        _pillHwndSource = HwndSource.FromHwnd(hwnd);
        _pillHwndSource?.AddHook(PillWndProc);
        try
        {
            _hotkeyRegistered = RegisterHotKey(
                hwnd,
                ToggleHotkeyId,
                ModControl | ModShift | ModNoRepeat,
                VkO
            );
        }
        catch
        {
            _hotkeyRegistered = false;
        }
    }

    private nint PillWndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == WmHotkey && wParam.ToInt32() == ToggleHotkeyId)
        {
            ToggleClickThrough();
            handled = true;
        }
        return nint.Zero;
    }

    private void UnregisterGlobalHotkey()
    {
        if (_pillHwndSource != null)
        {
            var hwnd = _pillHwndSource.Handle;
            if (_hotkeyRegistered && hwnd != nint.Zero)
            {
                try
                {
                    UnregisterHotKey(hwnd, ToggleHotkeyId);
                }
                catch
                {
                    // Ignore cleanup error.
                }
                _hotkeyRegistered = false;
            }
            _pillHwndSource.RemoveHook(PillWndProc);
            _pillHwndSource = null;
        }
    }

    private void PositionPillWindow(DisplayMonitorInfo monitor)
    {
        if (_pillWindow == null)
            return;
        var dpi = VisualTreeHelper.GetDpi(this);
        double scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
        double scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;
        double workLeft = monitor.WorkAreaPixels.Left / scaleX;
        double workTop = monitor.WorkAreaPixels.Top / scaleY;
        double workWidth = monitor.WorkAreaPixels.Width / scaleX;

        const double estimatedWidth = 520;
        _pillWindow.Left = workLeft + Math.Max(12, (workWidth - estimatedWidth) / 2.0);
        _pillWindow.Top = workTop + 14;
    }

    private static void ApplyOverlayMonitorBounds(nint hwnd, DisplayMonitorInfo monitor)
    {
        SetWindowPos(
            hwnd,
            nint.Zero,
            (int)Math.Round(monitor.BoundsPixels.Left),
            (int)Math.Round(monitor.BoundsPixels.Top),
            Math.Max(320, (int)Math.Round(monitor.BoundsPixels.Width)),
            Math.Max(240, (int)Math.Round(monitor.BoundsPixels.Height)),
            SwpNoZOrder | SwpNoActivate | SwpFrameChanged
        );
    }

    private void AddToolButton(StackPanel row, OverlayTool tool, string glyph, string tooltip)
    {
        var btn = MakeGlyphButton(glyph, tooltip, () => SelectTool(tool));
        _toolButtons[tool] = btn;
        row.Children.Add(btn);
    }

    private static Button MakeGlyphButton(string glyph, string tooltip, Action click)
    {
        var btn = new Button
        {
            Content = new TextBlock
            {
                Text = glyph,
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                FontSize = 14,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
            Width = 30,
            Height = 28,
            Margin = new Thickness(1, 0, 1, 0),
            Background = Brushes.Transparent,
            Foreground = Brushes.White,
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
            ToolTip = tooltip,
        };
        btn.Template = BuildRoundedButtonTemplate(8);
        btn.Click += (_, _) => click();
        return btn;
    }

    private static Border MakePillDivider() =>
        new()
        {
            Width = 1,
            Height = 18,
            Margin = new Thickness(5, 0, 5, 0),
            Background = CreateFrozenBrush(Color.FromArgb(90, 255, 255, 255)),
            VerticalAlignment = VerticalAlignment.Center,
        };

    private static ControlTemplate BuildRoundedButtonTemplate(double radius)
    {
        var template = new ControlTemplate(typeof(Button));
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(BackgroundProperty));
        border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(PaddingProperty));
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(presenter);
        template.VisualTree = border;
        return template;
    }

    private void UpdateModeIndicator()
    {
        if (_modeButton == null || _modeText == null || _modeDot == null)
            return;
        _modeButton.Background = _clickThrough ? AmberBrush : TealBrush;
        _modeText.Text = _clickThrough
            ? Loc.T("Live.OverlayClickThrough")
            : Loc.T("Live.OverlayDrawMode");
        _modeDot.Opacity = _clickThrough ? 0.55 : 1.0;
    }

    private void UpdatePillToolHighlights()
    {
        foreach (var (tool, btn) in _toolButtons)
            btn.Background = tool == _activeTool ? ActiveToolBrush : Brushes.Transparent;

        Color activeColor = _activeTool == OverlayTool.Highlighter ? _highlighterColor : _penColor;
        foreach (var (btn, color) in _colorButtons)
            btn.Background =
                (_activeTool is OverlayTool.Pen or OverlayTool.Highlighter) && color == activeColor
                    ? HoverMutedBrush
                    : Brushes.Transparent;
    }

    private void UpdateUndoButtonState()
    {
        if (_undoButton == null)
            return;
        bool canUndo = _undoStack.Count > 0;
        _undoButton.IsEnabled = canUndo;
        _undoButton.Opacity = canUndo ? 1.0 : 0.35;
    }

    private static SolidColorBrush CreateFrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    [DllImport("user32", SetLastError = true)]
    private static extern int GetWindowLong(nint hWnd, int nIndex);

    [DllImport("user32", SetLastError = true)]
    private static extern int SetWindowLong(nint hWnd, int nIndex, int dwNewLong);

    [DllImport("user32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(nint hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(nint hWnd, int id);

    [DllImport("user32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(
        nint hwnd,
        nint hWndInsertAfter,
        int x,
        int y,
        int cx,
        int cy,
        uint uFlags
    );
}
