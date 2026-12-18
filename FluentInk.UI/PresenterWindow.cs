using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FluentInk.InkEngine;
using FluentInk.UI.Services;

namespace FluentInk.UI;

/// <summary>
/// Physical pixel metadata for a connected Windows display monitor.
/// </summary>
public sealed record DisplayMonitorInfo(
    int Index,
    string DeviceName,
    bool IsPrimary,
    Rect BoundsPixels,
    Rect WorkAreaPixels
);

/// <summary>
/// Clean secondary WPF window displaying only the mirrored board surface (no toolbars,
/// menus, or chrome) for multi-monitor projection or Zoom / OBS / TikTok LIVE Studio capture.
/// </summary>
public sealed class PresenterWindow : Window
{
    private const uint MonitorInfoPrimary = 0x00000001;
    private const uint MonitorDefaultToNearest = 0x00000002;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpFrameChanged = 0x0020;

    private readonly Grid _root;
    private readonly Image _image;
    private WriteableBitmap? _frameBitmap;
    private Color _currentBg = Colors.White;
    private int _monitorIndex;
    private bool _fullscreen;
    private bool _hasPendingPlacement;
    private bool _isClosed;

    public bool IsBorderlessFullscreen => _fullscreen;
    public int CurrentMonitorIndex => _monitorIndex;

    public PresenterWindow()
    {
        Title = Loc.T("Live.PresenterTitle");
        Width = 1280;
        Height = 720;
        MinWidth = 480;
        MinHeight = 270;
        ShowInTaskbar = true;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Brushes.White;

        try
        {
            Icon = BitmapFrame.Create(new Uri("pack://application:,,,/Assets/AppIcon.ico"));
        }
        catch
        {
            // Optional icon resource.
        }

        _image = new Image
        {
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            SnapsToDevicePixels = true,
        };
        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);

        _root = new Grid
        {
            Background = Brushes.White,
        };
        _root.Children.Add(_image);
        Content = _root;

