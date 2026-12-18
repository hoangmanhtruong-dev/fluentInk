using System.Numerics;
using System.Security.Cryptography;
using FluentInk.Core;
using FluentInk.InkEngine;
using FluentInk.PdfEngine;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.Input.Inking;

static void Check(bool condition, string name)
{
    if (!condition)
        throw new Exception(name);
    Console.WriteLine("OK  " + name);
}

var ruler = new RulerGuide(new Vector2(200, 150), Math.PI / 3, 120, 19);
var edge = ruler.Snap(new Vector2(230, 130), -1);
Check(
    Math.Abs(ruler.ToLocal(edge).Y + 19) < .001 && ruler.FindEdge(edge, 10) == -1,
    "rotated ruler projects onto exact locked edge"
);
var endOfRuler = ruler.Snap(new Vector2(1000, 1000), 1);
Check(
    Math.Abs(ruler.ToLocal(endOfRuler).X - 120) < .001
        && Math.Abs(ruler.ToLocal(endOfRuler).Y - 19) < .001,
    "ruler clips projection at its endpoint"
);

var eraserBuilder = new InkStrokeBuilder();
eraserBuilder.SetDefaultDrawingAttributes(
    new InkDrawingAttributes
    {
        Color = Colors.Crimson,
        Size = new Size(2, 2),
        FitToCurve = false,
    }
);
var originalLine = eraserBuilder.CreateStrokeFromInkPoints(
    [new(new Point(0, 0), .2f, 12, 8, 100), new(new Point(140, 0), .8f, 24, 14, 500)],
    Matrix3x2.CreateTranslation(-35, 70)
);
var nearbyLine = eraserBuilder.CreateStrokeFromInkPoints(
    [new(new Point(-30, 95), .5f), new(new Point(95, 95), .5f)],
    Matrix3x2.Identity
);
var eraserDocument = new InkDocument();
eraserDocument.Load([originalLine, nearbyLine]);

// A single drag enters ink twice. Its fast crossing spans a sparse two-packet stroke.
eraserDocument.Erase(new Point(0, 55), new Point(0, 83), 4, segments: true);
eraserDocument.Erase(new Point(60, 55), new Point(60, 83), 4, segments: true);
eraserDocument.FinishErase();
var remnants = eraserDocument.All.Take(3).ToArray();
Check(
    eraserDocument.Count == 4
        && eraserDocument.All.Last().Value == nearbyLine
        && remnants.All(r => r.PaintOrder == remnants[0].PaintOrder),
    "one drag preserves three fragments and their original stacking order"
);
Check(
    remnants.All(r => r.Value.PointTransform == originalLine.PointTransform)
        && remnants
            .SelectMany(r => r.Value.GetInkPoints())
            .Any(p =>
                p.Pressure is > .21f and < .79f
                && p.Timestamp is > 100 and < 500
                && p.TiltX is > 12 and < 24
            ),
    "fragment boundaries interpolate transformed pressure, tilt and time"
);
Check(
    remnants.All(r =>
        !(r.Envelope.MinX < 0 && r.Envelope.MaxX > 0)
        && !(r.Envelope.MinX < 60 && r.Envelope.MaxX > 60)
    ),
    "fast sweeps leave both gaps open"
);
eraserDocument.Undo();
Check(
    eraserDocument.Count == 2
        && eraserDocument.All.First().Value == originalLine
        && !eraserDocument.CanUndo,
    "one undo restores original stroke from both cuts"
);
eraserDocument.Erase(new Point(30, -80), new Point(60, -80), 3, segments: true);
eraserDocument.FinishErase();
Check(eraserDocument.CanRedo, "an empty erase gesture preserves redo");
eraserDocument.Redo();
Check(eraserDocument.All.Take(3).SequenceEqual(remnants), "one redo restores the same fragments");
eraserDocument.Undo();
eraserDocument.Erase(new Point(1, 62), new Point(1, 98), 5);
eraserDocument.FinishErase();
Check(eraserDocument.Count == 0, "whole-stroke drag removes both strokes");
eraserDocument.Undo();
Check(eraserDocument.Count == 2, "whole-stroke drag undoes as one operation");
eraserDocument.Redo();
Check(eraserDocument.Count == 0, "whole-stroke drag redoes as one operation");
Check(ShapeSnap.Fit([new(0, 0), new(20, 1), new(42, 0)])?.Length == 2, "straight line");
Check(
    ShapeSnap.Fit([new(0, 0), new(80, 0), new(80, 40), new(0, 40), new(0, 0)])?.Length == 5,
    "rectangle"
);
Check(
    ShapeSnap.Fit([new(0, 0), new(80, 0), new(61, -10), new(80, 0), new(61, 10)])?.Length == 5,
    "arrow"
);
Check(
    ShapeSnap
        .Fit(
            Enumerable
                .Range(0, 65)
                .Select(i => new Point(
                    40 * Math.Cos(Math.Tau * i / 64),
                    40 * Math.Sin(Math.Tau * i / 64)
                ))
                .ToArray()
        )
        ?.Length == 65,
    "circle"
);
Check(ShapeSnap.Fit([new(1, 1), new(1, 1)]) == null, "stationary tap");

