using System.Text;
using System.Numerics;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using Windows.UI.Input.Inking;

namespace FluentInk.PdfEngine;

public static partial class PdfExport
{
    private sealed record SummaryBand(Rect Region, InkStroke[] Strokes);
    private sealed record SummaryPlacement(Rect Region, int Page, string? Bookmark,
        XRect Destination, InkStroke[] Strokes);
    public sealed record AnnotationPage(int? SourceIndex, Size Size, string? Bookmark,
        IReadOnlyList<InkStroke> Strokes);

    public static async Task SaveSummaryAsync(
        PdfSource source,
        string target,
        IReadOnlyList<AnnotationPage> pages
    )
    {
        if (Path.GetFullPath(source.Path).Equals(Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
            throw new IOException("Hãy chọn tên khác để giữ nguyên tệp PDF gốc.");
        const double width = 595, height = 842, margin = 36, labelHeight = 18;
        using var document = new PdfDocument();
        document.Info.Title = "Tóm tắt chú thích PDF";
        var font = new PdfDictionary(document);
        font.Elements.SetName("/Type", "/Font");
        font.Elements.SetName("/Subtype", "/Type1");
        font.Elements.SetName("/BaseFont", "/Helvetica");
        document.Internals.AddObject(font);
        PdfPage? output = null;
        double y = margin;
        var placements = new List<SummaryPlacement>();

        void FinishSheet()
        {
            if (output == null)
                return;
            var resources = output.Elements.GetDictionary("/Resources")!;
            var fonts = resources.Elements.GetDictionary("/Font");
            if (fonts == null)
            {
                fonts = new PdfDictionary(document);
                resources.Elements["/Font"] = fonts;
            }
            fonts.Elements["/FluentInkSummary"] = font.Reference!;
            var mapped = new List<InkPlacement>(placements.Count);
            var labels = new StringBuilder();
            foreach (var item in placements)
            {
                var d = item.Destination;
                var region = item.Region;
                mapped.Add(new(new Rect(d.X, height - d.Bottom, d.Width, d.Height),
                    pt => new Vector2(
                        (float)(d.X + (pt.X - region.X) * d.Width / region.Width),
                        (float)(height - d.Y - (pt.Y - region.Y) * d.Height / region.Height)),
                    item.Strokes));
                labels.Append(FormattableString.Invariant(
                    $"q\n0 0 0 rg\nBT /FluentInkSummary 10 Tf {margin} {height - d.Y + 4:0.###} Td (Trang {item.Page}) Tj ET\nQ\n"));
                var title = $"Trang {item.Page}";
                if (!string.IsNullOrWhiteSpace(item.Bookmark))
                    title += $" - {item.Bookmark}";
                document.Outlines.Add(title, output, true);
            }
            AppendMapped(document, output, mapped, labels.ToString());
            placements.Clear();
        }

        for (int i = 0; i < pages.Count; i++)
        {
            var entry = pages[i];
            var bands = CollectBands(entry);
            if (bands.Count == 0)
                continue;
            using var pageStream = entry.SourceIndex.HasValue ? new InMemoryRandomAccessStream() : null;
            BitmapDecoder? background = null;
            if (pageStream != null)
            {
                await source.RenderForPngAsync(entry.SourceIndex!.Value, pageStream, 1.5, false);
                background = await BitmapDecoder.CreateAsync(pageStream);
            }
            for (int b = 0; b < bands.Count; b++)
            {
                var band = bands[b];
                var region = band.Region;
                double scale = Math.Min(1, Math.Min((width - 2 * margin) / region.Width, 240 / region.Height));
                double row = labelHeight + region.Height * scale + 12;
                if (output == null || y + row > height - margin)
                {
                    FinishSheet();
                    output = document.AddPage();
                    output.Width = XUnit.FromPoint(width);
                    output.Height = XUnit.FromPoint(height);
                    y = margin;
                }
                var destination = new XRect(margin, y + labelHeight, region.Width * scale, region.Height * scale);
                using (var graphics = XGraphics.FromPdfPage(output, XGraphicsPdfPageOptions.Append))
                {
                    if (background != null)
                    {
                        // WinRT renders the page with its CropBox and rotation applied.
                        // Crop that display-space image so the context and ink share coordinates.
                        using var imageStream = new InMemoryRandomAccessStream();
                        await CropSummaryImage(background, entry.Size, region, imageStream);
                        using var file = imageStream.AsStreamForRead();
                        using var image = XImage.FromStream(file);
                        graphics.DrawImage(image, destination);
                    }
                    graphics.DrawRectangle(XPens.LightGray, destination);
                }
                placements.Add(new(region, i + 1, entry.Bookmark, destination, band.Strokes));
                y += row;
            }
        }
        if (output == null)
            throw new InvalidOperationException("PDF chưa có nét viết hoặc tô sáng để tóm tắt.");
        FinishSheet();
        SaveDocument(document, target);
    }

    private static async Task CropSummaryImage(
        BitmapDecoder image, Size page, Rect region, IRandomAccessStream output)
    {
        double sx = image.PixelWidth / page.Width, sy = image.PixelHeight / page.Height;
        uint x = Math.Min(image.PixelWidth - 1, (uint)Math.Floor(region.Left * sx));
        uint y = Math.Min(image.PixelHeight - 1, (uint)Math.Floor(region.Top * sy));
        uint right = Math.Clamp((uint)Math.Ceiling(region.Right * sx), x + 1, image.PixelWidth);
        uint bottom = Math.Clamp((uint)Math.Ceiling(region.Bottom * sy), y + 1, image.PixelHeight);
        uint width = right - x, height = bottom - y;
        var pixels = await image.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore,
            new BitmapTransform { Bounds = new BitmapBounds { X = x, Y = y, Width = width, Height = height } },
            ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, output);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, width, height,
            96, 96, pixels.DetachPixelData());
        await encoder.FlushAsync();
        output.Seek(0);
    }

    private static List<SummaryBand> CollectBands(AnnotationPage page)
    {
        var extent = new Rect(0, 0, page.Size.Width, page.Size.Height);
        var hits = page.Strokes.Select(stroke =>
        {
            var bounds = stroke.BoundingRect;
            bounds.Intersect(extent);
            return (Stroke: stroke, Bounds: bounds);
        }).Where(item => !item.Bounds.IsEmpty && item.Bounds.Width > 0 && item.Bounds.Height > 0)
            .OrderBy(item => item.Bounds.Top).ToArray();
        var result = new List<SummaryBand>();
        for (int start = 0; start < hits.Length;)
        {
            var bounds = hits[start].Bounds;
            int end = start + 1;
            while (end < hits.Length && hits[end].Bounds.Top <= bounds.Bottom + 44)
                bounds.Union(hits[end++].Bounds);
            var region = new Rect(bounds.X - 16, bounds.Y - 12, bounds.Width + 32, bounds.Height + 24);
            region.Intersect(extent);
            var strokes = hits[start..end].Select(item => item.Stroke).ToArray();
            // Use document paint order even when the search bands were grouped in reading order.
            var bandStrokes = strokes.ToHashSet();
            result.Add(new(region, page.Strokes.Where(bandStrokes.Contains).ToArray()));
            start = end;
        }
        return result;
    }
}
