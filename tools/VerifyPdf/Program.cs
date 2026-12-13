using System.Diagnostics;
using System.Numerics;
using System.Security.Cryptography;
using FluentInk.InkEngine;
using FluentInk.PdfEngine;
using Windows.Foundation;
using Windows.Storage.Streams;
using Windows.UI;
using Windows.UI.Input.Inking;

if (args.Length != 2)
    throw new ArgumentException("VerifyPdf input-100-pages.pdf exported.pdf");
var watch = Stopwatch.StartNew();
using var document = await PdfSource.OpenAsync(args[0]);
if (document.PageCount != 100)
    throw new InvalidDataException("Expected 100 source pages.");
Console.WriteLine($"Opened 100-page file in {watch.ElapsedMilliseconds} ms");
var sheets = new List<PdfExportPage>();
ulong largest = 0;
for (int index = 0; index < document.PageCount; index++)
{
    using var stream = new InMemoryRandomAccessStream();
    var size = await document.RenderAsync(index, stream);
    if (stream.Size == 0 || stream.Position != 0)
        throw new InvalidDataException($"Render failed on page {index + 1}.");
    largest = Math.Max(largest, stream.Size);
    bool marked = index is 0 or 24 or 49 or 74 or 99;
    sheets.Add(new(index, size, marked ? Ink(size) : []));
    if (index == 49)
        sheets.Add(new(null, PdfExportPage.A4, Ink(PdfExportPage.A4)));
    if (index == 74)
        sheets.Add(new(null, PdfExportPage.A4, []));
}
Console.WriteLine(
    $"Rendered all 100 pages sequentially in {watch.Elapsed.TotalSeconds:F2}s. Largest encoded frame {largest:N0} bytes."
);
var projectPath = Path.ChangeExtension(args[1], ".fink");
var project = new PdfProjectContent(
    Path.GetFileName(args[0]),
    50,
    sheets
        .Select(
            (p, i) =>
                new PdfProjectPage(
                    p.SourceIndex,
                    p.DisplaySize.Width,
                    p.DisplaySize.Height,
                    i is 0 or 49 or 101 ? $"Bookmark {i + 1}" : null,
                    p.Strokes
                )
        )
        .ToArray()
);
await PdfProjectFile.SaveAsync(projectPath, args[0], project);
var (asset, reopened) = await PdfProjectFile.OpenAsync(projectPath);
using var sourceAsset = asset;
if (
    reopened.CurrentPage != 50
    || reopened.Pages[50].SourceIndex != null
    || reopened.Pages[101].Bookmark != "Bookmark 102"
    || reopened.Pages.Count(p => p.Strokes.Count > 0) != 6
)
    throw new InvalidDataException("Project page order, bookmark, or ink did not round-trip.");
using (var original = File.OpenRead(args[0]))
using (var embedded = File.OpenRead(asset.SourcePath))
    if (!SHA256.HashData(original).SequenceEqual(SHA256.HashData(embedded)))
        throw new InvalidDataException("Source PDF bytes changed in the project.");

var pageInk = new InkDocument();
pageInk.Load(reopened.Pages[0].Strokes);
var pen = pageInk.All.Last();
pageInk.Replace([pen], s =>
{
    var attributes = s.DrawingAttributes;
    attributes.Color = Colors.Red;
    s.DrawingAttributes = attributes;
    return s;
});
if (pageInk.All.Last().Value.DrawingAttributes.Color != Colors.Red)
    throw new InvalidDataException("Restored pen could not be edited.");
pageInk.Undo();
if (pageInk.All.Last().Value.DrawingAttributes.Color != Colors.Crimson)
    throw new InvalidDataException("Undo failed for an edit to a restored pen.");
pageInk.Redo();
var updatedPages = reopened
    .Pages.Select(
        (p, i) => i == 0 ? p with { Strokes = pageInk.All.Select(s => s.Value).ToArray() } : p
    )
    .ToArray();
await PdfProjectFile.SaveAsync(
    projectPath,
    asset.SourcePath,
    reopened with
    {
        Pages = updatedPages,
    }
);
var (savedAsset, savedProject) = await PdfProjectFile.OpenAsync(projectPath);
using var editedSource = savedAsset;
if (savedProject.Pages[0].Strokes.Last().DrawingAttributes.Color != Colors.Red)
    throw new InvalidDataException("Edited ink did not persist on the second save.");
var edited = savedProject
    .Pages.Select(p => new PdfExportPage(p.SourceIndex, new Size(p.Width, p.Height), p.Strokes))
    .ToArray();
PdfExport.Save(savedAsset.SourcePath, args[1], edited);
Console.WriteLine(
    $"Reopened .fink with {reopened.Pages.Count} pages, matching source SHA-256 and editable ink."
);
using var exported = await PdfSource.OpenAsync(args[1]);
if (exported.PageCount != 102)
    throw new InvalidDataException("Expected 102 exported pages.");
Console.WriteLine($"Windows.Data.Pdf reopened {exported.PageCount} pages.");

var summaryPath = Path.ChangeExtension(args[1], ".summary.pdf");
await PdfExport.SaveSummaryAsync(document, summaryPath, savedProject.Pages
    .Select(p => new PdfExport.AnnotationPage(p.SourceIndex, new Size(p.Width, p.Height), p.Bookmark, p.Strokes))
    .ToArray());
using var summary = await PdfSource.OpenAsync(summaryPath);
Console.WriteLine($"Windows.Data.Pdf reopened the {summary.PageCount}-page annotation summary.");
var longSummaryPath = Path.ChangeExtension(args[1], ".summary-long.pdf");
await PdfExport.SaveSummaryAsync(document, longSummaryPath, Enumerable.Range(0, 30)
    .Select(_ => new PdfExport.AnnotationPage(null, PdfExportPage.A4, null, [sheets[0].Strokes[0]]))
    .ToArray());
using var longSummary = await PdfSource.OpenAsync(longSummaryPath);
if (longSummary.PageCount < 2)
    throw new InvalidDataException("Expected a second sheet for 30 annotation blocks.");

static InkStroke[] Ink(Size size)
{
    var builder = new InkStrokeBuilder();
    builder.SetDefaultDrawingAttributes(
        new()
        {
            Color = Colors.Gold,
            Size = new(18, 10),
            IgnorePressure = true,
            DrawAsHighlighter = true,
            PenTip = PenTipShape.Rectangle,
        }
    );
    var marker = builder.CreateStrokeFromInkPoints(
        [
            new(new(size.Width * .2, size.Height * .3), .5f),
            new(new(size.Width * .7, size.Height * .3), .5f),
        ],
        Matrix3x2.Identity
    );
    builder.SetDefaultDrawingAttributes(new() { Color = Colors.Crimson, Size = new(6, 6) });
    var pen = builder.CreateStrokeFromInkPoints(
        [
            new(new(size.Width * .2, size.Height * .5), .2f),
            new(new(size.Width * .7, size.Height * .5), .9f),
        ],
        Matrix3x2.CreateTranslation(0, (float)(size.Height * .1))
    );
    return [marker, pen];
}
