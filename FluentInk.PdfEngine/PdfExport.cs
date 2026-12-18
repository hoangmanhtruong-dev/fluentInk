using System.Numerics;
using System.Text;
using FluentInk.Core;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.Input.Inking;

namespace FluentInk.PdfEngine;

public sealed record PdfExportPage(
    int? SourceIndex,
    Size DisplaySize,
    IReadOnlyList<InkStroke> Strokes,
    int ExtraRotation = 0,
    IReadOnlyList<CanvasObject>? Objects = null,
    IReadOnlyDictionary<string, byte[]>? Assets = null
)
{
    public static Size A4 => new(210 * 96 / 25.4, 297 * 96 / 25.4);
}

public static partial class PdfExport
{
    private static readonly object FontLock = new();
    private static bool _fontResolverConfigured;

    public sealed record CanvasPage(
        string Title,
        Rect Region,
        IReadOnlyList<InkStroke> Strokes,
        IReadOnlyList<CanvasObject>? Objects = null,
        IReadOnlyDictionary<string, byte[]>? Assets = null
    );

    public sealed record NotebookPdfPage(
        string Title,
        Size PageSize,
        Point Origin,
        IReadOnlyList<InkStroke> Strokes,
        IReadOnlyList<CanvasObject>? Objects = null,
        IReadOnlyDictionary<string, byte[]>? Assets = null,
        BoardColor Background = BoardColor.White
    );

    public static void SaveNotebook(
        string target,
        IReadOnlyList<NotebookPdfPage> pages,
        bool printWhite = false
    )
    {
        if (pages.Count == 0)
            throw new InvalidDataException("Không có trang để xuất.");
        EnsureFontResolver();
        using var document = new PdfDocument();
        document.Options.ColorMode = PdfColorMode.Undefined;
        foreach (var item in pages)
        {
            var page = document.AddPage();
            page.Width = XUnit.FromPoint(Math.Max(72, item.PageSize.Width * .75));
            page.Height = XUnit.FromPoint(Math.Max(72, item.PageSize.Height * .75));
            var bg = printWhite ? BoardColor.White : item.Background;
            bool darkPaper = BoardColorInfo.IsDark(bg);
            (byte R, byte G, byte B)? fillRgb = bg == BoardColor.White ? null : BoardColorInfo.SurfaceRgb(bg);
            Append(
                document,
                page,
                new PdfExportPage(
                    null,
                    item.PageSize,
                    item.Strokes,
                    0,
                    item.Objects,
                    item.Assets
                ),
                item.Origin,
                darkPaper,
                fillRgb
            );
            document.Outlines.Add(item.Title, page, true);
        }
        SaveDocument(document, target);
    }

    private static void EnsureFontResolver()
    {
        if (_fontResolverConfigured)
            return;
        lock (FontLock)
        {
            if (_fontResolverConfigured)
                return;
            if (GlobalFontSettings.FontResolver == null)
                GlobalFontSettings.FontResolver = new WindowsFontResolver();
            _fontResolverConfigured = true;
        }
    }

    private sealed class WindowsFontResolver : IFontResolver
    {
        private static readonly string FontsDir = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);

        public FontResolverInfo? ResolveTypeface(string familyName, bool bold, bool italic)
        {
            string key = (bold, italic) switch
            {
                (true, true) => "segoeuiz.ttf",
                (true, false) => "segoeuib.ttf",
                (false, true) => "segoeuii.ttf",
                _ => "segoeui.ttf",
            };
            if (!File.Exists(Path.Combine(FontsDir, key)))
                key = "arial.ttf";
            return new FontResolverInfo(key);
        }