var doc = new InkDocument();
var builder = new InkStrokeBuilder();
builder.SetDefaultDrawingAttributes(
    new()
    {
        Size = new Size(3, 1),
        Color = Colors.RoyalBlue,
        PenTipTransform = Matrix3x2.CreateRotation(-.6f),
    }
);
var random = new Random(104);
var strokes = new List<InkStroke>();

// Ten A4-height bands, 20 lines × 8 cursive fragments per line, 48 samples per fragment.
for (int page = 0; page < 10; page++)
for (int line = 0; line < 20; line++)
for (int word = 0; word < 8; word++)
{
    double phase = random.NextDouble() * Math.Tau;
    var points = Enumerable
        .Range(0, 48)
        .Select(i => new InkPoint(
            new Point(
                16 + word * 90 + i * 1.5,
                (page * 1123) + 40 + line * 50 + Math.Sin(phase + i * .42) * 5 + random.NextDouble()
            ),
            (float)(.45 + .28 * Math.Sin(phase + i * .24) + random.NextDouble() * .12)
        ))
        .ToArray();
    strokes.Add(builder.CreateStrokeFromInkPoints(points, Matrix3x2.Identity));
}
doc.Add(strokes);
var original = doc.All.First();
var position = original.Value.BoundingRect;
doc.Replace([original], s =>
{
    s.PointTransform *= Matrix3x2.CreateTranslation(-127, 33);
    return s;
});
doc.Undo();
Check(Math.Abs(doc.All.First().Value.BoundingRect.X - position.X) < .02, "undo transform");
doc.Redo();
Check(Math.Abs(doc.All.First().Value.BoundingRect.X - position.X + 127) < .02, "redo transform");
var view = new NotebookView("Dots", false, 1.5, 23, -45);
var path = Path.Combine(Path.GetTempPath(), "fluentink-fixture-" + Guid.NewGuid() + ".fink");
try
{
    await FinkFile.SaveAsync(path, view, doc.All.Select(i => i.Value));
    long bytes = new FileInfo(path).Length;
    Console.WriteLine($"10 A4 bands, {doc.Count} strokes, 76,800 points, {bytes:N0} bytes");
    Check(bytes < 500_000, "compressed fixture <500 KB");
    var reopened = await FinkFile.ReadAsync(path);
    Check(reopened.View == view && reopened.Strokes.Count == 1600, "view/order/count round trip");
    var first = reopened.Strokes[0];
    Check(
        Math.Abs(first.BoundingRect.X - doc.All.First().Value.BoundingRect.X) < 1,
        "world geometry"
    );
    Check(
        first.DrawingAttributes.Color == Colors.RoyalBlue
            && Math.Abs(first.DrawingAttributes.PenTipTransform.M12 + .565) < .02,
        "fountain nib"
    );
    Check(
        Math.Abs(first.GetInkPoints()[9].Pressure - strokes[0].GetInkPoints()[9].Pressure) < .02,
        "pressure"
    );
    await FinkFile.SaveAsync(path, view, []);
    Check(
        (await FinkFile.ReadAsync(path)).Strokes.Count == 0,
        "atomic replacement with blank notebook"
    );
    var invalid = builder.CreateStrokeFromInkPoints(
        [new InkPoint(new Point(50_000_000, 0), .5f)],
        Matrix3x2.Identity
    );
    try
    {
        await FinkFile.SaveAsync(path, view, [invalid]);
        throw new Exception("Expected coordinate overflow");
    }
    catch (OverflowException)
    {
        Check(
            (await FinkFile.ReadAsync(path)).Strokes.Count == 0,
            "failed save preserves previous file"
        );
    }
}
finally
{
    File.Delete(path);
}