        ContextMenu = new ContextMenu();
        ContextMenuOpening += OnContextMenuOpening;
        MouseDoubleClick += OnDoubleClick;
        KeyDown += OnPresenterKeyDown;
        SourceInitialized += OnSourceInitialized;
        Closed += (_, _) => _isClosed = true;
    }

    /// <summary>
    /// Updates the displayed board frame and matching board background color.
    /// Reuses the underlying WriteableBitmap when pixel dimensions are unchanged.
    /// </summary>
    public void UpdateFrame(InkBitmap bitmap, Color boardBg)
    {
        if (_isClosed || bitmap == null || bitmap.Width <= 0 || bitmap.Height <= 0)
            return;

        int stride = bitmap.Width * 4;
        if (bitmap.PremultipliedBgra == null || bitmap.PremultipliedBgra.Length < stride * bitmap.Height)
            return;

        if (!Dispatcher.CheckAccess())
        {
            _ = Dispatcher.BeginInvoke(() => UpdateFrame(bitmap, boardBg));
            return;
        }

        if (_isClosed)
            return;

        if (boardBg != _currentBg)
        {
            _currentBg = boardBg;
            var brush = new SolidColorBrush(boardBg);
            brush.Freeze();
            Background = brush;
            _root.Background = brush;
        }

        if (
            _frameBitmap == null
            || _frameBitmap.PixelWidth != bitmap.Width
            || _frameBitmap.PixelHeight != bitmap.Height
        )
        {
            _frameBitmap = new WriteableBitmap(
                bitmap.Width,
                bitmap.Height,
                96,
                96,
                PixelFormats.Pbgra32,
                null
            );
            _image.Source = _frameBitmap;
        }

        _frameBitmap.WritePixels(
            new Int32Rect(0, 0, bitmap.Width, bitmap.Height),
            bitmap.PremultipliedBgra,
            stride,
            0
        );
    }

    /// <summary>
    /// Moves the presenter window onto the target monitor index using the current fullscreen setting.
    /// </summary>
    public bool MoveToMonitor(int monitorIndex) => MoveToMonitor(monitorIndex, _fullscreen);

    /// <summary>
    /// Moves the presenter window onto the target monitor index in either borderless fullscreen
    /// or clean resizable windowed mode (ideal for Zoom / OBS / TikTok LIVE Studio Window Capture).
    /// </summary>
    public bool MoveToMonitor(int monitorIndex, bool fullscreen)
    {
        var monitors = GetMonitors();
        if (monitorIndex < 0 || monitorIndex >= monitors.Count)
            return false;

        _monitorIndex = monitorIndex;
        _fullscreen = fullscreen;

        WindowState = WindowState.Normal;
        if (fullscreen)
        {
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
        }
        else
        {
            WindowStyle = WindowStyle.SingleBorderWindow;
            ResizeMode = ResizeMode.CanResize;
        }

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == nint.Zero)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            _hasPendingPlacement = true;
            return true;
        }

        _hasPendingPlacement = false;
        return ApplyPlacement(hwnd, monitors[monitorIndex], fullscreen);
    }

    /// <summary>
    /// Toggles between borderless fullscreen on the current monitor and a clean resizable window.
    /// </summary>
    public void SetFullscreen(bool fullscreen)
    {
        var monitors = GetMonitors();
        if (monitors.Count == 0)
            return;
        int idx = Math.Clamp(_monitorIndex, 0, monitors.Count - 1);
        MoveToMonitor(idx, fullscreen);
    }

    /// <summary>
    /// Enumerates all active Windows display monitors via Win32 EnumDisplayMonitors + GetMonitorInfoW.
    /// </summary>
    public static IReadOnlyList<DisplayMonitorInfo> GetMonitors()
    {
        var list = new List<DisplayMonitorInfo>();
        MonitorEnumProc callback = (nint hMonitor, nint _, ref NativeRect _, nint _) =>
        {
            var info = new MonitorInfoEx { Size = (uint)Marshal.SizeOf<MonitorInfoEx>() };
            if (GetMonitorInfoW(hMonitor, ref info))
            {
                var bounds = new Rect(
                    info.Bounds.Left,
                    info.Bounds.Top,
                    Math.Max(1, info.Bounds.Right - info.Bounds.Left),
                    Math.Max(1, info.Bounds.Bottom - info.Bounds.Top)
                );
                var work = new Rect(
                    info.WorkArea.Left,
                    info.WorkArea.Top,
                    Math.Max(1, info.WorkArea.Right - info.WorkArea.Left),
                    Math.Max(1, info.WorkArea.Bottom - info.WorkArea.Top)
                );
                string device = string.IsNullOrWhiteSpace(info.DeviceName)
                    ? $"DISPLAY{list.Count + 1}"
                    : info.DeviceName.TrimStart('\\', '.');
                list.Add(
                    new DisplayMonitorInfo(
                        list.Count,
                        device,
                        (info.Flags & MonitorInfoPrimary) != 0,
                        bounds,
                        work
                    )
                );
            }
            return true;
        };

        try
        {
            EnumDisplayMonitors(nint.Zero, nint.Zero, callback, nint.Zero);
        }
        catch
        {
            // Fallback handled below.
        }

        if (list.Count == 0)
        {
            var fallback = new Rect(0, 0, SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight);
            list.Add(new DisplayMonitorInfo(0, "DISPLAY1", true, fallback, SystemParameters.WorkArea));
        }

        return list;
    }

    /// <summary>
    /// Returns the index in <see cref="GetMonitors"/> of the monitor currently hosting <paramref name="window"/>.
    /// </summary>
    public static int GetMonitorIndexForWindow(Window? window)
    {
        var monitors = GetMonitors();
        if (window == null || monitors.Count <= 1)
            return 0;

        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == nint.Zero)
                return 0;
            var hMon = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
            if (hMon == nint.Zero)
                return 0;

            var info = new MonitorInfoEx { Size = (uint)Marshal.SizeOf<MonitorInfoEx>() };
            if (!GetMonitorInfoW(hMon, ref info))
                return 0;

            for (int i = 0; i < monitors.Count; i++)
            {
                var b = monitors[i].BoundsPixels;
                if (
                    (int)b.Left == info.Bounds.Left
                    && (int)b.Top == info.Bounds.Top
                    && (int)b.Width == info.Bounds.Right - info.Bounds.Left
                    && (int)b.Height == info.Bounds.Bottom - info.Bounds.Top
                )
                    return i;
            }
        }
        catch
        {
            // Fall back to primary monitor.
        }
        return 0;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        if (!_hasPendingPlacement)
            return;
        _hasPendingPlacement = false;
        var monitors = GetMonitors();
        if (monitors.Count == 0)
            return;
        int idx = Math.Clamp(_monitorIndex, 0, monitors.Count - 1);
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != nint.Zero)
            ApplyPlacement(hwnd, monitors[idx], _fullscreen);
    }

    private static bool ApplyPlacement(nint hwnd, DisplayMonitorInfo monitor, bool fullscreen)
    {
        int x, y, w, h;
        if (fullscreen)
        {
            x = (int)Math.Round(monitor.BoundsPixels.Left);
            y = (int)Math.Round(monitor.BoundsPixels.Top);
            w = Math.Max(320, (int)Math.Round(monitor.BoundsPixels.Width));
            h = Math.Max(240, (int)Math.Round(monitor.BoundsPixels.Height));
        }
        else
        {
            var work = monitor.WorkAreaPixels;
            w = Math.Clamp((int)Math.Round(work.Width * 0.78), 640, 1280);
            h = Math.Clamp((int)Math.Round(work.Height * 0.78), 360, 720);
            w = Math.Min(w, Math.Max(480, (int)Math.Round(work.Width - 40)));
            h = Math.Min(h, Math.Max(270, (int)Math.Round(work.Height - 40)));
            x = (int)Math.Round(work.Left + (work.Width - w) / 2.0);
            y = (int)Math.Round(work.Top + (work.Height - h) / 2.0);
        }

        return SetWindowPos(hwnd, nint.Zero, x, y, w, h, SwpNoZOrder | SwpNoActivate | SwpFrameChanged);
    }

    private void OnDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left)
            return;
        SetFullscreen(!_fullscreen);
        e.Handled = true;
    }

    private void OnPresenterKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F11)
        {
            SetFullscreen(!_fullscreen);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && _fullscreen)
        {
            SetFullscreen(false);
            e.Handled = true;
        }
    }

    private void OnContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (ContextMenu is not { } menu)
            return;
        menu.Items.Clear();

        var toggleFs = new MenuItem
        {
            Header = _fullscreen
                ? Loc.T("Live.PresenterWindowed")
                : Loc.T("Live.PresenterFullscreen"),
        };
        toggleFs.Click += (_, _) => SetFullscreen(!_fullscreen);
        menu.Items.Add(toggleFs);

        var monitors = GetMonitors();
        if (monitors.Count > 1)
        {
            menu.Items.Add(new Separator());
            foreach (var mon in monitors)
            {
                int targetIndex = mon.Index;
                string label = Loc.F("Live.PresenterMonitor", mon.Index + 1);
                if (mon.IsPrimary)
                    label += $" ({Loc.T("Live.PresenterPrimary")})";
                var item = new MenuItem
                {
                    Header = label,
                    IsCheckable = true,
                    IsChecked = mon.Index == _monitorIndex,
                };
                item.Click += (_, _) => MoveToMonitor(targetIndex, _fullscreen);
                menu.Items.Add(item);
            }
        }

        menu.Items.Add(new Separator());
        var closeItem = new MenuItem { Header = Loc.T("Common.Close") };
        closeItem.Click += (_, _) => Close();
        menu.Items.Add(closeItem);
    }

    private delegate bool MonitorEnumProc(
        nint hMonitor,
        nint hdcMonitor,
        ref NativeRect lprcMonitor,
        nint dwData
    );

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfoEx
    {
        public uint Size;
        public NativeRect Bounds;
        public NativeRect WorkArea;
        public uint Flags;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string DeviceName;
    }

    [DllImport("user32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayMonitors(
        nint hdc,
        nint lprcClip,
        MonitorEnumProc lpfnEnum,
        nint dwData
    );

    [DllImport("user32", CharSet = CharSet.Unicode, EntryPoint = "GetMonitorInfoW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfoW(nint hMonitor, ref MonitorInfoEx lpmi);

    [DllImport("user32")]
    private static extern nint MonitorFromWindow(nint hwnd, uint dwFlags);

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
