using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace FluentInk.UI.Services;

/// <summary>
/// Win32 wrapper for SetWindowDisplayAffinity to exclude sensitive windows from
/// screen capture / livestream capture (Zoom, OBS, Teams, TikTok LIVE Studio).
/// Note: WDA_EXCLUDEFROMCAPTURE requires Windows 10 version 2004 (build 19041) or later
/// and protects software screen capture only (cannot prevent physical camera photos).
/// </summary>
public static class DisplayCaptureGuard
{
    public const uint WDA_NONE = 0x00000000;
    public const uint WDA_EXCLUDEFROMCAPTURE = 0x00000011;

    private static readonly ConditionalWeakTable<Window, EventHandler> PendingHandlers = new();

    public static bool IsSupported => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041);

    /// <summary>
    /// Excludes or re-includes a WPF Window from OS screen capture.
    /// If the window's HWND has not been created yet, applies the affinity automatically
    /// on <see cref="Window.SourceInitialized"/>. Never throws.
    /// </summary>
    public static bool SetExcludedFromCapture(Window? window, bool exclude)
    {
        if (window == null || !IsSupported)
            return false;

        try
        {
            var handle = new WindowInteropHelper(window).Handle;
            if (handle != nint.Zero)
            {
                DetachPendingHandler(window);
                return SetExcludedFromCapture(handle, exclude);
            }

            DetachPendingHandler(window);
            EventHandler? handler = null;
            handler = (sender, _) =>
            {
                if (sender is Window w)
                {
                    if (handler != null)
                        w.SourceInitialized -= handler;
                    PendingHandlers.Remove(w);
                    try
                    {
                        var hwnd = new WindowInteropHelper(w).Handle;
                        if (hwnd != nint.Zero)
                            SetExcludedFromCapture(hwnd, exclude);
                    }
                    catch
                    {
                        // Never throw from capture guard.
                    }
                }
            };
            PendingHandlers.Add(window, handler);
            window.SourceInitialized += handler;
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Directly applies <c>SetWindowDisplayAffinity</c> to an existing Win32 HWND.
    /// Never throws.
    /// </summary>
    public static bool SetExcludedFromCapture(nint hwnd, bool exclude)
    {
        if (hwnd == nint.Zero || !IsSupported)
            return false;

        try
        {
            return SetWindowDisplayAffinity(hwnd, exclude ? WDA_EXCLUDEFROMCAPTURE : WDA_NONE);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Queries the current display affinity of an existing Win32 HWND. Never throws.
    /// </summary>
    public static bool TryGetDisplayAffinity(nint hwnd, out uint affinity)
    {
        affinity = WDA_NONE;
        if (hwnd == nint.Zero || !IsSupported)
            return false;

        try
        {
            return GetWindowDisplayAffinity(hwnd, out affinity);
        }
        catch
        {
            return false;
        }
    }

    private static void DetachPendingHandler(Window window)
    {
        if (PendingHandlers.TryGetValue(window, out var existing))
        {
            window.SourceInitialized -= existing;
            PendingHandlers.Remove(window);
        }
    }

    [DllImport("user32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowDisplayAffinity(nint hwnd, uint dwAffinity);

    [DllImport("user32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowDisplayAffinity(nint hwnd, out uint pdwAffinity);
}
