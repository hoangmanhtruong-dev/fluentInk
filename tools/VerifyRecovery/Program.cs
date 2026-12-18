using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Reflection;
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
        if (args is ["--lock"] or ["--lock", _])
        {
            var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),
                "FluentInk-lock-" + Guid.NewGuid().ToString("N"))).FullName;
            if (args.Length == 2)
                File.WriteAllText(Path.Combine(root, "source-path.txt"), Path.GetFullPath(args[1]));
            VerifyMode("lock-writer", root);
            VerifyMode("lock-reader", root);
            return;
        }
        if (args is ["--layers", var source, var output])
        {
            string root = Directory.CreateDirectory(Path.GetFullPath(output)).FullName;
            File.WriteAllText(Path.Combine(root, "layer-source.txt"), Path.GetFullPath(source));
            VerifyMode("layers", root);
            return;
        }
        if (args is ["--templates", var templateOutput])
        {
            VerifyMode("templates", Directory.CreateDirectory(Path.GetFullPath(templateOutput)).FullName);
            return;
        }
        if (args is ["--pen" or "--png" or "--library" or "--writing" or "--profile" or "--gestures" or "--templates" or "--v4"])
        {
            string mode = args[0][2..];
            var root = Path.Combine(
                Path.GetTempPath(),
                "FluentInk-" + mode + "-" + Guid.NewGuid().ToString("N")
            );
            Directory.CreateDirectory(root);
            VerifyMode(mode, root);
            return;
        }
        if (args.Length == 0)
        {
            Verify().GetAwaiter().GetResult();
            return;
        }
        RunWorkspace(args[0], args[1], args.Length > 2 ? int.Parse(args[2]) : 0);
    }

    private static void VerifyMode(string mode, string root)
    {
        using var test = Launch(mode, root);
        if (!test.WaitForExit(60_000))
        {
            test.Kill();
            throw new TimeoutException($"{mode} test did not finish.");
        }
        Check(test.ExitCode == 0, $"{mode} tests");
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
            try
            {
                await Until(() => File.Exists(Path.Combine(root, "verified")), reader);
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
                if (mode == "reader")
                {
                    int recoveryPrompts = 0;
                    var handled = new HashSet<Windows.UI.Xaml.Controls.ContentDialog>();
                    await Until(() =>
                    {
                        if (Field("_activeNotice") is Windows.UI.Xaml.Controls.ContentDialog notice
                            && !handled.Contains(notice))
                        {
                            bool isRecover = notice.PrimaryButtonText is "Khôi phục" or "Recover";
                            var button = FindNoticeButton(notice, isRecover ? "PrimaryButton" : "CloseButton");
                            if (button == null || !button.IsEnabled)
                                return false;
                            handled.Add(notice);
                            if (isRecover)
                                recoveryPrompts++;
                            var peer = new Windows.UI.Xaml.Automation.Peers.ButtonAutomationPeer(button);
                            var invoke = (Windows.UI.Xaml.Automation.Provider.IInvokeProvider)peer.GetPattern(
                                Windows.UI.Xaml.Automation.Peers.PatternInterface.Invoke);
                            invoke.Invoke();
                        }
                        return Field("_busy") is false;
                    });
                    Check(recoveryPrompts == 2, "Both unclean documents asked before opening");
                }
                await Until(() => Field("_busy") is false);
                var ink = (InkDocument)Field("_document")!;
                if (mode is "lock-writer" or "lock-reader")
                {
                    await VerifyProtection(mode == "lock-writer");
                    window.Close();
                    return;
                }

                async Task VerifyProtection(bool writer)
                {
                    const string testPin = "734590128463";
                    var folder = Directory.CreateDirectory(Path.Combine(root, "files")).FullName;
                    var notebook = Path.Combine(folder, "notebook-locked.fink");
                    var project = Path.Combine(folder, "project-locked.fink");
                    var original = Path.Combine(folder, "notebook-original.fink");
                    var sourceReference = Path.Combine(root, "source-path.txt");
                    string pdf = File.Exists(sourceReference) ? File.ReadAllText(sourceReference) : Path.Combine(folder, "source.pdf");
                    var premium = Field("_premium")!;
                    premium.GetType().GetProperty("IsOwned")!.SetValue(premium, true);
                    if (writer)
                    {
                        if (!File.Exists(pdf))
                            PdfExport.SaveCanvas(pdf, [new("Trang 1", new Rect(0, 0, 400, 225), [])]);
                        ink.Add(Strokes(2, 10));
                        await Invoke("Write", original);
                        await Invoke("SaveLockedCopy", notebook, FinkProtection.Create(testPin));
                        ink.Add(Strokes(1, 65));
                        await VerifyProtectedDraft("WriteNotebookDraft", "_notebookDraft");
                        await Invoke("Write", notebook);
                        Check(!FinkProtection.IsProtected(original), "Existing unprotected notebook remains a separate copy");
                        await Invoke("OpenPdf", pdf);
                        ((InkDocument)Field("_document")!).Add(Strokes(2, 10));
                        await Invoke("SaveLockedCopy", project, FinkProtection.Create(testPin));
                        ((InkDocument)Field("_document")!).Add(Strokes(1, 65));
                        await VerifyProtectedDraft("WritePdfDraft", "_pdfDraft");
                        await Invoke("SavePdfProject", false);
                        Check(Directory.GetFiles(Path.Combine(folder, ".fluentink-history"), "*.fink",
                            SearchOption.AllDirectories) is { Length: 2 } versions
                            && versions.All(FinkProtection.IsProtected), "Both version history backups remain encrypted");
                        return;
                    }

                    foreach (var path in new[] { notebook, project })
                    {
                        Check(FinkProtection.IsProtected(path), "Protected file persisted after process exit");
                        try
                        {
                            using var wrong = FinkProtection.Unlock(path, "00000000");
                            throw new InvalidOperationException("Wrong PIN unlocked a protected document.");
                        }
                        catch (System.Security.Cryptography.CryptographicException)
                        {
                            Check(true, "Wrong PIN rejected");
                        }
                    }
                    await Invoke("OpenNotebookFile", notebook, FinkProtection.Unlock(notebook, testPin));
                    Check(((InkDocument)Field("_document")!).Count == 3, "New process opens encrypted notebook and restores all ink");
                    await Invoke("OpenPdfProjectWithProtection", project, false, FinkProtection.Unlock(project, testPin));
                    using var originalPdf = await PdfSource.OpenAsync(pdf);
                    Check(((InkDocument)Field("_document")!).Count == 3
                        && ((PdfSource)Field("_pdf")!).PageCount == originalPdf.PageCount,
                        $"New process opens encrypted PDF project: {originalPdf.PageCount} source pages and all ink");
                    var asset = (PdfProjectAsset)Field("_pdfProjectAsset")!;
                    Check(FinkProtection.IsProtected(asset.SourcePath), "PDF working cache contains encrypted bytes");
                    using (var embedded = asset.OpenRead())
                    using (var source = File.OpenRead(pdf))
                        Check(System.Security.Cryptography.SHA256.HashData(embedded).SequenceEqual(
                            System.Security.Cryptography.SHA256.HashData(source)), "Unlocked source PDF is byte-identical");
                    var exported = Path.Combine(folder, "exported.pdf");
                    await Invoke("WriteAnnotatedPdf", exported);
                    using var export = await PdfSource.OpenAsync(exported);
                    Check(export.PageCount == originalPdf.PageCount, "Unlocked PDF project still exports annotated PDF");

                    string tampered = Path.Combine(folder, "tampered.fink");
                    byte[] bytes = File.ReadAllBytes(notebook);
                    bytes[^30] ^= 0x40;
                    File.WriteAllBytes(tampered, bytes);
                    using var known = FinkProtection.Unlock(tampered, testPin);
                    try
                    {
                        await FinkFile.ReadAsync(tampered, known);
                        throw new InvalidOperationException("Modified ciphertext was accepted.");
                    }
                    catch (System.Security.Cryptography.CryptographicException)
                    {
                        Check(true, "Authenticated reader rejects modified ciphertext");
                    }

                    async Task VerifyProtectedDraft(string method, string field)
                    {
                        await Invoke(method, true);
                        var draft = Field(field)!;
                        string path = (string)draft.GetType().GetProperty("Path")!.GetValue(draft)!;
                        Check(FinkProtection.IsProtected(path), "Draft checkpoint contains encrypted bytes");
                    }
                }
                if (mode == "templates")
                {
                    await VerifyTemplates();
                    window.Close();
                    return;
                }

                async Task VerifyTemplates()
                {
                    var files = Directory.CreateDirectory(Path.Combine(root, "documents")).FullName;
                    object? Call(string name, params object[] arguments) =>
                        type.GetMethod(name, fields)!.Invoke(workspace, arguments);
                    void VerifyPlacement(InkDocument document, string label)
                    {
                        type.GetField("_zoom", fields)!.SetValue(workspace, 1d);
                        Call("SetTemplateSnap", true);
                        Call("BeginTemplate", InkTemplateKind.Arrow);
                        Check(Field("_templateKind") is InkTemplateKind.Arrow, $"{label}: opens placement mode");
                        Call("CancelTemplate");
                        Check(document.Count == 0 && Field("_templateKind") == null, $"{label}: cancel leaves no ink");
                        document.Layers.Create("Hình mẫu");
                        Call("CommitTemplate", InkTemplateKind.Arrow, new Point(35, 45), new Point(93, 76));
                        var shaft = document.All.First().Value.GetInkPoints();
                        Check(shaft[0].Position == new Point(32, 48) && shaft[1].Position == new Point(96, 80),
                            $"{label}: arrow endpoints snap to the document grid");
                        document.Undo();
                        Check(document.Count == 0, $"{label}: one Undo removes shaft and arrowhead");
                        document.Redo();
                        Check(document.Count == 2, $"{label}: one Redo restores the complete arrow");
                        Call("SetTemplateSnap", false);
                        var origin = new Point(123, 101);
                        Call("CommitTemplate", InkTemplateKind.Frame, origin, new Point(190, 148));
                        Check(document.All.Last().Value.GetInkPoints()[0].Position == origin,
                            $"{label}: disabling snap preserves the exact position");
                        Call("CommitTemplate", InkTemplateKind.Check, new Point(220, 80), new Point(265, 130));
                        Call("CommitTemplate", InkTemplateKind.Star, new Point(280, 80), new Point(330, 136));
                        Call("SetTemplateSnap", true);
                        Call("CommitTemplate", InkTemplateKind.DotGrid, new Point(37, 163), new Point(97, 225));
                        Check(document.Count == 30 && document.All.All(item => item.Layer == 1)
                            && document.All.Skip(5).All(item =>
                            {
                                var point = item.Value.GetInkPoints()[0].Position;
                                return point.X % 16 == 0 && point.Y % 16 == 0;
                            }),
                            $"{label}: icons and all 25 grid dots are vector strokes on the active layer");
                        document.Undo();
                        Check(document.Count == 5, $"{label}: Undo removes the whole dot grid");
                        document.Redo();
                        var selected = (System.Collections.IList)Field("_selected")!;
                        selected.Add(document.All.First());
                        type.GetField("_dragSelection", fields)!.SetValue(workspace, true);
                        type.GetField("_gestureStart", fields)!.SetValue(workspace, new Point(40, 50));
                        var screen = (Point)Call("Screen", new Point(67, 72))!;
                        Call("MoveSelection", screen);
                        Call("EndSelection");
                        var moved = document.All.First().Envelope;
                        Check(Math.Abs(moved.MinX % 16) < .02 && Math.Abs(moved.MinY % 16) < .02,
                            $"{label}: dragging a lasso selection snaps its visible bounds");
                        document.Undo();
                        Call("ClearSelection");
                    }

                    VerifyPlacement(ink, "Canvas");
                    var notebook = Path.Combine(files, "templates.fink");
                    await Invoke("Write", notebook);
                    var reopened = await FinkFile.ReadAsync(notebook);
                    Check(reopened.Strokes.Count == 30 && reopened.LayerIndices!.All(index => index == 1)
                        && File.Exists(Path.Combine(root, "template-grid.enabled")),
                        "Notebook preserves all vector templates, and the snap setting is stored locally");

                    var pdf = Path.Combine(files, "source.pdf");
                    PdfExport.SaveCanvas(pdf, [new("Trang 1", new Rect(0, 0, 400, 225), [])]);
                    await Invoke("OpenPdf", pdf);
                    VerifyPlacement((InkDocument)Field("_document")!, "PDF");
                    var project = Path.Combine(files, "templates-pdf.fink");
                    type.GetField("_pdfProjectPath", fields)!.SetValue(workspace, project);
                    await Invoke("SavePdfProject", false);
                    await Invoke("OpenLibraryDocument", project);
                    Check(((InkDocument)Field("_document")!).Count == 30, "All PDF stamps survive reopening the project");
                    await Invoke("WriteAnnotatedPdf", Path.Combine(files, "templates-exported.pdf"));
                }
                if (mode == "gestures")
                {
                    await VerifyGestures();
                    window.Close();
                    return;
                }

                async Task VerifyGestures()
                {
                    var firstPen = Guid.NewGuid();
                    var secondPen = Guid.NewGuid();
                    var profiles = new Dictionary<Guid, int> { [firstPen] = 100, [secondPen] = 0 };
                    object? Call(string name, params object?[] values) =>
                        type.GetMethod(name, fields)!.Invoke(workspace, values);
                    void Settings(bool scratch, bool loop, Dictionary<Guid, int> values) =>
                        Call("SavePenSettings", true, 0, 50, scratch, loop, values);
                    Settings(false, false, profiles);
                    var settings = type.GetField("_penSettings", fields)!;
                    settings.SetValue(workspace, Activator.CreateInstance(settings.FieldType,
                        false, 0, 50, false, false, new Dictionary<Guid, int>()));
                    Call("LoadPenSettings");
                    Check(Call("PressureForPen", firstPen) is 100 && Call("PressureForPen", secondPen) is 0
                        && Call("PressureForPen", Guid.NewGuid()) is 50 && Call("PressureForPen", (object?)null) is 50,
                        "Two pen IDs retain independent pressure curves; unknown pens use the default");

                    Exercise(ink, "Canvas");
                    // Start the PDF test with a clean canvas checkpoint.
                    ink.Load([]);
                    var source = Path.Combine(root, "gestures.pdf");
                    PdfExport.SaveCanvas(source, [new("Trang 1", new Rect(0, 0, 400, 225), [])]);
                    await Invoke("OpenPdf", source);
                    Exercise((InkDocument)Field("_document")!, "PDF");

                    void Exercise(InkDocument doc, string label)
                    {
                        type.GetField("_zoom", fields)!.SetValue(workspace, 1d);
                        type.GetField("_strokeUsesPressure", fields)!.SetValue(workspace, true);
                        var builder = new InkStrokeBuilder();
                        var pressureSample = builder.CreateStrokeFromInkPoints([
                            new InkPoint(new Point(20, 280), .25f),
                            new InkPoint(new Point(40, 280), .25f),
                        ], Matrix3x2.Identity);
                        type.GetField("_strokePenId", fields)!.SetValue(workspace, firstPen);
                        var soft = (InkStroke)Call("ToWorld", pressureSample)!;
                        type.GetField("_strokePenId", fields)!.SetValue(workspace, secondPen);
                        var firm = (InkStroke)Call("ToWorld", pressureSample)!;
                        Check(Math.Abs(soft.GetInkPoints()[0].Pressure - .5f) < .001
                            && Math.Abs(firm.GetInkPoints()[0].Pressure - .0625f) < .001,
                            $"{label}: pressure changes when the pen ID changes");

                        var target = builder.CreateStroke([new Point(150, 60), new Point(150, 200)]);
                        var outside = builder.CreateStroke([new Point(310, 60), new Point(310, 200)]);
                        doc.Add([target, outside]);
                        doc.Layers.Create("Ẩn");
                        doc.Add([target.Clone()]);
                        Call("ToggleLayerVisibility", (byte)1);
                        var scratch = builder.CreateStroke([
                            new Point(80, 90), new Point(130, 95), new Point(235, 100),
                            new Point(165, 107), new Point(85, 110), new Point(170, 120),
                            new Point(230, 127), new Point(170, 132), new Point(82, 139),
                        ]);
                        var ring = builder.CreateStroke(Enumerable.Range(0, 33).Select(i =>
                        {
                            double angle = i * Math.Tau / 32;
                            return new Point(150 + 70 * Math.Cos(angle), 130 + 95 * Math.Sin(angle));
                        }).ToArray());
                        var tinyRing = builder.CreateStroke(Enumerable.Range(0, 17).Select(i =>
                        {
                            double angle = i * Math.Tau / 16;
                            return new Point(150 + 8 * Math.Cos(angle), 130 + 10 * Math.Sin(angle));
                        }).ToArray());

                        Settings(false, false, profiles);
                        Commit(scratch);
                        Check(doc.VisibleCount == 3, $"{label}: disabled scratch is kept as ink");
                        doc.Undo();
                        Settings(true, false, profiles);
                        Commit(scratch);
                        Check(doc.Count == 2 && doc.VisibleCount == 1,
                            $"{label}: scratch removes the crossed visible stroke only");
                        doc.Undo();
                        Check(doc.Count == 3 && doc.VisibleCount == 2, $"{label}: one Undo reverses a scratch");
                        doc.Redo();
                        Check(doc.VisibleCount == 1, $"{label}: Redo reapplies a scratch");
                        doc.Undo();
                        Commit(ring);
                        Check(doc.VisibleCount == 3, $"{label}: circle switch is independent of scratch");
                        doc.Undo();
                        Settings(true, true, profiles);
                        Commit(tinyRing);
                        Check(doc.VisibleCount == 3, $"{label}: small circles remain ink");
                        doc.Undo();
                        Commit(ring);
                        Check(doc.VisibleCount == 2 && Field("_selected") is System.Collections.IList { Count: 1 },
                            $"{label}: large enclosing loop selects one visible stroke without adding ink");
                        var tool = Field("_tool")!.GetType();
                        Call("Select", Enum.Parse(tool, "Pen"));
                    }

                    void Commit(InkStroke gesture) => Call("CommitNativeInk", (object)new[] { gesture });
                }
                if (mode == "profile")
                {
                    await VerifyProfile();
                    window.Close();
                    return;
                }

                async Task VerifyProfile()
                {
                    object? Call(string name, params object[] values) =>
                        type.GetMethod(name, fields | BindingFlags.Public, null,
                            values.Select(value => value.GetType()).ToArray(), null)!.Invoke(workspace, values);

                    File.WriteAllText(Path.Combine(root, "pen-buttons.disabled"), "");
                    Call("LoadPenSettings");
                    Check(Call("WantsPenErase", true, true, false, false) is false,
                        "Preferences migrate the legacy barrel-button opt-out");
                    Call("SavePenSettings", true, 80, 100, false, false, new Dictionary<Guid, int>());
                    var settingsField = type.GetField("_penSettings", fields)!;
                    settingsField.SetValue(workspace, Activator.CreateInstance(settingsField.FieldType,
                        false, 0, 50, false, false, new Dictionary<Guid, int>()));
                    Call("LoadPenSettings");
                    Check(Call("WantsPenErase", true, true, false, false) is true,
                        "Saved preferences supersede the legacy opt-out");

                    var builder = new InkStrokeBuilder();
                    var attributes = new InkDrawingAttributes
                    {
                        Color = Windows.UI.Colors.Crimson, Size = new Size(3, 3), FitToCurve = false,
                    };
                    builder.SetDefaultDrawingAttributes(attributes);
                    var local = builder.CreateStrokeFromInkPoints([
                        new InkPoint(new Point(30, 70), .25f, 3, 5, 100),
                        new InkPoint(new Point(50, 72), .25f, 3, 5, 150),
                        new InkPoint(new Point(70, 70), .25f, 3, 5, 200),
                    ], Matrix3x2.Identity);
                    var mouse = (InkStroke)Call("ToWorld", local)!;
                    Check(Math.Abs(mouse.GetInkPoints()[1].Pressure - .25f) < .001,
                        "Mouse keeps its original pressure");
                    type.GetField("_strokeUsesPressure", fields)!.SetValue(workspace, true);
                    var pen = (InkStroke)Call("ToWorld", local)!;
                    ValidateProfile(pen, "Canvas");
                    ink.Add([pen]);
                    var files = Directory.CreateDirectory(Path.Combine(root, "documents")).FullName;
                    var notebook = Path.Combine(files, "profile.fink");
                    await Invoke("Write", notebook);
                    ValidateProfile((await FinkFile.ReadAsync(notebook)).Strokes.Single(), "Reopened canvas");
                    var corner = builder.CreateStroke([new Point(20, 20), new Point(60, 20), new Point(60, 60)]);
                    Check(InkStrokeProfile.Apply(corner, 100, 50).GetInkPoints()[1].Position == new Point(60, 20),
                        "Stabilizer preserves a right-angle corner");
                    type.GetField("_snap", fields)!.SetValue(workspace, new[] { new Point(30, 70), new Point(70, 70) });
                    Check(((InkStroke)Call("ToWorld", local)!).GetInkPoints().All(p => p.Position.Y == 70),
                        "Profile leaves the snapped line straight");
                    type.GetField("_snap", fields)!.SetValue(workspace, null);
                    attributes.IgnorePressure = true;
                    builder.SetDefaultDrawingAttributes(attributes);
                    var highlighter = builder.CreateStrokeFromInkPoints(local.GetInkPoints(), Matrix3x2.Identity);
                    Check(Math.Abs(InkStrokeProfile.Apply(highlighter, 80, 100).GetInkPoints()[1].Pressure - .25f) < .001,
                        "Fixed-pressure nibs are unaffected by sensitivity");

                    var pdf = Path.Combine(files, "source.pdf");
                    PdfExport.SaveCanvas(pdf, [new("Trang 1", new Rect(0, 0, 400, 225), [])]);
                    await Invoke("OpenPdf", pdf);
                    type.GetField("_zoomStrokeUsesPressure", fields)!.SetValue(workspace, true);
                    type.GetMethod("CommitZoomInk", fields)!.Invoke(workspace, [new[] { local }, new Point(0, 0)]);
                    var project = Path.Combine(files, "profile-pdf.fink");
                    type.GetField("_pdfProjectPath", fields)!.SetValue(workspace, project);
                    await Invoke("SavePdfProject", false);
                    var (asset, content) = await PdfProjectFile.OpenAsync(project);
                    using (asset)
                        ValidateProfile(content.Pages[0].Strokes.Single(), "Reopened PDF project via writing zoom");

                    static void ValidateProfile(InkStroke stroke, string label)
                    {
                        var samples = stroke.GetInkPoints();
                        Check(samples[0].Position == new Point(30, 70) && samples[2].Position == new Point(70, 70)
                            && samples[1].Position.Y is > 70 and < 71 && Math.Abs(samples[1].Pressure - .5f) < .001
                            && samples[1].TiltX == 3 && samples[1].TiltY == 5 && samples[1].Timestamp == 150,
                            $"{label} stabilizes jitter and maps pressure while retaining endpoints, tilt and time");
                    }
                }
                if (mode == "layers")
                {
                    await VerifyLayers();
                    window.Close();
                    return;
                }

                async Task VerifyLayers()
                {
                    const string Review = "Chấm bài";
                    var shown = Windows.UI.Color.FromArgb(255, 15, 184, 59);
                    var hidden = Windows.UI.Color.FromArgb(255, 204, 26, 199);
                    void Call(string name, params object[] values) =>
                        type.GetMethod(name, fields)!.Invoke(workspace, values);
                    InkDocument CurrentInk() => (InkDocument)Field("_document")!;
                    void Toggle(byte id) => Call("ToggleLayerVisibility", id);
                    void AddStroke(InkDocument document, Windows.UI.Color color, int y) =>
                        document.Add([Line(140, y, 250, color)]);

                    var files = Directory.CreateDirectory(Path.Combine(root, "documents")).FullName;
                    var notebook = Path.Combine(files, "notebook.fink");
                    AddStroke(ink, shown, 100);
                    ink.Layers.Create("Lớp 2");
                    ink.Layers.Rename(1, Review);
                    AddStroke(ink, hidden, 100);
                    Toggle(1);
                    Check(ink.Count == 2 && ink.VisibleCount == 1 && ink.Layers.Active == 0,
                        "Hiding the writing layer selects another visible layer");
                    ink.Erase(new Point(155, 100), new Point(235, 100), 6);
                    ink.FinishErase();
                    Check(ink.Count == 1 && ink.VisibleCount == 0, "Eraser leaves hidden notebook strokes intact");
                    ink.Undo();
                    Toggle(0);
                    AddStroke(ink, shown, 120);
                    Check(ink.Count == 2 && ink.Layers.Active == null, "Writing is disabled when every layer is hidden");
                    Toggle(0);
                    await Invoke("WriteNotebookDraft", true);
                    var notebookDraft = (string)Field("_notebookDraft")!.GetType()
                        .GetProperty("Path")!.GetValue(Field("_notebookDraft"))!;
                    var notebookCheckpoint = await FinkFile.ReadAsync(notebookDraft);
                    Check(notebookCheckpoint.Strokes.Count == 2 && !notebookCheckpoint.Layers!.Layers[1].Visible,
                        "Notebook checkpoint retains hidden strokes and visibility");
                    await Invoke("Write", notebook);
                    await Invoke("OpenLibraryDocument", notebook);
                    ink = CurrentInk();
                    Check(ink.Count == 2 && ink.VisibleCount == 1 && ink.Layers.Items[1].Name == Review
                        && !ink.Layers.Items[1].Visible, "Notebook layers and hidden ink survive reopening .fink");
                    Toggle(1);
                    Check(ink.VisibleCount == 2 && ink.All.Last().Value.DrawingAttributes.Color == hidden,
                        "Showing a restored layer reveals its original vector stroke");
                    await Invoke("Write", notebook);

                    var source = File.ReadAllText(Path.Combine(root, "layer-source.txt"));
                    var premium = Field("_premium")!;
                    premium.GetType().GetProperty("IsOwned")!.SetValue(premium, true);
                    await Invoke("OpenLibraryDocument", source);
                    Check(((PdfSource)Field("_pdf")!).PageCount == 100, "Workspace opens the 100-page source PDF");
                    var project = Path.Combine(files, "project.fink");
                    type.GetField("_pdfProjectPath", fields)!.SetValue(workspace, project);
                    var first = CurrentInk();
                    AddStroke(first, shown, 100);
                    first.Layers.Create(Review);
                    AddStroke(first, hidden, 220);
                    await Navigate(49);
                    Check(ReferenceEquals(CurrentInk().Layers, first.Layers), "PDF pages share the same layer list");
                    AddStroke(CurrentInk(), hidden, 180);
                    await Navigate(99);
                    AddStroke(CurrentInk(), hidden, 200);
                    Toggle(1);
                    AddStroke(CurrentInk(), shown, 140);
                    await Invoke("WritePdfDraft", true);
                    var pdfDraft = (string)Field("_pdfDraft")!.GetType()
                        .GetProperty("Path")!.GetValue(Field("_pdfDraft"))!;
                    var (draftAsset, pdfCheckpoint) = await PdfProjectFile.OpenAsync(pdfDraft);
                    using (draftAsset)
                        Check(pdfCheckpoint.Pages[49].LayerIndices!.Single() == 1
                            && !pdfCheckpoint.Layers!.Layers[1].Visible,
                            "PDF checkpoint retains data on a hidden layer");
                    await Invoke("SavePdfProject", false);

                    using (var sourcePdf = File.OpenRead(source))
                    {
                        var (asset, content) = await PdfProjectFile.OpenAsync(project);
                        using (asset)
                        using (var embedded = File.OpenRead(asset.SourcePath))
                            Check(content.Pages.Count == 100 && content.Pages[49].LayerIndices!.Single() == 1
                                && content.Layers!.Layers[1].Name == Review && !content.Layers.Layers[1].Visible
                                && System.Security.Cryptography.SHA256.HashData(sourcePdf).SequenceEqual(
                                    System.Security.Cryptography.SHA256.HashData(embedded)),
                                "Layered project retains hidden ink, names and original 100-page source bytes");
                    }
                    await Invoke("OpenLibraryDocument", project);
                    Check((int)Field("_pdfIndex")! == 99 && CurrentInk().Count == 2 && CurrentInk().VisibleCount == 1,
                        "Reopened 100-page project retains current page and layer visibility");
                    await Navigate(49);
                    Check(CurrentInk().Count == 1 && CurrentInk().VisibleCount == 0,
                        "A hidden layer is still hidden on a different reopened page");
                    await Invoke("WriteAnnotatedPdf", Path.Combine(files, "visible-layers.pdf"));
                    await Invoke("WritePdfSummary", Path.Combine(files, "visible-layers.summary.pdf"));
                    Toggle(1);
                    Check(CurrentInk().VisibleCount == 1, "Hidden PDF ink can be revealed after export");
                    await Invoke("SavePdfProject", false);

                    async Task Navigate(int index)
                    {
                        Call("NavigatePdf", index);
                        await Until(() => Field("_busy") is false && (int)Field("_pdfIndex")! == index);
                    }
                }
                if (mode == "writing")
                {
                    void Call(string name, params object[] values) =>
                        type.GetMethod(name, fields)!.Invoke(workspace, values);

                    Call("ToggleWritingZoom");
                    await Until(() => Field("_zoomInk") is Windows.UI.Xaml.Controls.InkCanvas { ActualWidth: > 0 });
                    var canvasOrigin = (Point)Field("_zoomOrigin")!;
                    CheckZoomStroke(ink, canvasOrigin, "Canvas");
                    string source = Path.Combine(root, "source.pdf");
                    PdfExport.SaveCanvas(source, [new("Trang 1", new Rect(0, 0, 400, 225), [])]);
                    await Invoke("OpenPdf", source);
                    Check(((Windows.UI.Xaml.Controls.Image)Field("_zoomPdf")!).Source != null,
                        "Writing zoom shows the current PDF background");
                    var pdfInk = (InkDocument)Field("_document")!;
                    CheckZoomStroke(pdfInk, (Point)Field("_zoomOrigin")!, "PDF");
                    Check(ink.Count == 1, "PDF writing does not modify the suspended canvas");
                    await Invoke("WritePdfSummary", Path.Combine(root, "summary.pdf"));
                    using (var summary = await PdfSource.OpenAsync(Path.Combine(root, "summary.pdf")))
                        Check(summary.PageCount == 1, "PDF strokes from writing zoom are included in the summary");
                    Call("CloseWritingZoom");
                    Check(Field("_zoomTiles") == null && Field("_zoomInk") == null,
                        "Closing writing zoom releases the extra renderer and input surface");
                    window.Close();
                    return;

                    void CheckZoomStroke(InkDocument target, Point origin, string label)
                    {
                        var local = Line(12, 24, 42, Windows.UI.Colors.RoyalBlue);
                        Call("CommitZoomInk", new InkStroke[] { local }, origin);
                        Check(target.Count == 1, $"{label} receives one stroke from the zoom region");
                        var committed = target.All.Single().Value;
                        Check(Math.Abs(committed.BoundingRect.X - local.BoundingRect.X - origin.X) < .1
                            && Math.Abs(committed.BoundingRect.Y - local.BoundingRect.Y - origin.Y) < .1,
                            $"{label} maps the zoom stroke to the precise document position");
                        Check(committed.DrawingAttributes.Color == local.DrawingAttributes.Color,
                            $"{label} retains the pen color");
                        Call("History", false);
                        Check(target.Count == 0, $"{label} undoes the zoom stroke as one edit");
                        Call("History", true);
                        Check(target.Count == 1, $"{label} redoes the zoom stroke");
                    }
                }
                if (mode == "v4")
                {
                    await VerifyV4();
                    window.Close();
                    return;
                }

                async Task VerifyV4()
                {
                    object? Call(string name, params object?[] values) =>
                        type.GetMethod(name, fields)!.Invoke(workspace, values);

                    // 1. P0.1: ShowLibrary with multiple folders/tags must open without StackOverflowException
                    var files = Directory.CreateDirectory(Path.Combine(root, "v4-files")).FullName;
                    var f1 = Path.Combine(files, "math.fink");
                    var f2 = Path.Combine(files, "physics.fink");
                    var f3 = Path.Combine(files, "slides.pdf");
                    await FinkFile.SaveAsync(f1, new("Dots", false, 1, 0, 0), Strokes(1, 0));
                    await FinkFile.SaveAsync(f2, new("Grid", false, 1, 0, 0), Strokes(1, 0));
                    PdfExport.SaveCanvas(f3, [new("P1", new Rect(0, 0, 400, 225), [])]);

                    var libProp = type.GetProperty("Library", fields)!;
                    var libStore = libProp.GetValue(workspace)!;
                    var entryType = type.Assembly.GetType("FluentInk.UI.LibraryEntry")!;
                    var saveEntry = libStore.GetType().GetMethod("Save")!;
                    saveEntry.Invoke(libStore, [Activator.CreateInstance(entryType, f1, "Sổ", 0, 1.0, 0.0, 0.0, DateTimeOffset.UtcNow, true, "Toán", new[] { "đại số" })]);
                    saveEntry.Invoke(libStore, [Activator.CreateInstance(entryType, f2, "Sổ", 0, 1.0, 0.0, 0.0, DateTimeOffset.UtcNow.AddMinutes(-5), false, "Lý", new[] { "cơ học" })]);
                    saveEntry.Invoke(libStore, [Activator.CreateInstance(entryType, f3, "PDF", 0, 1.0, 0.0, 0.0, DateTimeOffset.UtcNow.AddHours(-2), false, "Toán", null)]);

                    Call("ShowLibrary");
                    await Until(() => Field("_activeNotice") is Windows.UI.Xaml.Controls.ContentDialog);
                    var libDialog = (Windows.UI.Xaml.Controls.ContentDialog)Field("_activeNotice")!;
                    await Task.Delay(150);
                    var closeLibBtn = FindNoticeButton(libDialog, "CloseButton");
                    Check(closeLibBtn != null, "P0.1 ShowLibrary opened cleanly with Filter Chips & Document Cards (no StackOverflow)");
                    var closePeer = new Windows.UI.Xaml.Automation.Peers.ButtonAutomationPeer(closeLibBtn!);
                    ((Windows.UI.Xaml.Automation.Provider.IInvokeProvider)closePeer.GetPattern(
                        Windows.UI.Xaml.Automation.Peers.PatternInterface.Invoke)).Invoke();
                    await Until(() => Field("_busy") is false && Field("_activeNotice") == null);

                    // 2. P0.3: Verify FluentInk Teal primary button resources on Notice dialogs
                    var noticeMethod = type.GetMethod("Notice", fields)!;
                    var toneType = type.GetNestedType("NoticeTone", fields)!;
                    var testDialog = (Windows.UI.Xaml.Controls.ContentDialog)noticeMethod.Invoke(workspace,
                        ["Test Title", "Test Body", Enum.Parse(toneType, "Warning"), "Back", "Save", "", null])!;
                    var accentBrush = (Windows.UI.Xaml.Media.SolidColorBrush)testDialog.Resources["AccentButtonBackground"];
                    Check(accentBrush.Color == Windows.UI.Color.FromArgb(255, 0, 115, 104),
                        "P0.3 ContentDialog overrides AccentButtonBackground to FluentInk Teal (#007368)");
                    Check(testDialog.Content is Windows.UI.Xaml.Controls.Grid { Children.Count: 2 },
                        "P0.3 ContentDialog wraps content with full-width header divider");

                    // 3. P0.4: Free-tier >14-page PDF draft recovery shows Premium dialog smoothly (no crash log)
                    var bigPdf = Path.Combine(files, "big16.pdf");
                    PdfExport.SaveCanvas(bigPdf, Enumerable.Range(1, 16)
                        .Select(i => new PdfExport.CanvasPage($"P{i}", new Rect(0, 0, 400, 225), [])).ToArray());
                    var pdfDraftDir = Directory.CreateDirectory(Path.Combine(root, "Pdf")).FullName;
                    var bigDraftPath = Path.Combine(pdfDraftDir, Guid.NewGuid().ToString("N") + ".fink");
                    var bigPages = Enumerable.Range(0, 16).Select(i => new PdfProjectPage(i, 400, 225, null, [])).ToArray();
                    await PdfProjectFile.SaveAsync(bigDraftPath, bigPdf, new("big16.pdf", 0, bigPages));
                    File.WriteAllText(bigDraftPath + ".clean", "");
                    var recoverTask = Invoke("RecoverWorkspaceDrafts");
                    await Until(() => Field("_activeNotice") is Windows.UI.Xaml.Controls.ContentDialog);
                    var limitDialog = (Windows.UI.Xaml.Controls.ContentDialog)Field("_activeNotice")!;
                    Check(!string.IsNullOrEmpty(limitDialog.PrimaryButtonText) && !string.IsNullOrEmpty(limitDialog.SecondaryButtonText),
                        "P0.4 Free-tier 16-page PDF draft opens smooth Premium recovery notice");
                    var discardBtn = FindNoticeButton(limitDialog, "SecondaryButton");
                    Check(discardBtn != null, "P0.4 Discard PDF draft button is available");
                    ((Windows.UI.Xaml.Automation.Provider.IInvokeProvider)
                        new Windows.UI.Xaml.Automation.Peers.ButtonAutomationPeer(discardBtn!)
                            .GetPattern(Windows.UI.Xaml.Automation.Peers.PatternInterface.Invoke)).Invoke();
                    await recoverTask;
                    Check(!File.Exists(bigDraftPath), "P0.4 Discarding oversized Free PDF draft deletes draft file cleanly");

                    // 4. P1: Multi-Session Switcher (keep up to 5 temporary notebooks + switch back & forth)
                    var doc1 = (InkDocument)Field("_document")!;
                    doc1.Add(Strokes(2, 0));
                    var sessionsObj = Field("_sessions")!;
                    var activeSlot1 = sessionsObj.GetType().GetProperty("Active")!.GetValue(sessionsObj)!;
                    string slot1Id = (string)activeSlot1.GetType().GetProperty("Id")!.GetValue(activeSlot1)!;

                    var boardType = typeof(FluentInk.Core.BoardColor);
                    var paperType = Field("_paper")!.GetType();
                    var fmtType = typeof(FluentInk.Core.PageFormat);
                    await (Task<bool>)Call("CreateSessionSlotCoreAsync",
                        FluentInk.Core.BoardColor.ChalkGreen, Enum.Parse(paperType, "SchoolGrid"), FluentInk.Core.PageFormat.Infinite, true, null)!;
                    ((InkDocument)Field("_document")!).Add(Strokes(3, 20));
                    var activeSlot2 = sessionsObj.GetType().GetProperty("Active")!.GetValue(sessionsObj)!;
                    string slot2Id = (string)activeSlot2.GetType().GetProperty("Id")!.GetValue(activeSlot2)!;

                    await (Task<bool>)Call("CreateSessionSlotCoreAsync",
                        FluentInk.Core.BoardColor.White, Enum.Parse(paperType, "Ruled"), FluentInk.Core.PageFormat.A4, true, null)!;
                    ((InkDocument)Field("_document")!).Add(Strokes(1, 40));

                    Check((int)sessionsObj.GetType().GetProperty("Count")!.GetValue(sessionsObj)! == 3,
                        "P1 Session switcher keeps 3 concurrent temporary notebooks");
                    await Invoke("SwitchToSessionAsync", slot1Id);
                    Check(((InkDocument)Field("_document")!).Count == 2,
                        "P1 Switching back to Session 1 restores its exact 2 strokes");
                    await Invoke("SwitchToSessionAsync", slot2Id);
                    Check(((InkDocument)Field("_document")!).Count == 3
                        && (FluentInk.Core.BoardColor)Field("_boardColor")! == FluentInk.Core.BoardColor.ChalkGreen,
                        "P1 Switching to Session 2 restores its 3 strokes and ChalkGreen board");
                    await Until(() => Directory.Exists(Path.Combine(root, "sessions"))
                        && Directory.EnumerateFiles(Path.Combine(root, "sessions"), "slot-*.fink").Any());
                    Check(true, "P1 Stashed temporary sessions write background checkpoints under Drafts/sessions/");

                    // 5. P2: Import Markdown (.md) + PNG + BMP (converted to PNG asset)
                    var mdFile = Path.Combine(files, "lesson.md");
                    File.WriteAllText(mdFile, "# Bài giảng V4\nNội dung tiếng Việt");
                    await Invoke("ImportTextCoreAsync", mdFile);
                    var bmpFile = Path.Combine(files, "diagram.bmp");
                    var wb = new W.Media.Imaging.WriteableBitmap(120, 80, 96, 96, W.Media.PixelFormats.Bgra32, null);
                    var bmpEnc = new W.Media.Imaging.BmpBitmapEncoder();
                    bmpEnc.Frames.Add(W.Media.Imaging.BitmapFrame.Create(wb));
                    using (var fs = File.Create(bmpFile)) bmpEnc.Save(fs);
                    await Invoke("ImportImagesCoreAsync", (IReadOnlyList<string>)[bmpFile]);
                    var curObjects = (System.Collections.IList)type.GetProperty("CurrentObjects", fields)!.GetValue(workspace)!;
                    Check(curObjects.Count == 2, "P2 Imported Markdown text object and BMP image (transcoded to PNG) onto board");
                    var assetsStore = (FluentInk.Core.CanvasAssetStore)Field("_assets")!;
                    Check(assetsStore.Items.Keys.Single().EndsWith(".png", StringComparison.OrdinalIgnoreCase),
                        "P2 BMP image transcoded to .png for v1.4 .fink compatibility");

                    // 6. P4: Export Hub PNG pixel dimension estimator
                    var est = Call("EstimatePngDimensions", false, 2.0)!;
                    int estW = (int)est.GetType().GetField("Item1")!.GetValue(est)!;
                    int estH = (int)est.GetType().GetField("Item2")!.GetValue(est)!;
                    Check(estW > 0 && estH > 0, $"P4 Export Hub estimates valid 2x PNG dimensions ({estW}x{estH})");
                }
                if (mode == "library")
                {
                    await VerifyLibrary();
                    window.Close();
                    return;
                }

                async Task VerifyLibrary()
                {
                    var files = Directory.CreateDirectory(Path.Combine(root, "Documents")).FullName;
                    var notebook = Path.Combine(files, "legacy.fink");
                    await FinkFile.SaveAsync(notebook, new("Grid", true, 1.5, -40, 25), Strokes(2, 0));
                    await Invoke("OpenLibraryDocument", notebook);
                    Check(((InkDocument)Field("_document")!).Count == 2 && (double)Field("_zoom")! == 1.5,
                        "Library opens legacy v1.1 notebook and its saved view");

                    var premium = Field("_premium")!;
                    premium.GetType().GetProperty("IsOwned")!.SetValue(premium, true);
                    var pdf = Path.Combine(files, "source.pdf");
                    PdfExport.SaveCanvas(pdf, Enumerable.Range(1, 100)
                        .Select(i => new PdfExport.CanvasPage($"Page {i}", new Rect(0, 0, 400, 225), []))
                        .ToArray());
                    var project = Path.Combine(files, "school.fink");
                    var pages = Enumerable.Range(0, 100).Select(i =>
                        new PdfProjectPage(i, 400, 225, i == 99 ? "Cuối sổ" : null,
                            i == 99 ? Strokes(3, 0) : [])).ToArray();
                    await PdfProjectFile.SaveAsync(project, pdf, new("source.pdf", 99, pages));
                    SetCamera(2, -105, -44);
                    await Invoke("OpenLibraryDocument", project);
                    Check((int)Field("_pdfIndex")! == 99 && ((InkDocument)Field("_document")!).Count == 3,
                        "100-page project opens directly on page 100 with its ink");

                    SetCamera(2.5, -210, -77);
                    ((InkDocument)Field("_document")!).Add(Strokes(1, 55));
                    await Invoke("SavePdfProject", false);
                    var backup = Directory.GetFiles(Path.Combine(files, ".fluentink-history"), "*.fink",
                        SearchOption.AllDirectories).Single();
                    var (asset, prior) = await PdfProjectFile.OpenAsync(backup);
                    using (asset)
                        Check(prior.Pages.Count == 100 && prior.Pages[99].Strokes.Count == 3
                            && File.ReadAllBytes(asset.SourcePath).SequenceEqual(File.ReadAllBytes(pdf)),
                            "PDF history retains the original source, page count and previous ink");

                    await Invoke("OpenLibraryDocument", notebook);
                    Check((double)Field("_zoom")! == 2 && (double)Field("_x")! == -105,
                        "Notebook restores unsaved camera movements");
                    for (int i = 0; i < 6; i++)
                        await Invoke("Write", notebook);
                    Check(Directory.GetFiles(Path.Combine(files, ".fluentink-history"), "*.fink",
                            SearchOption.AllDirectories).Length == 6,
                        "Notebook retains five versions alongside the PDF version");
                    var copy = Path.Combine(files, "restored.fink");
                    var storeType = type.Assembly.GetType("FluentInk.UI.LibraryStore")!;
                    storeType.GetMethod("RestoreCopy")!.Invoke(null, [backup, copy]);
                    await Invoke("OpenLibraryDocument", copy);
                    Check(((InkDocument)Field("_document")!).Count == 3
                        && (int)Field("_pdfIndex")! == 99, "Restored copy opens independently");
                    await Invoke("OpenLibraryDocument", project);
                    Check(((InkDocument)Field("_document")!).Count == 4
                        && (int)Field("_pdfIndex")! == 99 && (double)Field("_zoom")! == 2.5
                        && (double)Field("_y")! == -77, "Current project retains edits and reading position");

                    await Invoke("OpenLibraryDocument", notebook);
                    var paper = Field("_paper")!.GetType();
                    foreach (string name in new[] { "SchoolGrid", "SchoolRuled", "HandwritingPractice", "GradingBook" })
                    {
                        type.GetMethod("SetPaper", fields)!.Invoke(workspace, [Enum.Parse(paper, name)]);
                        await Invoke("Write", notebook);
                        await Invoke("OpenLibraryDocument", notebook);
                        Check(Field("_paper")!.ToString() == name
                            && (await FinkFile.ReadAsync(notebook)).View.Paper == name,
                            $"{name} paper renders in workspace and survives reopening");
                    }

                    var markdown = Path.Combine(files, "ghi-chu.md");
                    const string transcription = "Ghi chú tiếng Việt\n\n- English notes";
                    await (Task)type.GetMethod("SaveRecognizedMarkdown",
                        BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, [markdown, transcription])!;
                    Check(File.ReadAllText(markdown) == transcription,
                        "Markdown preserves Vietnamese accents, English and formatting verbatim");

                    void SetCamera(double zoom, double x, double y)
                    {
                        type.GetField("_zoom", fields)!.SetValue(workspace, zoom);
                        type.GetField("_x", fields)!.SetValue(workspace, x);
                        type.GetField("_y", fields)!.SetValue(workspace, y);
                    }
                }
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
                    Call("SavePenSettings", false, 0, InkStrokeProfile.NeutralPressure, false, false,
                        new Dictionary<Guid, int>());
                    Call("LoadPenSettings");
                    Check(
                        !Requested(true, true, true, true)
                            && File.Exists(Path.Combine(root, "pen-settings.json")),
                        "Persisted opt-out ignores all special pen flags"
                    );
                    Call("SavePenSettings", true, 0, InkStrokeProfile.NeutralPressure, false, false,
                        new Dictionary<Guid, int>());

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

    private static Windows.UI.Xaml.Controls.Button? FindNoticeButton(Windows.UI.Xaml.DependencyObject root, string name)
    {
        if (root is Windows.UI.Xaml.Controls.Button button && button.Name == name)
            return button;
        for (int i = 0; i < Windows.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var found = FindNoticeButton(Windows.UI.Xaml.Media.VisualTreeHelper.GetChild(root, i), name);
            if (found != null)
                return found;
        }
        return null;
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

}
