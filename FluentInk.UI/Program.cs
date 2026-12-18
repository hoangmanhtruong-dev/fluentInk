using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using FluentInk.UI.Services;
using Windows.UI.Xaml.Hosting;
using WinRT;

namespace FluentInk.UI;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        long startTick = Stopwatch.GetTimestamp();
        string? startupFile = args.Length > 0 && !string.IsNullOrWhiteSpace(args[0]) && File.Exists(args[0])
            ? Path.GetFullPath(args[0])
            : null;
        var app = new Application();
        bool headless = Environment.GetEnvironmentVariable("FLUENTINK_DATA_DIR") != null;
        if (!headless)
            ErrorDiagnostics.WriteLifecycleEvent($"App.Start args={args.Length}");

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex)
            {
                ErrorDiagnostics.WriteCrashLog(ex, "AppDomain.UnhandledException");
                ErrorDiagnostics.WriteLifecycleEvent($"AppDomain.UnhandledException: {ex.GetType().Name}: {ex.Message}");
            }
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            ErrorDiagnostics.WriteCrashLog(e.Exception, "TaskScheduler.UnobservedTaskException");
            e.SetObserved();
        };
        if (!headless)
        {
            AppDomain.CurrentDomain.ProcessExit += (_, _) =>
            {
                double upSec = Stopwatch.GetElapsedTime(startTick).TotalSeconds;
                long memMb = Environment.WorkingSet / (1024 * 1024);
                ErrorDiagnostics.WriteLifecycleEvent($"ProcessExit uptime={upSec:F1}s mem={memMb}MB");
            };
        }

        var window = new Window
        {
            Title = "FluentInk",
            Width = 1060,
            Height = 720,
            MinWidth = 520,
            MinHeight = 360,
            AllowDrop = true,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
        };
        try
        {
            window.Icon = BitmapFrame.Create(new Uri("pack://application:,,,/Assets/AppIcon.ico"));
        }
        catch { }

        app.DispatcherUnhandledException += (_, e) =>
        {
            var friendly = ErrorDiagnostics.Classify(e.Exception, "DispatcherUnhandledException");
            if (headless)
                return;
            bool keepGoing = CrashWindow.ShowDialog(friendly, canContinue: true, window.IsLoaded ? window : null);
            e.Handled = keepGoing;
            if (!keepGoing)
                app.Shutdown(1);
        };
        window.WindowStyle = WindowStyle.None;
        System.Windows.Shell.WindowChrome.SetWindowChrome(
            window,
            new System.Windows.Shell.WindowChrome
            {
                CaptionHeight = 0,
                GlassFrameThickness = new Thickness(0),
                ResizeBorderThickness = new Thickness(5),
                CornerRadius = new CornerRadius(0),
                UseAeroCaptionButtons = false,
            }
        );
        var host = new WorkspaceHost(startupFile);
        window.PreviewDragOver += (_, e) =>
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                e.Effects = DragDropEffects.Copy;
                host.SetDropOverlayVisible(true);
            }
            else
            {
                e.Effects = DragDropEffects.None;
                host.SetDropOverlayVisible(false);
            }
            e.Handled = true;
        };
        window.PreviewDragLeave += (_, _) => host.SetDropOverlayVisible(false);
        window.PreviewDrop += (_, e) =>
        {
            host.SetDropOverlayVisible(false);
            if (e.Data.GetDataPresent(DataFormats.FileDrop)
                && e.Data.GetData(DataFormats.FileDrop) is string[] files
                && files.Length > 0)
            {
                host.HandleDroppedFiles(files);
                e.Handled = true;
            }
        };
        window.SourceInitialized += (_, _) =>
        {
            if (headless)
                return;
            var hwnd = new WindowInteropHelper(window).Handle;
            HwndSource.FromHwnd(hwnd)?.AddHook((IntPtr _, int msg, IntPtr wParam, IntPtr _, ref bool _) =>
            {
                if (msg == 0x0010)
                    ErrorDiagnostics.WriteLifecycleEvent("WndProc WM_CLOSE");
                else if (msg == 0x0112 && (wParam.ToInt64() & 0xFFF0) == 0xF060)
                    ErrorDiagnostics.WriteLifecycleEvent("WndProc WM_SYSCOMMAND SC_CLOSE");
                else if (msg == 0x0011)
                    ErrorDiagnostics.WriteLifecycleEvent("WndProc WM_QUERYENDSESSION");
                else if (msg == 0x0016)
                    ErrorDiagnostics.WriteLifecycleEvent($"WndProc WM_ENDSESSION ending={wParam != IntPtr.Zero}");
                else if (msg == 0x0218)
                    ErrorDiagnostics.WriteLifecycleEvent($"WndProc WM_POWERBROADCAST wParam=0x{wParam.ToInt64():X}");
                return IntPtr.Zero;
            });
        };
        window.Closed += (_, _) =>
        {
            if (!headless)
                ErrorDiagnostics.WriteLifecycleEvent($"Window.Closed uptime={Stopwatch.GetElapsedTime(startTick).TotalSeconds:F1}s");
        };
        app.SessionEnding += (_, e) =>
        {
            if (!headless)
                ErrorDiagnostics.WriteLifecycleEvent($"App.SessionEnding reason={e.ReasonSessionEnding}");
        };
        app.Exit += (_, e) =>
        {
            if (!headless)
                ErrorDiagnostics.WriteLifecycleEvent($"App.Exit code={e.ApplicationExitCode} uptime={Stopwatch.GetElapsedTime(startTick).TotalSeconds:F1}s");
        };
        window.Content = host;
        app.Run(window);
    }
}