// --- v3 Verification Suite ---
var v3Passphrase = "FluentInk-v3!MậtKhẩu";
var lockedPath = Path.Combine(Path.GetTempPath(), "fluentink-v3-pass-" + Guid.NewGuid() + ".fink");
try
{
    using (var prot = FinkProtection.CreateWithSecret(v3Passphrase))
    {
        await FinkFile.SaveAsync(lockedPath, view, [originalLine], protection: prot);
    }
    Check(FinkProtection.IsProtected(lockedPath), "v3 passphrase file is protected");
    bool wrongRejected = false;
    try
    {
        using var bad = FinkProtection.Unlock(lockedPath, "wrong-passphrase-123");
    }
    catch (CryptographicException)
    {
        wrongRejected = true;
    }
    Check(wrongRejected, "v3 wrong passphrase rejected");
    using (var unlocked = FinkProtection.Unlock(lockedPath, v3Passphrase))
    {
        var reopenedLocked = await FinkFile.ReadAsync(lockedPath, unlocked);
        Check(reopenedLocked.Strokes.Count == 1, "v3 passphrase unlocks and reads notebook");
    }
    Check(FinkProtection.IsValidPin("12345678") && FinkProtection.IsValidSecret(v3Passphrase),
        "PIN and passphrase validators work");
}
finally
{
    if (File.Exists(lockedPath))
        File.Delete(lockedPath);
}

var undoDoc = new InkDocument();
for (int i = 0; i < 250; i++)
{
    undoDoc.Add([eraserBuilder.CreateStrokeFromInkPoints(
        [new(new Point(i * 4, 0), .5f), new(new Point(i * 4 + 2, 10), .5f)], Matrix3x2.Identity)]);
}
int undone = 0;
while (undoDoc.CanUndo)
{
    undoDoc.Undo();
    undone++;
}
Check(undone == InkDocument.MaxUndoSteps && undoDoc.Count == 50, "undo stack capped at 200 steps");

var layerDoc = new InkDocument();
layerDoc.Add([eraserBuilder.CreateStrokeFromInkPoints(
    [new(new Point(0, 20), .5f), new(new Point(50, 20), .5f)], Matrix3x2.Identity)]);
layerDoc.Layers.Create("Layer 2");
layerDoc.Add([eraserBuilder.CreateStrokeFromInkPoints(
    [new(new Point(0, 20), .5f), new(new Point(50, 20), .5f)], Matrix3x2.Identity)]);
layerDoc.Layers.ToggleLock(1);
Check(layerDoc.Layers.IsLocked(1) && layerDoc.Layers.Active == 0, "locking active layer switches active to unlocked");
layerDoc.Erase(new Point(25, 10), new Point(25, 30), 6, segments: false);
layerDoc.FinishErase();
Check(layerDoc.Count == 1 && layerDoc.All.Single().Layer == 1, "locked layer is skipped by eraser");
layerDoc.Layers.ToggleLock(1);
var moveMap = layerDoc.Layers.Move(1, 0);
layerDoc.RemapLayers(moveMap);
Check(layerDoc.All.Single().Layer == 0, "layer move remaps strokes");
layerDoc.Layers.Create("Layer 3");
layerDoc.Add([eraserBuilder.CreateStrokeFromInkPoints(
    [new(new Point(10, 40), .5f), new(new Point(30, 40), .5f)], Matrix3x2.Identity)]);
var mergeMap = layerDoc.Layers.MergeDown(2);
layerDoc.RemapLayers(mergeMap);
Check(layerDoc.Layers.Items.Count == 2 && layerDoc.Count == 2
    && layerDoc.All.Count(s => s.Layer == 0) == 1 && layerDoc.All.Count(s => s.Layer == 1) == 1,
    "layer merge down moves upper strokes into target layer");
