using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace FluentInk.UI;

internal sealed class FullscreenWindow
{
    private readonly Window _window;
    private readonly nint _handle;
    private readonly ResizeMode _resizeMode;
    private Placement _placement;

    public FullscreenWindow(Window window)
    {
        _window = window;
        _handle = new WindowInteropHelper(window).Handle;
        _resizeMode = window.ResizeMode;
        _placement.Length = (uint)Marshal.SizeOf<Placement>();
        var monitor = new MonitorInfo { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
        if (
            !GetWindowPlacement(_handle, ref _placement)
            || !GetMonitorInfo(MonitorFromWindow(_handle, 2), ref monitor)
        )
            throw new Win32Exception();

        window.WindowState = WindowState.Normal;
        window.ResizeMode = ResizeMode.NoResize;
        var bounds = monitor.Bounds;
        if (
            !SetWindowPos(
                _handle,
                0,
                bounds.Left,
                bounds.Top,
                bounds.Right - bounds.Left,
                bounds.Bottom - bounds.Top,
                0x0210
            )
        )
        {
            var error = new Win32Exception();
            Restore();
            throw error;
        }
    }

    public void Restore()
    {
        _window.ResizeMode = _resizeMode;
        SetWindowPlacement(_handle, ref _placement);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left,
            Top,
            Right,
            Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X,
            Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Placement
    {
        public uint Length,
            Flags,
            ShowCommand;
        public NativePoint Minimum,
            Maximum;
        public NativeRect Normal;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public uint Size;
        public NativeRect Bounds,
            WorkArea;
        public uint Flags;
    }

    [DllImport("user32", SetLastError = true)]
    private static extern bool GetWindowPlacement(nint window, ref Placement placement);

    [DllImport("user32", SetLastError = true)]
    private static extern bool SetWindowPlacement(nint window, ref Placement placement);

    [DllImport("user32")]
    private static extern nint MonitorFromWindow(nint window, uint flags);

    [DllImport("user32", SetLastError = true)]
    private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);

    [DllImport("user32", SetLastError = true)]
    private static extern bool SetWindowPos(
        nint window,
        nint after,
        int x,
        int y,
        int width,
        int height,
        uint flags
    );
}
