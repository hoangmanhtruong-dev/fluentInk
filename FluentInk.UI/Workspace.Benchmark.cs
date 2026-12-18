using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using RBush;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.Input.Inking;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace FluentInk.UI;

internal sealed partial class Workspace
{
    private Border? _hud;
    private TextBlock? _metrics;
    private long _sampleStart;
    private TimeSpan _lastFrame;
    private int _frameCount;
    private long _lastStrokeSubmissions;

    private void ToggleHud()
    {
        if (_hud != null)
        {
            StopHud();
            return;
        }
        _metrics = new TextBlock
        {
            FontFamily = new FontFamily("Consolas"),
            Margin = new Thickness(5),
            Text = "Đang đo…",
        };
        var panel = new StackPanel();
        panel.Children.Add(_metrics);
        panel.Children.Add(Button("Benchmark 50k Strokes", null, GenerateBenchmark));
        _hud = Dock(
            panel,
            HorizontalAlignment.Left,
            VerticalAlignment.Top,
            new Thickness(12, 94, 0, 0)
        );
        View.Children.Add(_hud);
        _sampleStart = Stopwatch.GetTimestamp();
        _frameCount = 0;
        _lastStrokeSubmissions = _tiles.StrokeSubmissions;
        CompositionTarget.Rendering += HudFrame;
    }

    private void StopHud()
    {
        CompositionTarget.Rendering -= HudFrame;
        if (_hud != null)
            View.Children.Remove(_hud);
        _hud = null;
        _metrics = null;
    }

    private void HudFrame(object? sender, object args)
    {
        var time = ((RenderingEventArgs)args).RenderingTime;
        if (time == _lastFrame)
            return;
        _lastFrame = time;
        _frameCount++;
        double seconds = Stopwatch.GetElapsedTime(_sampleStart).TotalSeconds;
        if (seconds < 1)
            return;
        var top = World(new Point(0, 0));
        var bottom = World(new Point(_field.ActualWidth, _field.ActualHeight));
        var page = CurrentPageSize;
        var viewport = new Envelope(
            page.HasValue ? Math.Max(0, top.X) : top.X,
            page.HasValue ? Math.Max(0, top.Y) : top.Y,
            page.HasValue ? Math.Min(page.Value.Width, bottom.X) : bottom.X,
            page.HasValue ? Math.Min(page.Value.Height, bottom.Y) : bottom.Y
        );
        int visible = _document.Query(viewport).Count;
        var ram = ResidentMemory.PrivateMiB();
        long submissions = _tiles.StrokeSubmissions;
        _metrics!.Text =
            $"{_frameCount / seconds:F1} FPS   {ram:F1} MiB private\nHiện {visible:N0}   Cull {_document.VisibleCount - visible:N0}\nRender {(submissions - _lastStrokeSubmissions) / seconds:N0} lượt nét/s\nTile {_tiles.Cached} / {TileLayer.Capacity}";
        _lastStrokeSubmissions = submissions;
        _sampleStart = Stopwatch.GetTimestamp();
        _frameCount = 0;
    }

    private async void GenerateBenchmark()
    {
        if (!CanEdit || InPdf)
            return;
        await Run(async () =>
        {
            var strokes = new List<InkStroke>(50000);
            var builder = new InkStrokeBuilder();
            builder.SetDefaultDrawingAttributes(
                new()
                {
                    Color = IsDarkBoard ? Colors.White : Palette[0],
                    Size = new Size(2, 2),
                }
            );
            // Start near this viewport. One undo removes the entire benchmark batch.
            var start = World(new Point(20, 110));
            for (int i = 0; i < 50000; i++)
            {
                int col = i % 250,
                    row = i / 250;
                double x = start.X + col * 34,
                    y = start.Y + row * 25;
                InkPoint[] points =
                [
                    new(new(x, y + 5), .25f),
                    new(new(x + 5, y), .6f),
                    new(new(x + 10, y + 7 + i % 3), .9f),
                    new(new(x + 17, y + 2), .45f),
                ];
                strokes.Add(builder.CreateStrokeFromInkPoints(points, Matrix3x2.Identity));
                if ((i + 1) % 500 == 0)
                    await System.Windows.Threading.Dispatcher.Yield(
                        System.Windows.Threading.DispatcherPriority.Background
                    );
            }
            _a4 = false;
            _pageFormat = FluentInk.Core.PageFormat.Infinite;
            _document.Add(strokes);
            Refresh();
        });
    }
}

internal static class ResidentMemory
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Memory
    {
        public uint Size,
            Faults;
        public nuint PeakWS,
            WorkingSet,
            PeakPaged,
            Paged,
            PeakNonpaged,
            Nonpaged,
            Pagefile,
            PeakPagefile,
            PrivateBytes,
            PrivateWS;
        public ulong SharedCommit;
    }

    [DllImport("psapi")]
    private static extern bool GetProcessMemoryInfo(nint process, ref Memory data, uint size);

    [DllImport("psapi")]
    private static extern bool QueryWorkingSet(nint process, nint buffer, int size);

    internal static double PrivateMiB()
    {
        using var process = Process.GetCurrentProcess();
        var data = new Memory { Size = (uint)Marshal.SizeOf<Memory>() };
        if (GetProcessMemoryInfo(process.Handle, ref data, data.Size) && data.PrivateWS > 0)
            return (double)data.PrivateWS / 1048576;
        int page = Environment.SystemPageSize;
        int size = checked((int)((process.WorkingSet64 / page + 4096) * IntPtr.Size));
        // Older Windows builds have the original PSAPI working-set page table.
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            if (!QueryWorkingSet(process.Handle, buffer, size))
                return double.NaN;
            long count = Marshal.ReadIntPtr(buffer).ToInt64(),
                exclusive = 0;
            for (int i = 1; i <= count; i++)
                if ((Marshal.ReadIntPtr(buffer, i * IntPtr.Size).ToInt64() & 0x100) == 0)
                    exclusive++;
            return exclusive * page / 1048576.0;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }
}
