using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Windows.UI.Xaml.Hosting;
using WinRT;

namespace FluentInk.UI;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        var app = new Application();
        var window = new Window
        {
            Title = "FluentInk",
            Width = 1060,
            Height = 720,
            MinWidth = 520,
            MinHeight = 360,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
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
        window.Content = new WorkspaceHost();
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

internal sealed class WorkspaceHost : HwndHost
{
    private WindowsXamlManager? _manager;
    private DesktopWindowXamlSource? _source;
    private Workspace? _workspace;

    protected override HandleRef BuildWindowCore(HandleRef parent)
    {
        _manager = WindowsXamlManager.InitializeForCurrentThread();
        _source = new DesktopWindowXamlSource();
        var native = _source.As<IDesktopWindowXamlSourceNative>();
        native.AttachToWindow(parent.Handle);
        _workspace = new Workspace(Window.GetWindow(this));
        _source.Content = _workspace.View;
        return new HandleRef(this, native.GetWindowHandle());
    }

    protected override void DestroyWindowCore(HandleRef hwnd)
    {
        _workspace?.Dispose();
        _source?.Dispose();
        _manager?.Dispose();
    }
}