var mergeMap2 = layerDoc.Layers.MergeDown(1);
layerDoc.RemapLayers(mergeMap2);
Check(layerDoc.Layers.Items.Count == 1 && layerDoc.Count == 2 && layerDoc.All.All(s => s.Layer == 0),
    "layer merge down preserves strokes on lower layer");

var v4Path = Path.Combine(Path.GetTempPath(), "fluentink-v4-" + Guid.NewGuid() + ".fink");
try
{
    var assets = new CanvasAssetStore();
    byte[] fakePng = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];
    var imgName = assets.AddImage(fakePng, ".png");
    var textObj = new CanvasObject(Guid.NewGuid(), CanvasObjectKind.Text, 40, 50, 200, 60, 0, 0, "Xin chào v3", 20, 0xFF0A193C);
    var imgObj = new CanvasObject(Guid.NewGuid(), CanvasObjectKind.Image, 100, 120, 180, 120, 0, 0, AssetName: imgName);
    var p1 = new NotebookPageData([originalLine], null, [textObj, imgObj]);
    var p2 = new NotebookPageData([nearbyLine], null, null, "Ruled");
    var v4View = new NotebookView("Dots", false, 1.0, 0, 0, null, nameof(PageFormat.Letter), 1, 2);
    await FinkFile.SaveAsync(v4Path, v4View, p1.Strokes, objects: p1.Objects, assets: assets.Items, pages: [p1, p2]);
    var reopenedV4 = await FinkFile.ReadAsync(v4Path);
    Check(
        reopenedV4.Pages is { Count: 2 }
        && reopenedV4.View.PageFormat == nameof(PageFormat.Letter)
        && reopenedV4.View.CurrentPage == 1
        && reopenedV4.Pages[0].Objects is { Count: 2 }
        && reopenedV4.Pages[1].Strokes.Count == 1
        && reopenedV4.Assets != null
        && reopenedV4.Assets[imgName].SequenceEqual(fakePng),
        "v1.4 multi-page notebook with CanvasObjects and image assets round-trip"
    );
}
finally
{
    if (File.Exists(v4Path))
        File.Delete(v4Path);
}

var orphanCache = Path.Combine(Path.GetTempPath(), "FluentInk-source-" + Guid.NewGuid().ToString("N") + ".cache");
File.WriteAllBytes(orphanCache, [1, 2, 3]);
File.SetLastWriteTimeUtc(orphanCache, DateTime.UtcNow.AddMinutes(-5));
int cleaned = PdfProjectFile.CleanupOrphanTempFiles();
Check(cleaned >= 1 && !File.Exists(orphanCache), "CleanupOrphanTempFiles removes stale orphan cache");

Check(
    !TileRenderer.ShouldAutoInvertForPaper(Color.FromArgb(255, 10, 25, 60), true, out _),
    "OLED mode preserves custom dark navy ink"
);
Check(
    TileRenderer.ShouldAutoInvertForPaper(Color.FromArgb(255, 30, 43, 48), true, out var oledMapped)
    && oledMapped == Colors.White,
    "OLED mode auto-inverts default dark ink to white"
);

// --- v3.1 Teaching Pack Suite ---
var protractor = new ProtractorGuide(new Vector2(200, 150), 100);
Check(protractor.IsNearRim(new Vector2(295, 150), 10) && !protractor.IsInsideBody(new Vector2(295, 150), 10),
    "ProtractorGuide rim vs body hit detection");
var snappedRim = protractor.SnapToRim(new Vector2(360, 220));
Check(Math.Abs(Vector2.Distance(snappedRim, protractor.Center) - 100) < .01f,
    "ProtractorGuide snaps points onto exact radius");
double snapped45 = ProtractorGuide.SnapStandardAngle(44.2 * Math.PI / 180);
Check(Math.Abs(snapped45 * 180 / Math.PI - 45) < .01, "SnapStandardAngle snaps near 45 deg");
double free37 = ProtractorGuide.SnapStandardAngle(37 * Math.PI / 180);
Check(Math.Abs(free37 * 180 / Math.PI - 37) < .01, "SnapStandardAngle leaves non-standard angles free");

