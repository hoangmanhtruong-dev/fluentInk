using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FluentInk.Core;
using FluentInk.InkEngine;
using FluentInk.PdfEngine;
using Windows.Storage.Streams;
using IOPath = System.IO.Path;

namespace FluentInk.UI.Services;

internal sealed class LibraryThumbnailCache
{
    private const int ThumbWidth = 240;
    private const int ThumbHeight = 150;
    private const int MaxCachedFiles = 200;
    private static readonly SemaphoreSlim RenderGate = new(1, 1);
    private readonly string _thumbsDir;

    public LibraryThumbnailCache(string libraryFolder)
    {
        _thumbsDir = IOPath.Combine(libraryFolder, "thumbs");
    }

    public string? TryGetCachedPath(string docPath)
    {
        if (string.IsNullOrWhiteSpace(docPath) || !File.Exists(docPath))
            return null;
        string path = CacheFilePath(docPath);
        return File.Exists(path) ? path : null;
    }

    public void SaveThumbnail(string docPath, byte[] pngBytes)
    {
        if (string.IsNullOrWhiteSpace(docPath) || pngBytes.Length == 0)
            return;
        try
        {
            Directory.CreateDirectory(_thumbsDir);
            string dest = CacheFilePath(docPath);
            string temp = dest + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllBytes(temp, pngBytes);
            File.Move(temp, dest, overwrite: true);
            PruneOldThumbnails();
        }
        catch { }
    }

    public async Task<string?> EnsureThumbnailAsync(string docPath, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(docPath) || !File.Exists(docPath))
            return null;

        string cached = CacheFilePath(docPath);
        if (File.Exists(cached))
            return cached;

