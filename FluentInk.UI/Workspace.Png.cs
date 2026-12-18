using System.Globalization;
using System.IO;
using FluentInk.Core;
using FluentInk.InkEngine;
using FluentInk.UI.Services;
using Microsoft.Win32;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using WpfImaging = System.Windows.Media.Imaging;
using WpfMedia = System.Windows.Media;

namespace FluentInk.UI;

internal sealed partial class Workspace
{
    private enum ExportImageFormat
    {
        Png,
        Jpg,
        Webp,
    }

    private readonly object _pngRendererLock = new();
    private TileRenderer? _sharedPngRenderer;

    private string? DefaultSaveDirectory()
    {
        var dir = _settings?.Data.DefaultFolder;
        return !string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir) ? dir : null;
    }

    // True 1-click Quick Export using remembered Export Studio preferences.
    private async void ExportPng()
    {
        if (!CanEdit)
            return;
        await Run(async () =>
        {
            double scale = _settings?.Data.LastPngScale is >= 1.0 and <= 3.0
                ? _settings.Data.LastPngScale
                : 2.0;
            bool transparent = _settings?.Data.LastPngTransparent ?? false;
            bool selectedOnly = _selected.Count > 0;

            var picker = new SaveFileDialog
            {
                Filter = Loc.T("ExportHub.PngFilter"),
                Title = CurrentProtection == null
                    ? Loc.T("ExportHub.PngTitle")
                    : Loc.T("ExportHub.UnlockedExportTitle"),
                DefaultExt = ".png",
                AddExtension = true,
                FileName = Path.GetFileNameWithoutExtension(
                    InPdf ? _pdfName : _path ?? "FluentInk"
                ),
            };
            if (DefaultSaveDirectory() is { } initDir)
                picker.InitialDirectory = initDir;

            if (picker.ShowDialog(_window) == true)
            {
                await WritePng(picker.FileName, selectedOnly, transparent, scale);
                ShowToast(
                    Loc.T("Toast.Exported"),
                    NoticeTone.Success,
                    Loc.T("Common.OpenFolder"),
                    () => ErrorDiagnostics.RevealFile(picker.FileName),
                    4200
                );
                RecordSuccessfulMilestone();
            }
        });
    }

    // Exact reflection signature preserved for VerifyRecovery --png.
    private async Task WritePng(
        string target,
        bool selectedOnly,
        bool transparent,
        double requestedScale
    )
    {
        if (!string.Equals(Path.GetExtension(target), ".png", StringComparison.OrdinalIgnoreCase))
            throw new IOException(Loc.T("ExportHub.InvalidExtension"));
        await WriteImageAsync(
            target,
            ExportImageFormat.Png,
            selectedOnly,
            transparent,
            useBoardBg: false,
            requestedScale
        );
    }

    private async Task WriteImageAsync(
        string target,
        ExportImageFormat format,
        bool selectedOnly,
        bool transparent,
        bool useBoardBg,
        double requestedScale
    )
    {
        string ext = Path.GetExtension(target).ToLowerInvariant();
        bool validExt = format switch
        {
            ExportImageFormat.Png => ext == ".png",
            ExportImageFormat.Jpg => ext is ".jpg" or ".jpeg",
            ExportImageFormat.Webp => ext == ".webp",
            _ => false,
        };
        if (!validExt)
            throw new IOException(Loc.T("ExportHub.InvalidExtension"));

        if (format == ExportImageFormat.Jpg)
            transparent = false;

        var pixels = await RenderExportBitmapAsync(selectedOnly, transparent, useBoardBg, requestedScale);

        await Task.Run(() =>
        {
            string temporary = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                if (format == ExportImageFormat.Webp)
                {
                    byte[] webpBytes = EncodeWebpLossless(pixels);
                    using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        output.Write(webpBytes, 0, webpBytes.Length);
                        output.Flush(true);
                    }
                }
                else
                {
                    var sourceBitmap = WpfImaging.BitmapSource.Create(
                        pixels.Width,
                        pixels.Height,
                        96,
                        96,
                        WpfMedia.PixelFormats.Pbgra32,
                        null,
                        pixels.PremultipliedBgra,
                        pixels.Width * 4
                    );
                    WpfImaging.BitmapEncoder encoder = format == ExportImageFormat.Jpg
                        ? new WpfImaging.JpegBitmapEncoder { QualityLevel = 92 }
                        : new WpfImaging.PngBitmapEncoder();
                    encoder.Frames.Add(WpfImaging.BitmapFrame.Create(sourceBitmap));
                    using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        encoder.Save(output);
                        output.Flush(true);
                    }
                }
                File.Move(temporary, target, overwrite: true);
            }
            finally
            {
                if (File.Exists(temporary))
                    File.Delete(temporary);
            }
        });
    }

    private async Task<InkBitmap> RenderExportBitmapAsync(
        bool selectedOnly,
        bool transparent,
        bool useBoardBg,
        double requestedScale,
        int? maxPreviewSide = null
    )
    {
        if (!double.IsFinite(requestedScale) || requestedScale <= 0)
            throw new ArgumentOutOfRangeException(nameof(requestedScale));

        var page = CurrentPageSize;
        var viewportOrigin = World(new Point(0, 0));
        var region = page is { } paper
            ? new Rect(0, 0, paper.Width, paper.Height)
            : new Rect(
                viewportOrigin.X,
                viewportOrigin.Y,
                Math.Max(1, _field.ActualWidth / _zoom),
                Math.Max(1, _field.ActualHeight / _zoom)
            );
        if (selectedOnly)
        {
            if (_selected.Count == 0)
                throw new InvalidOperationException(Loc.T("ExportHub.NoLassoError"));
            var selection = Bounds();
            region = new Rect(
                selection.X - 3,
                selection.Y - 3,
                selection.Width + 6,
                selection.Height + 6
            );
            if (page is { } clipped)
                region.Intersect(new Rect(0, 0, clipped.Width, clipped.Height));
        }
        if (region.IsEmpty || region.Width <= 0 || region.Height <= 0)
            throw new InvalidOperationException(Loc.T("ExportHub.NoRegionError"));

        double maxSide = maxPreviewSide is > 0 ? maxPreviewSide.Value : 4096.0;
        double scale = Math.Min(
            requestedScale,
            Math.Min(
                maxSide / Math.Max(region.Width, region.Height),
                Math.Sqrt(8_000_000 / (region.Width * region.Height))
            )
        );
        scale = Math.Max(0.05, scale);

        var items = selectedOnly
            ? _selected.ToArray()
            : _document.Query(
                new RBush.Envelope(region.Left, region.Top, region.Right, region.Bottom)
            );
        var strokes = InkDocument.InPaintOrder(items).Select(item => item.Value).ToArray();

        bool fillBoardColor = !InPdf && !transparent && useBoardBg && EffectiveBoardColor != BoardColor.White;
        bool renderTransparent = transparent || fillBoardColor;
        bool dark = renderTransparent && IsDarkBoard;

        var visibleObjects = selectedOnly
            ? []
            : CurrentObjects.Where(o => _document.Layers.IsVisible(o.Layer)).ToArray();
        var assets = visibleObjects.Length > 0 ? CaptureActiveAssets() : null;

        InkBitmap? pdf = null;
        Size? pdfSize = null;
        if (InPdf && _pdfPages[_pdfIndex].SourceIndex is { } source)
        {
            using var stream = new InMemoryRandomAccessStream();
            pdfSize = await _pdf!.RenderForPngAsync(source, stream, scale, transparent);
            var decoder = await BitmapDecoder.CreateAsync(stream);
            var bitmap = await decoder.GetPixelDataAsync(
                BitmapPixelFormat.Bgra8,
                BitmapAlphaMode.Premultiplied,
                new BitmapTransform(),
                ExifOrientationMode.IgnoreExifOrientation,
                ColorManagementMode.DoNotColorManage
            );
            pdf = new((int)decoder.PixelWidth, (int)decoder.PixelHeight, bitmap.DetachPixelData());
        }

        var pixels = await Task.Run(() =>
        {
            lock (_pngRendererLock)
            {
                _sharedPngRenderer ??= new TileRenderer();
                return _sharedPngRenderer.RenderBitmap(
                    region,
                    scale,
                    strokes,
                    renderTransparent,
                    dark,
                    pdf,
                    pdfSize
                );
            }
        });

        (byte R, byte G, byte B)? boardFill = fillBoardColor
            ? BoardColorInfo.SurfaceRgb(EffectiveBoardColor)
            : null;

        if (visibleObjects.Length > 0 || boardFill.HasValue)
        {
            pixels = CompositeObjectsForPng(pixels, region, scale, dark, visibleObjects, assets, boardFill);
        }

        return pixels;
    }

    private async Task<InkBitmap> RenderNotebookPageBitmapAsync(int pageIndex, bool printWhite, double requestedScale)
    {
        var p = _notebookPages[pageIndex];
        var strokes = p.Ink.CaptureVisibleStrokes().ToArray();
        var visibleObjects = p.Objects.Where(o => p.Ink.Layers.IsVisible(o.Layer)).ToArray();
        var assets = visibleObjects.Length > 0 ? CaptureActiveAssets() : null;
        var fixedSize = PageFormatSizes.SizeOf(_pageFormat);
        Rect region;
        if (fixedSize is { } fs)
        {
            region = new Rect(0, 0, fs.Width, fs.Height);
        }
        else
        {
            var rect = Rect.Empty;
            foreach (var s in strokes)
                rect.Union(s.BoundingRect);
            foreach (var o in visibleObjects)
                rect.Union(o.Bounds);
            region = rect.IsEmpty || rect.Width <= 0 || rect.Height <= 0
                ? new Rect(0, 0, PageWidth, PageHeight)
                : new Rect(rect.X - 24, rect.Y - 24, Math.Max(200, rect.Width + 48), Math.Max(200, rect.Height + 48));
        }

        double scale = Math.Min(
            requestedScale,
            Math.Min(
                3200 / Math.Max(region.Width, region.Height),
                Math.Sqrt(8_000_000 / (region.Width * region.Height))
            )
        );
        scale = Math.Max(0.1, scale);

        bool fillBoard = !printWhite && EffectiveBoardColor != BoardColor.White;
        bool dark = fillBoard && IsDarkBoard;

        var pixels = await Task.Run(() =>
        {
            lock (_pngRendererLock)
            {
                _sharedPngRenderer ??= new TileRenderer();
                return _sharedPngRenderer.RenderBitmap(
                    region,
                    scale,
                    strokes,
                    transparent: fillBoard,
                    dark: dark,
                    pdf: null,
                    pdfSize: null
                );
            }
        });

        (byte R, byte G, byte B)? boardFill = fillBoard
            ? BoardColorInfo.SurfaceRgb(EffectiveBoardColor)
            : null;
        if (visibleObjects.Length > 0 || boardFill.HasValue)
            pixels = CompositeObjectsForPng(pixels, region, scale, dark, visibleObjects, assets, boardFill);
        return pixels;
    }

    private static InkBitmap CompositeObjectsForPng(
        InkBitmap basePixels,
        Rect region,
        double scale,
        bool dark,
        CanvasObject[] objects,
        IReadOnlyDictionary<string, byte[]>? assets,
        (byte R, byte G, byte B)? boardFillRgb = null
    )
    {
        var baseBitmap = WpfImaging.BitmapSource.Create(
            basePixels.Width,
            basePixels.Height,
            96,
            96,
            WpfMedia.PixelFormats.Pbgra32,
            null,
            basePixels.PremultipliedBgra,
            basePixels.Width * 4
        );
        var visual = new WpfMedia.DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            if (boardFillRgb is { } bg)
            {
                var bgBrush = new WpfMedia.SolidColorBrush(WpfMedia.Color.FromRgb(bg.R, bg.G, bg.B));
                bgBrush.Freeze();
                dc.DrawRectangle(bgBrush, null, new System.Windows.Rect(0, 0, baseBitmap.PixelWidth, baseBitmap.PixelHeight));
            }
            dc.DrawImage(baseBitmap, new System.Windows.Rect(0, 0, baseBitmap.PixelWidth, baseBitmap.PixelHeight));
            foreach (var obj in objects)
            {
                double x = (obj.X - region.X) * scale;
                double y = (obj.Y - region.Y) * scale;
                double w = obj.Width * scale;
                double h = obj.Height * scale;
                if (obj.Kind == CanvasObjectKind.Image && obj.AssetName != null
                    && assets != null && assets.TryGetValue(obj.AssetName, out var bytes))
                {
                    var img = new WpfImaging.BitmapImage();
                    using var ms = new MemoryStream(bytes, writable: false);
                    img.BeginInit();
                    img.CacheOption = WpfImaging.BitmapCacheOption.OnLoad;
                    img.StreamSource = ms;
                    img.EndInit();
                    img.Freeze();
                    dc.DrawImage(img, new System.Windows.Rect(x, y, w, h));
                }
                else if (obj.Kind == CanvasObjectKind.Text && !string.IsNullOrEmpty(obj.Text))
                {
                    var winColor = Windows.UI.Color.FromArgb(
                        (byte)(obj.ColorArgb >> 24),
                        (byte)(obj.ColorArgb >> 16),
                        (byte)(obj.ColorArgb >> 8),
                        (byte)obj.ColorArgb
                    );
                    if (TileRenderer.ShouldAutoInvertForPaper(winColor, dark, out var mapped))
                        winColor = mapped;
                    var wpfBrush = new WpfMedia.SolidColorBrush(
                        WpfMedia.Color.FromArgb(winColor.A, winColor.R, winColor.G, winColor.B));
                    wpfBrush.Freeze();
                    var typeface = new WpfMedia.Typeface(
                        new WpfMedia.FontFamily(string.IsNullOrWhiteSpace(obj.FontFamily) ? "Segoe UI" : obj.FontFamily),
                        obj.Italic ? System.Windows.FontStyles.Italic : System.Windows.FontStyles.Normal,
                        obj.Bold ? System.Windows.FontWeights.Bold : System.Windows.FontWeights.Normal,
                        System.Windows.FontStretches.Normal
                    );
                    var formatted = new WpfMedia.FormattedText(
                        obj.Text,
                        CultureInfo.CurrentUICulture,
                        System.Windows.FlowDirection.LeftToRight,
                        typeface,
                        obj.FontSize * scale,
                        wpfBrush,
                        1.0
                    )
                    {
                        MaxTextWidth = Math.Max(1, w - 8 * scale),
                        MaxTextHeight = Math.Max(1, h - 4 * scale),
                    };
                    if (obj.Underline)
                        formatted.SetTextDecorations(System.Windows.TextDecorations.Underline);
                    dc.DrawText(formatted, new System.Windows.Point(x + 4 * scale, y + 2 * scale));
                }
            }
        }
        var target = new WpfImaging.RenderTargetBitmap(
            basePixels.Width,
            basePixels.Height,
            96,
            96,
            WpfMedia.PixelFormats.Pbgra32
        );
        target.Render(visual);
        int stride = basePixels.Width * 4;
        var outPixels = new byte[stride * basePixels.Height];
        target.CopyPixels(outPixels, stride, 0);
        return new InkBitmap(basePixels.Width, basePixels.Height, outPixels);
    }

    // Pure managed RFC 9649 WebP Lossless (VP8L) encoder with full alpha support and zero dependencies.
    private static byte[] EncodeWebpLossless(InkBitmap pixels)
    {
        int w = pixels.Width;
        int h = pixels.Height;
        if (w <= 0 || h <= 0 || w > 16384 || h > 16384)
            throw new ArgumentOutOfRangeException(nameof(pixels));

        // Precompute 8-bit bit-reversal table for canonical 8-bit VP8L Huffman codes.
        Span<byte> rev8 = stackalloc byte[256];
        for (int i = 0; i < 256; i++)
        {
            int r = 0;
            for (int b = 0; b < 8; b++)
                r = (r << 1) | ((i >> b) & 1);
            rev8[i] = (byte)r;
        }

        using var payload = new MemoryStream(w * h * 4 + 256);
        ulong bitBuf = 0;
        int bitCount = 0;

        void WriteBits(uint value, int count)
        {
            bitBuf |= (ulong)value << bitCount;
            bitCount += count;
            while (bitCount >= 8)
            {
                payload.WriteByte((byte)(bitBuf & 0xFF));
                bitBuf >>= 8;
                bitCount -= 8;
            }
        }

        void WriteFlat256Code(int alphabetSize)
        {
            // Normal prefix code: is_simple = 0
            WriteBits(0, 1);
            // kCodeLengthCodeOrder = {17,18,0,1,2,3,4,5,6,7,8,...}: index 10 is symbol 8 => num_code_lengths = 11
            WriteBits(11 - 4, 4);
            // Code-length alphabet: symbol 0 (idx 2) = len 1 -> bit '0', symbol 8 (idx 10) = len 1 -> bit '1'
            for (int i = 0; i < 11; i++)
                WriteBits(i is 2 or 10 ? 1u : 0u, 3);
            // use_max_symbol = 0
            WriteBits(0, 1);
            // First 256 symbols have code length 8 (bit '1'), remaining symbols have code length 0 (bit '0')
            for (int s = 0; s < 256; s++)
                WriteBits(1, 1);
            for (int s = 256; s < alphabetSize; s++)
                WriteBits(0, 1);
        }

        // VP8L signature + header
        WriteBits(0x2F, 8);
        WriteBits((uint)(w - 1), 14);
        WriteBits((uint)(h - 1), 14);
        WriteBits(1, 1); // alpha_is_used = true
        WriteBits(0, 3); // version_number = 0
        WriteBits(0, 1); // transform_present = false
        WriteBits(0, 1); // color_cache_present = false
        WriteBits(0, 1); // meta_prefix_codes_present = false

        // 5 prefix code groups: Green(280), Red(256), Blue(256), Alpha(256), Distance(40)
        WriteFlat256Code(280);
        WriteFlat256Code(256);
        WriteFlat256Code(256);
        WriteFlat256Code(256);
        // Distance: simple 1-symbol code (symbol 0)
        WriteBits(1, 1); // is_simple = 1
        WriteBits(0, 1); // num_symbols - 1 = 0
        WriteBits(0, 1); // is_first_8bits = 0
        WriteBits(0, 1); // symbol0 = 0

        // Unpremultiply BGRA pixels and emit G, R, B, A
        byte[] src = pixels.PremultipliedBgra;
        int totalPixels = w * h;
        for (int i = 0; i < totalPixels; i++)
        {
            int o = i * 4;
            byte pb = src[o];
            byte pg = src[o + 1];
            byte pr = src[o + 2];
            byte a = src[o + 3];
            byte r, g, b;
            if (a == 0)
            {
                r = g = b = 0;
            }
            else if (a == 255)
            {
                r = pr;
                g = pg;
                b = pb;
            }
            else
            {
                r = (byte)Math.Min(255, (pr * 255 + (a >> 1)) / a);
                g = (byte)Math.Min(255, (pg * 255 + (a >> 1)) / a);
                b = (byte)Math.Min(255, (pb * 255 + (a >> 1)) / a);
            }
            WriteBits(rev8[g], 8);
            WriteBits(rev8[r], 8);
            WriteBits(rev8[b], 8);
            WriteBits(rev8[a], 8);
        }

        if (bitCount > 0)
            payload.WriteByte((byte)(bitBuf & 0xFF));

        byte[] vp8l = payload.ToArray();
        int pad = vp8l.Length & 1;
        uint riffSize = (uint)(4 + 8 + vp8l.Length + pad);

        using var riff = new MemoryStream(12 + 8 + vp8l.Length + pad);
        using (var bw = new BinaryWriter(riff, System.Text.Encoding.ASCII, leaveOpen: true))
        {
            bw.Write("RIFF"u8);
            bw.Write(riffSize);
            bw.Write("WEBP"u8);
            bw.Write("VP8L"u8);
            bw.Write((uint)vp8l.Length);
            bw.Write(vp8l);
            if (pad != 0)
                bw.Write((byte)0);
        }
        return riff.ToArray();
    }
}