foreach (var mathKind in new[]
{
    InkTemplateKind.Axes2D,
    InkTemplateKind.NumberLine,
    InkTemplateKind.RightTriangle,
    InkTemplateKind.Circle,
    InkTemplateKind.Cuboid3D,
    InkTemplateKind.Cylinder3D,
})
{
    var paths = InkTemplate.Paths(mathKind, new Point(20, 20), new Point(220, 160), 16);
    Check(paths.Length > 0 && paths.All(p => p.Length >= 2), $"Math template {mathKind} generates valid paths");
}

var chalkPath = Path.Combine(Path.GetTempPath(), "fluentink-chalk-" + Guid.NewGuid() + ".fink");
var pdfChalkOut = Path.Combine(Path.GetTempPath(), "fluentink-nb-chalk-" + Guid.NewGuid() + ".pdf");
var pdfPrintOut = Path.Combine(Path.GetTempPath(), "fluentink-nb-print-" + Guid.NewGuid() + ".pdf");
try
{
    var chalkView = new NotebookView("SchoolGrid", false, 1.0, 0, 0, null, nameof(PageFormat.A4), 0, 2, nameof(BoardColor.ChalkGreen));
    var obj1 = new CanvasObject(Guid.NewGuid(), CanvasObjectKind.Text, 50, 60, 220, 60, 0, 0, "Chalkboard v3.1", 18, 0xFF1E2B30);
    var p1 = new NotebookPageData([originalLine], null, [obj1]);
    var p2 = new NotebookPageData([nearbyLine]);
    await FinkFile.SaveAsync(chalkPath, chalkView, p1.Strokes, objects: p1.Objects, pages: [p1, p2]);
    var reopenedChalk = await FinkFile.ReadAsync(chalkPath);
    Check(reopenedChalk.View.BoardColor == nameof(BoardColor.ChalkGreen) && reopenedChalk.View.Paper == "SchoolGrid",
        "ChalkGreen board color + SchoolGrid paper round-trip");

    var nbPages = new[]
    {
        new PdfExport.NotebookPdfPage("Trang 1 / 2", PdfExportPage.A4, default, p1.Strokes, p1.Objects, null, BoardColor.ChalkGreen),
        new PdfExport.NotebookPdfPage("Trang 2 / 2", PdfExportPage.A4, default, p2.Strokes, null, null, BoardColor.ChalkGreen),
    };
    PdfExport.SaveNotebook(pdfChalkOut, nbPages, printWhite: false);
    PdfExport.SaveNotebook(pdfPrintOut, nbPages, printWhite: true);
    Check(new FileInfo(pdfChalkOut).Length > 500 && new FileInfo(pdfPrintOut).Length > 500,
        "Multi-page notebook exports to PDF with board background and print-white mode");
}
finally
{
    foreach (var f in new[] { chalkPath, pdfChalkOut, pdfPrintOut })
        if (File.Exists(f)) File.Delete(f);
}

// --- V4 4-Phase Suite: 34 InkTemplates, Rich Text CanvasObject round-trip, AudioSyncTrack ---
var allTemplates = Enum.GetValues<InkTemplateKind>();
Check(allTemplates.Length == 34, $"InkTemplateKind expanded to 34 templates (got {allTemplates.Length})");
Check((int)InkTemplateKind.Arrow == 0 && (int)InkTemplateKind.Cylinder3D == 10,
    "First 11 InkTemplateKind enum values preserved (0..10)");
foreach (var kind in allTemplates)
{
    var paths = InkTemplate.Paths(kind, new Point(20, 20), new Point(220, 160), 16);
    var cat = InkTemplate.CategoryOf(kind);
    Check(paths.Length > 0 && paths.All(p => p.Length >= 2) && Enum.IsDefined(cat),
        $"Template {kind} ({cat}) generates valid non-empty vector paths");
}