[
    ComImport,
    Guid("3cbcf1bf-2f76-4e9c-96ab-e84b37972554"),
    InterfaceType(ComInterfaceType.InterfaceIsIUnknown)
]
internal interface IDesktopWindowXamlSourceNative
{
    void AttachToWindow(nint parent);
    nint GetWindowHandle();
}

internal sealed class WorkspaceHost(string? startupFile) : HwndHost
{
    public WorkspaceHost() : this(null) { }
    private WindowsXamlManager? _manager;
    private DesktopWindowXamlSource? _source;
    private Workspace? _workspace;

    private bool _uwpExceptionHooked;

    protected override HandleRef BuildWindowCore(HandleRef parent)
    {
        _manager = WindowsXamlManager.InitializeForCurrentThread();
        if (!_uwpExceptionHooked)
        {
            _uwpExceptionHooked = true;
            try
            {
                if (Windows.UI.Xaml.Application.Current is { } uwpApp)
                {
                    uwpApp.UnhandledException += (_, e) =>
                    {
                        ErrorDiagnostics.WriteCrashLog(e.Exception, $"UwpXaml.UnhandledException: {e.Message}");
                        ErrorDiagnostics.WriteLifecycleEvent($"UwpXaml.UnhandledException: {e.Exception?.GetType().Name}: {e.Message}");
                    };
                }
            }
            catch { }
        }
        _source = new DesktopWindowXamlSource();
        var native = _source.As<IDesktopWindowXamlSourceNative>();
        native.AttachToWindow(parent.Handle);
        _workspace = new Workspace(Window.GetWindow(this), startupFile);
        _source.Content = _workspace.View;
        return new HandleRef(this, native.GetWindowHandle());
    }

    public void SetDropOverlayVisible(bool visible) => _workspace?.SetDropOverlayVisible(visible);

    public void HandleDroppedFiles(string[] files) => _workspace?.HandleDroppedFiles(files);

    protected override void DestroyWindowCore(HandleRef hwnd)
    {
        _workspace?.Dispose();
        _workspace = null;
        _source?.Dispose();
        _source = null;
        _manager?.Dispose();
        _manager = null;
    }
}