        public byte[]? GetFont(string faceName)
        {
            var path = Path.Combine(FontsDir, Path.GetFileName(faceName));
            if (!File.Exists(path))
                path = Path.Combine(FontsDir, "arial.ttf");
            return File.Exists(path) ? File.ReadAllBytes(path) : null;
        }
    }

    public static void SaveCanvas(
        string target,
        IReadOnlyList<CanvasPage> frames,
        bool darkPaper = false
    )
    {
        if (frames.Count == 0)
            throw new InvalidDataException("Không có khung để xuất.");
        EnsureFontResolver();
        using var document = new PdfDocument();
        document.Options.ColorMode = PdfColorMode.Undefined;
        foreach (var frame in frames)
        {
            var page = document.AddPage();
            page.Width = XUnit.FromPoint(720);
            page.Height = XUnit.FromPoint(405);
            Append(
                document,
                page,
                new PdfExportPage(
                    null,
                    new Size(frame.Region.Width, frame.Region.Height),
                    frame.Strokes,
                    0,
                    frame.Objects,
                    frame.Assets
                ),
                new Point(frame.Region.X, frame.Region.Y),
                darkPaper
            );
            document.Outlines.Add(frame.Title, page, true);
        }
        SaveDocument(document, target);
    }

    public static void Save(string source, string target, IReadOnlyList<PdfExportPage> pages)
    {
        if (
            string.Equals(
                Path.GetFullPath(source),
                Path.GetFullPath(target),
                StringComparison.OrdinalIgnoreCase
            )
        )
            throw new IOException("Hãy chọn tên khác để giữ nguyên tệp PDF gốc.");
        using var input = File.OpenRead(source);
        Save(input, target, pages);
    }

    public static void Save(Stream source, string target, IReadOnlyList<PdfExportPage> pages)
    {
        EnsureFontResolver();
        using var document = PdfReader.Open(source, PdfDocumentOpenMode.Modify);
        document.Options.ColorMode = PdfColorMode.Undefined;
        if (
            !pages
                .Where(p => p.SourceIndex.HasValue)
                .Select(p => p.SourceIndex!.Value)
                .SequenceEqual(Enumerable.Range(0, document.PageCount))
        )
            throw new InvalidDataException("Thứ tự các trang gốc không hợp lệ.");
        for (int i = 0; i < pages.Count; i++)
        {
            var edit = pages[i];
            var page = edit.SourceIndex.HasValue ? document.Pages[i] : document.Pages.Insert(i);
            if (!edit.SourceIndex.HasValue)
            {
                page.Width = XUnit.FromPoint(edit.DisplaySize.Width * .75);
                page.Height = XUnit.FromPoint(edit.DisplaySize.Height * .75);
            }
            if (edit.ExtraRotation != 0)
                page.Rotate = ((page.Rotate + edit.ExtraRotation) % 360 + 360) % 360;
            if (edit.Strokes.Count > 0 || edit.Objects is { Count: > 0 })
                Append(document, page, edit);
        }
        SaveDocument(document, target);
    }

    private static void SaveDocument(PdfDocument document, string target)
    {
        string temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (
                var file = new FileStream(
                    temp,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None
                )
            )
            {
                document.Save(file, false);
                file.Flush(true);
            }
            File.Move(temp, target, true);
        }
        finally
        {
            if (File.Exists(temp))
                File.Delete(temp);
        }
    }

    private static void Append(
        PdfDocument document,
        PdfPage page,
        PdfExportPage edit,
        Point origin = default,
        bool? canvasDark = null,
        (byte R, byte G, byte B)? backgroundRgb = null
    )
    {
        var media = page.MediaBox;
        var crop = page.HasCropBox ? page.CropBox : media;
        double left = Math.Max(media.X1, crop.X1),
            bottom = Math.Max(media.Y1, crop.Y1);
        double width = Math.Min(media.X2, crop.X2) - left,
            height = Math.Min(media.Y2, crop.Y2) - bottom;
        if (
            width <= 0
            || height <= 0
            || edit.DisplaySize.Width <= 0
            || edit.DisplaySize.Height <= 0
        )
            throw new InvalidDataException("Vùng hiển thị PDF không hợp lệ.");
        int rotation = (page.Rotate % 360 + 360) % 360;
        Vector2 Transform(Vector2 dip)
        {
            double u = (dip.X - origin.X) / edit.DisplaySize.Width,
                v = (dip.Y - origin.Y) / edit.DisplaySize.Height;
            (double x, double y) = rotation switch
            {
                90 => (v, u),
                180 => (1 - u, v),
                270 => (1 - v, 1 - u),
                _ => (u, 1 - v),
            };
            return new((float)(left + x * width), (float)(bottom + y * height));
        }

        AppendMapped(document, page, [new(new Rect(left, bottom, width, height),
            Transform, edit.Strokes, canvasDark, backgroundRgb)]);

        if (edit.Objects is { Count: > 0 })
            AppendObjects(page, edit, Transform, canvasDark);
    }

    private static void AppendObjects(
        PdfPage page,
        PdfExportPage edit,
        Func<Vector2, Vector2> transform,
        bool? canvasDark
    )
    {
        double pageHeightPt = page.Height.Point;
        Vector2 ToXGraphics(Vector2 dip)
        {
            var pdfPt = transform(dip);
            return new(pdfPt.X, (float)(pageHeightPt - pdfPt.Y));
        }

        using var graphics = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append);
        foreach (var obj in edit.Objects!)
        {
            var state = graphics.Save();
            try
            {
                var p0 = ToXGraphics(new((float)obj.X, (float)obj.Y));
                var px = ToXGraphics(new((float)(obj.X + obj.Width), (float)obj.Y));
                var py = ToXGraphics(new((float)obj.X, (float)(obj.Y + obj.Height)));
                var ux = (px - p0) / (float)obj.Width;
                var uy = (py - p0) / (float)obj.Height;
                var matrix = new XMatrix(ux.X, ux.Y, uy.X, uy.Y, p0.X, p0.Y);
                graphics.MultiplyTransform(matrix);
                if (obj.Rotation != 0)
                {
                    graphics.TranslateTransform(obj.Width / 2, obj.Height / 2);
                    graphics.RotateTransform(obj.Rotation);
                    graphics.TranslateTransform(-obj.Width / 2, -obj.Height / 2);
                }

                if (obj.Kind == CanvasObjectKind.Image && obj.AssetName != null
                    && edit.Assets != null && edit.Assets.TryGetValue(obj.AssetName, out var bytes))
                {
                    using var ms = new MemoryStream(bytes, writable: false);
                    using var img = XImage.FromStream(ms);
                    graphics.DrawImage(img, new XRect(0, 0, obj.Width, obj.Height));
                }
                else if (obj.Kind == CanvasObjectKind.Text && !string.IsNullOrEmpty(obj.Text))
                {
                    byte a = (byte)(obj.ColorArgb >> 24);
                    byte r = (byte)(obj.ColorArgb >> 16);
                    byte g = (byte)(obj.ColorArgb >> 8);
                    byte b = (byte)obj.ColorArgb;
                    bool isDefaultDark = r <= 35 && g <= 48 && b <= 52
                        && Math.Abs(r - g) <= 20 && Math.Abs(g - b) <= 20;
                    if (canvasDark == true && isDefaultDark)
                        (r, g, b) = (255, 255, 255);
                    else if (canvasDark == false && r == 255 && g == 255 && b == 255)
                        (r, g, b) = (30, 43, 48);

                    var font = new XFont("Segoe UI", obj.FontSize, XFontStyleEx.Regular);
                    var brush = new XSolidBrush(XColor.FromArgb(a, r, g, b));
                    double y = 0;
                    double lineHeight = obj.FontSize * 1.28;
                    foreach (var line in obj.Text.Replace("\r\n", "\n").Split('\n'))
                    {
                        if (y + obj.FontSize > obj.Height)
                            break;
                        graphics.DrawString(line, font, brush, new XRect(4, y + 2, obj.Width - 8, lineHeight), XStringFormats.TopLeft);
                        y += lineHeight;
                    }
                }
            }
            finally
            {
                graphics.Restore(state);
            }
        }
    }

    private sealed record InkPlacement(Rect Clip, Func<Vector2, Vector2> Transform,
        IReadOnlyList<InkStroke> Strokes, bool? DarkPaper = null, (byte R, byte G, byte B)? BackgroundRgb = null);

    private static void AppendMapped(PdfDocument document, PdfPage page,
        IReadOnlyList<InkPlacement> placements, string labels = "")
    {
        var resources = page.Elements.GetDictionary("/Resources");
        if (resources == null)
        {
            resources = new PdfDictionary(document);
            page.Elements["/Resources"] = resources;
        }
        var states = resources.Elements.GetDictionary("/ExtGState");
        if (states == null)
        {
            states = new PdfDictionary(document);
            resources.Elements["/ExtGState"] = states;
        }
        var names = new Dictionary<double, string>();
        string Alpha(double opacity)
        {
            if (names.TryGetValue(opacity, out var existing))
                return existing;
            string name;
            int suffix = names.Count;
            do
            {
                name = $"/FluentInk{suffix++}";
            } while (states.Elements.ContainsKey(name));
            var state = new PdfDictionary(document);
            state.Elements.SetName("/Type", "/ExtGState");
            state.Elements.SetReal("/ca", opacity);
            states.Elements[name] = state;
            names.Add(opacity, name);
            return name;
        }

        var streams = new PdfArray(document);
        void AddStream(string operators)
        {
            var stream = new PdfDictionary(document);
            stream.CreateStream(Encoding.ASCII.GetBytes(operators));
            document.Internals.AddObject(stream);
            streams.Elements.Add(stream.Reference!);
        }

        var original = page.Contents.Elements;
        var content = new StringBuilder();
        if (original.Count != 0)
        {
            // Bracket the original operators without modifying potentially shared streams.
            AddStream("q\n");
            foreach (var item in original)
                streams.Elements.Add(item);
            content.AppendLine("Q");
        }
        foreach (var (clip, transform, strokes, canvasDark, backgroundRgb) in placements)
        {
            var (left, bottom, width, height) = (clip.X, clip.Y, clip.Width, clip.Height);
            content.AppendLine("q");
            content.Append(
                FormattableString.Invariant(
                    $"{left:0.###} {bottom:0.###} {width:0.###} {height:0.###} re W n\n"
                )
            );
            if (backgroundRgb is { } bg)
                content.Append(
                    FormattableString.Invariant(
                        $"{bg.R / 255.0:0.####} {bg.G / 255.0:0.####} {bg.B / 255.0:0.####} rg\n{left:0.###} {bottom:0.###} {width:0.###} {height:0.###} re f\n"
                    )
                );
            else if (canvasDark == true)
                content.Append(
                    FormattableString.Invariant(
                        $"0 0 0 rg\n{left:0.###} {bottom:0.###} {width:0.###} {height:0.###} re f\n"
                    )
                );
            foreach (var stroke in strokes.OrderByDescending(s => s.DrawingAttributes.DrawAsHighlighter))
            {
                var attr = stroke.DrawingAttributes;
                var color = attr.Color;
                if (!attr.DrawAsHighlighter)
                {
                    bool isDefaultDark = color.R <= 35 && color.G <= 48 && color.B <= 52
                        && Math.Abs(color.R - color.G) <= 20 && Math.Abs(color.G - color.B) <= 20;
                    if (canvasDark == true && isDefaultDark)
                        color = Colors.White;
                    if (canvasDark == false && color.R == 255 && color.G == 255 && color.B == 255)
                        color = Color.FromArgb(255, 30, 43, 48);
                }
                content.Append(Alpha(attr.DrawAsHighlighter ? .6 : color.A / 255.0)).AppendLine(" gs");
                content.Append(
                    FormattableString.Invariant(
                        $"{color.R / 255.0:0.####} {color.G / 255.0:0.####} {color.B / 255.0:0.####} rg\n"
                    )
                );
                VectorInk.Append(content, stroke, transform);
            }
            content.AppendLine("Q");
        }
        content.Append(labels);
        AddStream(content.ToString());
        page.Elements["/Contents"] = streams;
    }
}