var richPath = Path.Combine(Path.GetTempPath(), "fluentink-richtext-" + Guid.NewGuid() + ".fink");
try
{
    var richObj = new CanvasObject(
        Guid.NewGuid(),
        CanvasObjectKind.Text,
        80,
        90,
        320,
        90,
        0,
        0,
        "Định lý Pytago: a² + b² = c²",
        24,
        0xFF1E2B30,
        FontFamily: "Cambria",
        Bold: true,
        Italic: true,
        Underline: true
    );
    var plainObj = new CanvasObject(
        Guid.NewGuid(),
        CanvasObjectKind.Text,
        80,
        200,
        240,
        60,
        0,
        0,
        "Plain legacy text",
        18,
        0xFF1E2B30
    );
    Check(richObj.IsValid() && plainObj.IsValid(), "Rich Text and plain CanvasObjects pass validation");
    var richView = new NotebookView("MusicStaff", false, 1.0, 0, 0, null, nameof(PageFormat.A4), 0, 1);
    var richPage = new NotebookPageData([originalLine], null, [richObj, plainObj]);
    await FinkFile.SaveAsync(richPath, richView, richPage.Strokes, objects: richPage.Objects, pages: [richPage]);
    var reopenedRich = await FinkFile.ReadAsync(richPath);
    var loadedRich = reopenedRich.Pages![0].Objects![0];
    var loadedPlain = reopenedRich.Pages![0].Objects![1];
    Check(
        reopenedRich.View.Paper == "MusicStaff"
        && loadedRich.FontFamily == "Cambria"
        && loadedRich.Bold && loadedRich.Italic && loadedRich.Underline
        && loadedPlain.FontFamily == null && !loadedPlain.Bold && !loadedPlain.Italic && !loadedPlain.Underline,
        "CanvasObject Rich Text (FontFamily/Bold/Italic/Underline) + MusicStaff paper round-trip in .fink v1.4"
    );
}
finally
{
    if (File.Exists(richPath))
        File.Delete(richPath);
}

var audioTrack = new AudioSyncTrack();
var tStart = new DateTimeOffset(2026, 4, 15, 8, 0, 0, TimeSpan.Zero);
audioTrack.AddSegment(new AudioSyncSegment("lesson-01.wav", tStart, 60_000, StartStrokeTimestamp: 1_000_000, StartOffsetMs: 0));
audioTrack.RecordAnchor(1_000_000, 0, tStart);
audioTrack.RecordAnchor(2_000_000, 10_000, tStart.AddSeconds(10));
audioTrack.RecordAnchor(4_000_000, 30_000, tStart.AddSeconds(30));
Check(Math.Abs((audioTrack.FindAudioOffsetMs(2_000_000) ?? -1) - 10_000) < 0.1,
    "AudioSyncTrack exact anchor timestamp lookup");
Check(Math.Abs((audioTrack.FindAudioOffsetMs(3_000_000) ?? -1) - 20_000) < 0.1,
    "AudioSyncTrack interpolated anchor timestamp lookup");
Check(audioTrack.FindNearestStrokeTime(29_000) == 4_000_000,
    "AudioSyncTrack FindNearestStrokeTime locates closest stroke timestamp");
var roundTrippedAudio = AudioSyncTrack.Deserialize(audioTrack.Serialize());
Check(roundTrippedAudio != null && roundTrippedAudio.HasAudio && roundTrippedAudio.Anchors.Count == 3
    && Math.Abs((roundTrippedAudio.FindAudioOffsetMs(3_000_000) ?? -1) - 20_000) < 0.1,
    "AudioSyncTrack JSON serialize/deserialize round-trip");

// --- V4.5 Deep Polish: ShapeSnap Triangle / Ellipse / LinesOnly + .fink Audio Bytes + LatexSource ---
var triPts = new List<Point>();
void AddSeg(Point a, Point b, int steps = 16)
{
    for (int i = 0; i < steps; i++)
    {
        double t = i / (double)steps;
        triPts.Add(new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t));
    }
}
AddSeg(new(100, 20), new(180, 160));
AddSeg(new(180, 160), new(20, 160));
AddSeg(new(20, 160), new(100, 20));
triPts.Add(new(100, 20));
var fittedTri = ShapeSnap.Fit(triPts);
Check(fittedTri is { Length: 4 } && ShapeSnap.Fit(triPts, linesOnly: true) == null,
    "ShapeSnap recognizes Triangle (4 closed vertices) and respects linesOnly=true");

var ellipsePts = Enumerable.Range(0, 65)
    .Select(i => new Point(200 + 120 * Math.Cos(i * Math.Tau / 64), 200 + 45 * Math.Sin(i * Math.Tau / 64)))
    .ToArray();
var fittedEllipse = ShapeSnap.Fit(ellipsePts);
Check(fittedEllipse is { Length: 65 } && ShapeSnap.Fit(ellipsePts, linesOnly: true) == null,
    "ShapeSnap recognizes wide Ellipse and respects linesOnly=true");

