using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using FluentInk.InkEngine;
using FluentInk.PdfEngine;
using Windows.Foundation;
using Windows.UI.Input.Inking;
using W = System.Windows;

internal static partial class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        if (args is ["--pen" or "--png"])
        {
            string mode = args[0][2..];
            var root = Path.Combine(
                Path.GetTempPath(),
                "FluentInk-" + mode + "-" + Guid.NewGuid().ToString("N")
            );
            Directory.CreateDirectory(root);
            using var test = Launch(mode, root);
            test.WaitForExit(30_000);
            if (!test.HasExited)
            {
                test.Kill();
                throw new TimeoutException($"{mode} test did not finish.");
            }
            Check(test.ExitCode == 0, $"{mode} tests");
            return;
        }
        if (args.Length == 0)
        {
            Verify().GetAwaiter().GetResult();
            return;
        }
        RunWorkspace(args[0], args[1], args.Length > 2 ? int.Parse(args[2]) : 0);
    }

    private static async Task Verify()
    {
        foreach (bool corrupt in new[] { false, true })
        {
            string root = Path.Combine(
                Path.GetTempPath(),
                "FluentInk-Recovery-" + Guid.NewGuid().ToString("N")
            );
            Directory.CreateDirectory(root);
            using (var writer = Launch("writer", root))
            {
                try
                {
                    await Until(() => File.Exists(Path.Combine(root, "ready")), writer);
                    writer.Kill();
                    await writer.WaitForExitAsync();
                }
                finally
                {
                    if (!writer.HasExited)
                        writer.Kill();
                }
            }
            if (corrupt)
                foreach (
                    var file in Directory.EnumerateFiles(
                        root,
                        "*.fink",
                        SearchOption.AllDirectories
                    )
                )
                    File.WriteAllText(file, "interrupted checkpoint");
            using var reader = Launch("reader", root, corrupt ? 2 : 5);
            var prompts = new HashSet<nint>();
            try
            {
                await Until(
                    () =>
                    {
                        EnumWindows(
                            (hwnd, _) =>
                            {
                                GetWindowThreadProcessId(hwnd, out var process);
                                var title = new StringBuilder(100);
                                if (
                                    process != (uint)reader.Id
                                    || GetWindowText(hwnd, title, title.Capacity) == 0
                                )
                                    return true;
                                if (title.ToString() != "Khôi phục FluentInk")
                                    return true;
                                nint button = GetDlgItem(hwnd, 6); // Yes for unclean recovery
                                int command = button == 0 ? 1 : 6; // OK for backup confirmation
                                if (command == 1)
                                {
                                    button = GetDlgItem(hwnd, 1);
                                    if (button == 0)
                                    {
                                        command = 2;
                                        button = GetDlgItem(hwnd, command);
                                    }
                                }
                                if (command == 6)
                                    prompts.Add(hwnd);
                                if (button != 0)
                                    PostMessage(hwnd, 0x111, command, button);
                                return true;
                            },
                            0
                        );
                        return File.Exists(Path.Combine(root, "verified"));
                    },
                    reader
                );
                Check(prompts.Count == 2, "Both unclean documents asked before opening");
                await reader.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(20));
                Check(reader.ExitCode == 0, "Recovery process exited normally");
                Console.WriteLine(
                    corrupt
                        ? "PASS corrupt primaries: recovered two strokes from each older checkpoint"
                        : "PASS actual process kill: recovered five checkpointed strokes per document, excluded the sixth"
                );
            }
            finally
            {
                if (!reader.HasExited)
                    reader.Kill();
            }
        }
    }

    private static Process Launch(string mode, string root, int expected = 0)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
        if (
            Path.GetFileNameWithoutExtension(start.FileName)
                .Equals("dotnet", StringComparison.OrdinalIgnoreCase)
        )
            start.ArgumentList.Add(typeof(Program).Assembly.Location);
        start.ArgumentList.Add(mode);
        start.ArgumentList.Add(root);
        start.ArgumentList.Add(expected.ToString());
        start.Environment["FLUENTINK_DATA_DIR"] = root;
        return Process.Start(start)!;
    }

    private static async Task Until(Func<bool> ready, Process? child = null)
    {
        for (int i = 0; i < 1000; i++)
        {
            if (ready())
                return;
            if (child is { HasExited: true })
                throw new InvalidOperationException($"Test process exited early: {child.ExitCode}");
            await Task.Delay(30);
        }
        throw new TimeoutException("Timed out waiting for checkpoint or recovery.");
    }

    private static void RunWorkspace(string mode, string root, int expected)
    {
        const BindingFlags fields = BindingFlags.NonPublic | BindingFlags.Instance;
        var hostType = Assembly.Load("FluentInk.UI").GetType("FluentInk.UI.WorkspaceHost")!;
        var host = (W.Interop.HwndHost)Activator.CreateInstance(hostType)!;
        var window = new W.Window
        {
            Content = host,
            Width = 1000,
            Height = 700,
            Left = -1600,
            Top = 30,
            ShowActivated = false,
            ShowInTaskbar = false,
        };
        window.Loaded += async (_, _) =>
        {
            try
            {
                await Task.Delay(450); // Allow the XAML Island's Loaded event to start the recovery operation.
                var workspace = hostType.GetField("_workspace", fields)!.GetValue(host)!;
                var type = workspace.GetType();
                object? Field(string name) => type.GetField(name, fields)!.GetValue(workspace);
                Task Invoke(string name, params object[] arguments) =>
                    (Task)type.GetMethod(name, fields)!.Invoke(workspace, arguments)!;
                await Until(() => Field("_busy") is false);
                var ink = (InkDocument)Field("_document")!;
                if (mode == "png")
                {
                    type.GetField("_a4", fields)!.SetValue(workspace, true);
                    var red = Line(40, 65, 100, Windows.UI.Colors.Red);
                    var marker = Line(110, 140, 160, Windows.UI.Colors.RoyalBlue, true);
                    ink.Add([red, marker]);
                    var full = Path.Combine(root, "page.png");
                    await Invoke("WritePng", full, false, false, 1d);
                    var page = ReadPng(full);
                    Check(
                        page.Width == 794 && page.Height == 1123,
                        "A4 PNG uses 96 DIP/in at scale 1"
                    );
                    Check(Pixel(page, 0, 0) == (255, 255, 255, 255), "White page is opaque");
                    Check(Pixel(page, 72, 65) == (255, 0, 0, 255), "Direct2D retains pen color");
                    var mark = Pixel(page, 135, 140);
                    Check(
                        mark.B > mark.R && mark.R > 20 && mark.A == 255,
                        "Highlight blends over white"
                    );

                    var selected = (System.Collections.IList)Field("_selected")!;
                    selected.Add(ink.All.Last());
                    var crop = Path.Combine(root, "selection.png");
                    await Invoke("WritePng", crop, true, true, 1d);
                    var selection = ReadPng(crop);
                    Check(
                        selection.Width >= 50 && selection.Width < 70 && selection.Height < 20,
                        "Lasso export is cropped"
                    );
                    Check(Pixel(selection, 0, 0).A == 0, "Crop is transparent outside ink");
                    Check(
                        Pixel(selection, selection.Width / 2, selection.Height / 2).A
                            is >= 145
                                and <= 160,
                        "Highlighter keeps 60 percent alpha in transparent export"
                    );

                    var inputPdf = Path.Combine(root, "png-source.pdf");
                    PdfExport.SaveCanvas(
                        inputPdf,
                        [
                            new(
                                "Source",
                                new Rect(0, 0, 400, 225),
                                [Line(40, 50, 90, Windows.UI.Colors.Red)]
                            ),
                        ]
                    );
                    await Invoke("OpenPdf", inputPdf);
                    ((InkDocument)Field("_document")!).Add([
                        Line(200, 90, 260, Windows.UI.Colors.Blue),
                    ]);
                    var pdfPng = Path.Combine(root, "pdf.png");
                    await Invoke("WritePng", pdfPng, false, true, 1d);
                    var annotated = ReadPng(pdfPng);
                    Check(
                        annotated.Width == 960 && annotated.Height == 540,
                        "Export keeps PDF dimensions"
                    );
                    Check(Pixel(annotated, 140, 120).R >= 240, "PNG includes original PDF content");
                    Check(Pixel(annotated, 220, 90) == (0, 0, 255, 255), "PNG includes PDF ink");
                    Check(Pixel(annotated, 0, 0).A == 0, "PDF PNG has transparent unpainted area");
                    window.Close();
                    return;
                }
                if (mode == "pen")
                {
                    object? Call(string name, params object[] values) =>
                        type.GetMethod(name, fields)!.Invoke(workspace, values);
                    bool Requested(bool pen, bool barrel, bool inverted, bool eraser) =>
                        (bool)
                            type.GetMethod(
                                        "WantsPenErase",
                                        fields,
                                        null,
                                        [typeof(bool), typeof(bool), typeof(bool), typeof(bool)],
                                        null
                                    )!
                                .Invoke(workspace, [pen, barrel, inverted, eraser])!;

                    Check(
                        !Requested(true, false, false, false)
                            && !Requested(false, true, true, true),
                        "Plain pen and non-pen reports preserve their behavior"
                    );
                    Check(
                        Requested(true, true, false, false)
                            && Requested(true, false, true, false)
                            && Requested(true, false, false, true),
                        "Barrel, inversion and eraser flags invoke temporary erasing"
                    );
                    Call("SetPenButtonsEnabled", false);
                    Call("LoadPenSettings");
                    Check(
                        !Requested(true, true, true, true)
                            && File.Exists(Path.Combine(root, "pen-buttons.disabled")),
                        "Persisted opt-out ignores all special pen flags"
                    );
                    Call("SetPenButtonsEnabled", true);

                    void Exercise(InkDocument document, string surface)
                    {
                        var tool = Field("_tool");
                        document.Add(Strokes(1, 0));
                        document.Add(Strokes(1, 60));
                        var screenStart = (Point)Call("Screen", new Point(24, 28))!;
                        var screenEnd = (Point)Call("Screen", new Point(84, 28))!;
                        Check(
                            (bool)Call("BeginPenErase", 41u, screenStart)!,
                            surface + " begins a temporary gesture"
                        );
                        _ = Call("EraseWithPen", screenEnd);
                        Check(
                            (bool)Call("EndPenErase", 41u, screenEnd)!,
                            surface + " releases the gesture"
                        );
                        Check(
                            document.Count == 0 && Equals(tool, Field("_tool")),
                            surface + " erased both strokes and kept the tool"
                        );
                        document.Undo();
                        Check(
                            document.Count == 2,
                            surface + " restores both strokes with one Undo"
                        );
                        document.Redo();
                        Check(
                            document.Count == 0,
                            surface + " reapplies the whole gesture with one Redo"
                        );
                    }

                    Exercise(ink, "Canvas");
                    var penPdf = Path.Combine(root, "pen.pdf");
                    PdfExport.SaveCanvas(penPdf, [new("Test page", new Rect(0, 0, 400, 225), [])]);
                    await Invoke("OpenPdf", penPdf);
                    Exercise((InkDocument)Field("_document")!, "PDF");
                    window.Close();
                    return;
                }
                if (mode == "reader")
                {
                    var notebook = Field("_notebook")!;
                    var savedInk = (InkDocument)
                        notebook.GetType().GetProperty("Ink")!.GetValue(notebook)!;
                    Check(
                        savedInk.Count == expected && ink.Count == expected,
                        "Workspace restored both ink counts"
                    );
                    Check(
                        ink.All.Max(item => item.Envelope.MaxX) < 130,
                        "An uncheckpointed stroke was never restored"
                    );
                    File.WriteAllText(Path.Combine(root, "verified"), "");
                    window.Close();
                    return;
                }

                ink.Add(Strokes(2, 0));
                string notebookPath = await WaitForPrimary(root);
                ink.Add(Strokes(3, 30));
                await Until(() => File.Exists(notebookPath + ".previous"));
                var pdf = Path.Combine(root, "source.pdf");
                PdfExport.SaveCanvas(pdf, [new("Test page", new Rect(0, 0, 400, 225), [])]);
                await Invoke("OpenPdf", pdf);
                var marks = (InkDocument)Field("_document")!;
                marks.Add(Strokes(2, 0));
                string pdfPath = await WaitForPrimary(Path.Combine(root, "Pdf"));
                marks.Add(Strokes(3, 30));
                await Until(() =>
                    File.Exists(notebookPath + ".previous") && File.Exists(pdfPath + ".previous")
                );
                Check(
                    (await FinkFile.ReadAsync(notebookPath)).Strokes.Count == 5,
                    "Latest notebook checkpoint"
                );
                var (asset, content) = await PdfProjectFile.OpenAsync(pdfPath);
                using (asset)
                    Check(content.Pages[0].Strokes.Count == 5, "Latest PDF checkpoint");
                // The writer never exits cleanly. The marker is written in the same UI turn as the last edit.
                ink.Add(Strokes(1, 400));
                marks.Add(Strokes(1, 400));
                File.WriteAllText(Path.Combine(root, "ready"), "");
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
                Environment.Exit(1);
            }
        };
        new W.Application().Run(window);
    }

    private static async Task<string> WaitForPrimary(string folder)
    {
        string? file = null;
        await Until(() =>
            Directory.Exists(folder)
            && (file = Directory.EnumerateFiles(folder, "*.fink").SingleOrDefault()) != null
        );
        return file!;
    }

    private static InkStroke[] Strokes(int count, int offset)
    {
        var builder = new InkStrokeBuilder();
        return Enumerable
            .Range(0, count)
            .Select(i =>
                builder.CreateStroke([
                    new Point(20 + offset + 5 * i, 20),
                    new Point(30 + offset + 5 * i, 40),
                ])
            )
            .ToArray();
    }

    private static InkStroke Line(
        int x1,
        int y,
        int x2,
        Windows.UI.Color color,
        bool highlight = false
    )
    {
        var builder = new InkStrokeBuilder();
        builder.SetDefaultDrawingAttributes(
            new InkDrawingAttributes
            {
                Color = color,
                DrawAsHighlighter = highlight,
                IgnorePressure = true,
                Size = new Size(6, 6),
                FitToCurve = false,
            }
        );
        return builder.CreateStroke([new Point(x1, y), new Point(x2, y)]);
    }

    private static (int Width, int Height, byte[] Bytes) ReadPng(string path)
    {
        using var file = File.OpenRead(path);
        var decoder = new W.Media.Imaging.PngBitmapDecoder(
            file,
            W.Media.Imaging.BitmapCreateOptions.None,
            W.Media.Imaging.BitmapCacheOption.OnLoad
        );
        var image = new W.Media.Imaging.FormatConvertedBitmap(
            decoder.Frames[0],
            W.Media.PixelFormats.Bgra32,
            null,
            0
        );
        var bytes = new byte[image.PixelWidth * image.PixelHeight * 4];
        image.CopyPixels(bytes, image.PixelWidth * 4, 0);
        return (image.PixelWidth, image.PixelHeight, bytes);
    }

    private static (byte R, byte G, byte B, byte A) Pixel(
        (int Width, int Height, byte[] Bytes) image,
        int x,
        int y
    )
    {
        int i = (y * image.Width + x) * 4;
        return (image.Bytes[i + 2], image.Bytes[i + 1], image.Bytes[i], image.Bytes[i + 3]);
    }

    private static void Check(bool passed, string message)
    {
        if (!passed)
            throw new InvalidOperationException(message);
        Console.WriteLine("PASS " + message);
    }

    private delegate bool WindowCallback(nint window, nint state);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(WindowCallback callback, nint state);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint process);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(nint window, StringBuilder text, int count);

    [DllImport("user32.dll")]
    private static extern nint GetDlgItem(nint window, int id);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(nint window, uint message, nint wParam, nint lParam);
}