        ct.ThrowIfCancellationRequested();
        await RenderGate.WaitAsync(ct);
        try
        {
            if (File.Exists(cached))
                return cached;
            ct.ThrowIfCancellationRequested();
            string ext = IOPath.GetExtension(docPath).ToLowerInvariant();
            if (ext == ".pdf")
            {
                try
                {
                    using var source = await PdfSource.OpenAsync(docPath, allowDelete: true);
                    using var ms = new MemoryStream();
                    using var ras = ms.AsRandomAccessStream();
                    await source.RenderThumbnailAsync(0, ras, ct);
                    byte[] bytes = ms.ToArray();
                    if (bytes.Length > 0)
                    {
                        SaveThumbnail(docPath, bytes);
                        return cached;
                    }
                }
                catch (OperationCanceledException) { throw; }
                catch { return null; }
            }
            else if (ext == ".fink")
            {
                try
                {
                    if (FinkProtection.IsProtected(docPath))
                        return null;
                    var nb = await FinkFile.ReadAsync(docPath);
                    ct.ThrowIfCancellationRequested();
                    byte[] png = await RenderNotebookThumbnailOnStaAsync(nb);
                    if (png.Length > 0)
                    {
                        SaveThumbnail(docPath, png);
                        return cached;
                    }
                }
                catch (OperationCanceledException) { throw; }
                catch { return null; }
            }
            return null;
        }
        finally
        {
            RenderGate.Release();
        }
    }

    public static byte[] RenderNotebookThumbnailPng(Notebook nb)
    {
        var boardColor = BoardColor.White;
        if (!string.IsNullOrWhiteSpace(nb.View.BoardColor)
            && Enum.TryParse<BoardColor>(nb.View.BoardColor, out var parsedBoard))
            boardColor = parsedBoard;
        else if (string.Equals(nb.View.Paper, nameof(Paper.Oled), StringComparison.OrdinalIgnoreCase))
            boardColor = BoardColor.OledBlack;

        var rgb = BoardColorInfo.SurfaceRgb(boardColor);
        var bgBrush = new SolidColorBrush(Color.FromRgb(rgb.R, rgb.G, rgb.B));
        bgBrush.Freeze();

        var strokes = nb.Pages is { Count: > 0 } ? nb.Pages[0].Strokes : nb.Strokes;
        var objects = nb.Pages is { Count: > 0 } ? nb.Pages[0].Objects : nb.Objects;

        double minX = double.MaxValue, minY = double.MaxValue;
        double maxX = double.MinValue, maxY = double.MinValue;
        bool hasBounds = false;

        foreach (var s in strokes.Take(600))
        {
            var r = s.BoundingRect;
            if (r.Width < 0 || r.Height < 0) continue;
            minX = Math.Min(minX, r.Left);
            minY = Math.Min(minY, r.Top);
            maxX = Math.Max(maxX, r.Right);
            maxY = Math.Max(maxY, r.Bottom);
            hasBounds = true;
        }
        if (objects != null)
        {
            foreach (var o in objects.Take(60))
            {
                minX = Math.Min(minX, o.X);
                minY = Math.Min(minY, o.Y);
                maxX = Math.Max(maxX, o.X + o.Width);
                maxY = Math.Max(maxY, o.Y + o.Height);
                hasBounds = true;
            }
        }

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(bgBrush, null, new Rect(0, 0, ThumbWidth, ThumbHeight));
            if (hasBounds)
            {
                double pad = 24;
                minX -= pad; minY -= pad; maxX += pad; maxY += pad;
                double w = Math.Max(120, maxX - minX);
                double h = Math.Max(80, maxY - minY);
                double scale = Math.Min((ThumbWidth - 16) / w, (ThumbHeight - 16) / h);
                double ox = (ThumbWidth - w * scale) / 2 - minX * scale;
                double oy = (ThumbHeight - h * scale) / 2 - minY * scale;

                if (objects != null)
                {
                    var cardBrush = new SolidColorBrush(Color.FromArgb(40, 0, 134, 120));
                    var cardPen = new Pen(new SolidColorBrush(Color.FromArgb(140, 0, 134, 120)), 1);
                    cardBrush.Freeze();
                    cardPen.Freeze();
                    foreach (var o in objects.Take(60))
                        dc.DrawRectangle(cardBrush, cardPen, new Rect(o.X * scale + ox, o.Y * scale + oy, Math.Max(4, o.Width * scale), Math.Max(4, o.Height * scale)));
                }

                foreach (var s in strokes.Take(600))
                {
                    var pts = s.GetInkPoints();
                    if (pts.Count < 2) continue;
                    var da = s.DrawingAttributes;
                    byte a = da.DrawAsHighlighter ? (byte)110 : da.Color.A;
                    var penColor = Color.FromArgb(a, da.Color.R, da.Color.G, da.Color.B);
                    var pen = new Pen(new SolidColorBrush(penColor), Math.Clamp(Math.Max(da.Size.Width, 1.5) * scale, 1.0, 6.0))
                    {
                        StartLineCap = PenLineCap.Round,
                        EndLineCap = PenLineCap.Round,
                        LineJoin = PenLineJoin.Round,
                    };
                    pen.Freeze();
                    var geo = new StreamGeometry();
                    using (var gc = geo.Open())
                    {
                        int step = pts.Count > 120 ? Math.Max(1, pts.Count / 60) : 1;
                        var m = s.PointTransform;
                        var p0 = System.Numerics.Vector2.Transform(new((float)pts[0].Position.X, (float)pts[0].Position.Y), m);
                        gc.BeginFigure(new Point(p0.X * scale + ox, p0.Y * scale + oy), false, false);
                        for (int i = step; i < pts.Count; i += step)
                        {
                            var pt = System.Numerics.Vector2.Transform(new((float)pts[i].Position.X, (float)pts[i].Position.Y), m);
                            gc.LineTo(new Point(pt.X * scale + ox, pt.Y * scale + oy), true, false);
                        }
                    }
                    geo.Freeze();
                    dc.DrawGeometry(null, pen, geo);
                }
            }
        }

        var rtb = new RenderTargetBitmap(ThumbWidth, ThumbHeight, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        rtb.Freeze();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }

    private static Task<byte[]> RenderNotebookThumbnailOnStaAsync(Notebook nb)
    {
        if (Application.Current?.Dispatcher is { } dispatcher && !dispatcher.HasShutdownStarted)
            return dispatcher.InvokeAsync(() => RenderNotebookThumbnailPng(nb)).Task;
        return Task.FromResult<byte[]>([]);
    }

    private string CacheFilePath(string docPath)
    {
        long ticks = 0;
        try { ticks = File.GetLastWriteTimeUtc(docPath).Ticks; } catch { }
        string key = $"{IOPath.GetFullPath(docPath).ToUpperInvariant()}|{ticks}";
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(key));
        string hex = Convert.ToHexString(hash)[..20];
        return IOPath.Combine(_thumbsDir, $"{hex}.png");
    }

    private void PruneOldThumbnails()
    {
        try
        {
            var files = new DirectoryInfo(_thumbsDir).GetFiles("*.png");
            if (files.Length <= MaxCachedFiles)
                return;
            foreach (var f in files.OrderBy(f => f.LastAccessTimeUtc).Take(files.Length - MaxCachedFiles))
                f.Delete();
        }
        catch { }
    }
}