var linePts = Enumerable.Range(0, 20).Select(i => new Point(i * 10, i * 5)).ToArray();
Check(ShapeSnap.Fit(linePts, linesOnly: true) is { Length: 2 },
    "ShapeSnap linesOnly=true still snaps straight lines");

var audioFinkPath = Path.Combine(Path.GetTempPath(), "fluentink-audio-embed-" + Guid.NewGuid() + ".fink");
try
{
    byte[] wavSample = [0x52, 0x49, 0x46, 0x46, 36, 0, 0, 0, 0x57, 0x41, 0x56, 0x45, 1, 2, 3, 4];
    var latexImgStore = new CanvasAssetStore();
    byte[] mathPng = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 1];
    string mathAsset = latexImgStore.AddImage(mathPng, ".png");
    var mathObj = new CanvasObject(Guid.NewGuid(), CanvasObjectKind.Image, 40, 40, 160, 48, 0, 0, AssetName: mathAsset, LatexSource: @"\frac{a^2+b^2}{c}");
    var audioPage = new NotebookPageData([originalLine], null, [mathObj]);
    var audioView = new NotebookView("Dots", false, 1.0, 0, 0, null, nameof(PageFormat.Infinite), 0, 1);
    await FinkFile.SaveAsync(
        audioFinkPath,
        audioView,
        audioPage.Strokes,
        objects: audioPage.Objects,
        assets: latexImgStore.Items,
        pages: [audioPage],
        audioTrack: audioTrack,
        audioBytes: wavSample
    );
    var loadedAudioNb = await FinkFile.ReadAsync(audioFinkPath);
    Check(
        loadedAudioNb.AudioTrack is { HasAudio: true }
        && loadedAudioNb.AudioTrack.Anchors.Count == 3
        && loadedAudioNb.AudioBytes != null
        && loadedAudioNb.AudioBytes.SequenceEqual(wavSample)
        && loadedAudioNb.Pages![0].Objects![0].LatexSource == @"\frac{a^2+b^2}{c}",
        ".fink v1.4 embeds and round-trips AudioSyncTrack + WAV audio bytes + LatexSource"
    );
}
finally
{
    if (File.Exists(audioFinkPath))
        File.Delete(audioFinkPath);
}

var textPdfPath = Path.Combine(Path.GetTempPath(), "fluentink-pdftext-" + Guid.NewGuid() + ".pdf");
try
{
    using (var pdfDoc = new PdfSharp.Pdf.PdfDocument())
    {
        var page = pdfDoc.AddPage();
        var streamDict = new PdfSharp.Pdf.PdfDictionary(pdfDoc);
        streamDict.CreateStream(System.Text.Encoding.ASCII.GetBytes("BT /F1 12 Tf 72 720 Td (FluentInk Equation Search) Tj ET"));
        pdfDoc.Internals.AddObject(streamDict);
        var contents = new PdfSharp.Pdf.PdfArray(pdfDoc);
        contents.Elements.Add(streamDict.Reference!);
        page.Elements["/Contents"] = contents;
        pdfDoc.Save(textPdfPath);
    }
    var extracted = PdfTextExtractor.ExtractAllPageTexts(textPdfPath);
    Check(extracted.Length == 1 && extracted[0].Contains("FluentInk Equation Search", StringComparison.OrdinalIgnoreCase),
        "PdfTextExtractor extracts text from PDF content stream");

    var roadmapPdf = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../docs/Plan_V4/Scrible Ink và lộ trình tính năng cho FluentInk.pdf"));
    if (File.Exists(roadmapPdf))
    {
        var realExtracted = PdfTextExtractor.ExtractAllPageTexts(roadmapPdf);
        Check(realExtracted.Length == 14
            && realExtracted[0].Contains("FluentInk", StringComparison.OrdinalIgnoreCase)
            && realExtracted[0].Contains("lộ trình", StringComparison.OrdinalIgnoreCase),
            "PdfTextExtractor extracts NFC Vietnamese & clean phrases from real 14-page ToUnicode CMap PDF");
    }
}
finally
{
    if (File.Exists(textPdfPath))
        File.Delete(textPdfPath);
}
