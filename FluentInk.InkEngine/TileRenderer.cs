using System.Runtime.InteropServices;
using SharpDX.Direct3D;
using SharpDX.Direct3D11;
using SharpDX.Mathematics.Interop;
using Windows.Foundation;
using Windows.UI.Input.Inking;
using Windows.UI.Xaml.Media.Imaging;
using WinRT;
using D2D = SharpDX.Direct2D1;

namespace FluentInk.InkEngine;

public sealed record InkBitmap(int Width, int Height, byte[] PremultipliedBgra);

[
    ComImport,
    Guid("54298223-41e1-4a41-9c08-02e8256864a1"),
    InterfaceType(ComInterfaceType.InterfaceIsIUnknown)
]
internal interface ISurfaceNative
{
    void SetDevice(nint device);
    void BeginDraw(in RawRectangle rect, in Guid iid, out nint context, out RawPoint offset);
    void EndDraw();
}

[
    ComImport,
    Guid("407fb1de-f85a-4150-97cf-b7fb274fb4f8"),
    InterfaceType(ComInterfaceType.InterfaceIsIUnknown)
]
internal interface IInkRenderer
{
    void Draw(nint context, nint strokes, [MarshalAs(UnmanagedType.Bool)] bool highContrast);
}

public sealed class InkTile : IDisposable
{
    public SurfaceImageSource Source { get; } =
        new(TileRenderer.Pixels, TileRenderer.Pixels, false);
    internal ISurfaceNative Surface { get; }

    internal InkTile(nint device)
    {
        Surface = Source.As<ISurfaceNative>();
        Surface.SetDevice(device);
    }

    public void Dispose()
    {
        // The image has been removed from the XAML tree before releasing its backing store.
        Surface.SetDevice(0);
        Marshal.ReleaseComObject(Surface);
    }
}

public sealed class GraphicsDeviceLostException(string message, Exception innerException)
    : Exception(message, innerException);

public sealed class TileRenderer : IDisposable
{
    public const int Pixels = 256;
    private Device _d3d = null!;
    private D2D.Device _device = null!;
    private readonly IInkRenderer _ink;
    private readonly object _renderGate = new();
    public bool IsDeviceLost { get; private set; }

    public TileRenderer()
    {
        CreateDevice();
        var type = Type.GetTypeFromCLSID(new Guid("4044e60c-7b01-4671-a97c-04e0210a07a5"), true)!;
        _ink = (IInkRenderer)Activator.CreateInstance(type)!;
    }

    private void CreateDevice()
    {
        try
        {
            _d3d = new Device(DriverType.Hardware, DeviceCreationFlags.BgraSupport);
        }
        catch (SharpDX.SharpDXException)
        {
            _d3d = new Device(DriverType.Warp, DeviceCreationFlags.BgraSupport);
        }
        using var dxgi = _d3d.QueryInterface<SharpDX.DXGI.Device>();
        _device = new D2D.Device(dxgi);
        IsDeviceLost = false;
    }

    public void ResetDevice()
    {
        lock (_renderGate)
        {
            _device.Dispose();
            _d3d.Dispose();
            CreateDevice();
        }
    }

    private static bool IsDeviceLostResult(int hr) =>
        unchecked((uint)hr) is 0x887A0005u or 0x887A0007u or 0x8899000Cu;

    private static InkStroke MarkerGeometry(InkStroke stroke)
    {
        // IInkD2DRenderer's multiply blend needs an opaque destination. Render
        // the marker geometry into a translucent D2D layer above the paper.
        var copy = stroke.Clone();
        var attributes = copy.DrawingAttributes;
        attributes.DrawAsHighlighter = false;
        copy.DrawingAttributes = attributes;
        return copy;
    }

    private void DrawBatch(nint context, InkStroke[] strokes)
    {
        if (strokes.Length == 0)
            return;
        var iterable = MarshalInterface<IEnumerable<InkStroke>>.FromManaged(strokes);
        try
        {
            _ink.Draw(context, iterable, false);
        }
        finally
        {
            Marshal.Release(iterable);
        }
    }

    public InkTile CreateTile() => new(_device.NativePointer);

    public void Draw(
        InkTile tile,
        IEnumerable<InkStroke> strokes,
        double x,
        double y,
        float density,
        bool dark
    )
    {
        lock (_renderGate)
        {
            var surface = tile.Surface;
            var iid = typeof(D2D.DeviceContext).GUID;
            try
            {
                surface.BeginDraw(
                    new RawRectangle(0, 0, Pixels, Pixels),
                    iid,
                    out var pointer,
                    out var offset
                );
                try
                {
                    using var context = new D2D.DeviceContext(pointer);
                    context.DotsPerInch = new SharpDX.Size2F(96, 96);
                    context.Clear(new RawColor4(0, 0, 0, 0));
                    context.Transform = new RawMatrix3x2
                    {
                        M11 = density,
                        M22 = density,
                        M31 = (float)(offset.X - x * density),
                        M32 = (float)(offset.Y - y * density),
                    };
                    DrawInk(context, strokes, dark, dark ? .80f : .60f);
                }
                finally
                {
                    surface.EndDraw();
                }
            }
            catch (Exception ex) when (IsDeviceLostResult(ex.HResult))
            {
                IsDeviceLost = true;
                throw new GraphicsDeviceLostException("Direct2D/D3D11 device lost.", ex);
            }
        }
    }

    public InkBitmap RenderBitmap(
        Rect region,
        double scale,
        IEnumerable<InkStroke> strokes,
        bool transparent,
        bool dark,
        InkBitmap? pdf = null,
        Size? pdfSize = null
    )
    {
        lock (_renderGate)
        {
            try
            {
                return RenderBitmapCore(region, scale, strokes, transparent, dark, pdf, pdfSize);
            }
            catch (Exception ex) when (IsDeviceLostResult(ex.HResult))
            {
                IsDeviceLost = true;
                ResetDevice();
                return RenderBitmapCore(region, scale, strokes, transparent, dark, pdf, pdfSize);
            }
        }
    }

    private InkBitmap RenderBitmapCore(
        Rect region,
        double scale,
        IEnumerable<InkStroke> strokes,
        bool transparent,
        bool dark,
        InkBitmap? pdf,
        Size? pdfSize
    )
    {
        int width = checked((int)Math.Ceiling(region.Width * scale));
        int height = checked((int)Math.Ceiling(region.Height * scale));
        if (
            !double.IsFinite(scale)
            || scale <= 0
            || width <= 0
            || height <= 0
            || width > 8192
            || height > 8192
            || (long)width * height > 16_000_000
        )
            throw new ArgumentOutOfRangeException(nameof(region), "Vùng xuất PNG vượt giới hạn.");

        using var context = new D2D.DeviceContext(_device, D2D.DeviceContextOptions.None);
        var pixelFormat = new D2D.PixelFormat(
            SharpDX.DXGI.Format.B8G8R8A8_UNorm,
            D2D.AlphaMode.Premultiplied
        );
        var pixelSize = new SharpDX.Size2(width, height);
        using var target = new D2D.Bitmap1(
            context,
            pixelSize,
            new D2D.BitmapProperties1(pixelFormat, 96, 96, D2D.BitmapOptions.Target)
        );
        context.Target = target;
        context.BeginDraw();
        try
        {
            context.Clear(transparent ? new RawColor4(0, 0, 0, 0) : new RawColor4(1, 1, 1, 1));
            context.Transform = new RawMatrix3x2
            {
                M11 = (float)scale,
                M22 = (float)scale,
                M31 = (float)(-region.X * scale),
                M32 = (float)(-region.Y * scale),
            };
            if (pdf is { } page && pdfSize is { } paper)
            {
                using var data = SharpDX.DataStream.Create(page.PremultipliedBgra, true, false);
                using var image = new D2D.Bitmap1(
                    context,
                    new SharpDX.Size2(page.Width, page.Height),
                    data,
                    page.Width * 4,
                    new D2D.BitmapProperties1(pixelFormat, 96, 96)
                );
                context.DrawBitmap(
                    image,
                    new RawRectangleF(0, 0, (float)paper.Width, (float)paper.Height),
                    1,
                    D2D.InterpolationMode.Linear,
                    null,
                    null
                );
            }
            DrawInk(context, strokes, dark, .60f);
        }
        finally
        {
            context.EndDraw();
        }
        context.Target = null;

        using var readback = new D2D.Bitmap1(
            context,
            pixelSize,
            new D2D.BitmapProperties1(
                pixelFormat,
                96,
                96,
                D2D.BitmapOptions.CpuRead | D2D.BitmapOptions.CannotDraw
            )
        );
        readback.CopyFromBitmap(target);
        var mapped = readback.Map(D2D.MapOptions.Read);
        try
        {
            int stride = width * 4;
            var pixels = new byte[stride * height];
            for (int row = 0; row < height; row++)
                Marshal.Copy(mapped.DataPointer + row * mapped.Pitch, pixels, row * stride, stride);
            return new(width, height, pixels);
        }
        finally
        {
            readback.Unmap();
        }
    }

    public static bool ShouldAutoInvertForPaper(Windows.UI.Color c, bool dark, out Windows.UI.Color mapped)
    {
        bool isDefaultDark = c.R <= 35 && c.G <= 48 && c.B <= 52
            && Math.Abs(c.R - c.G) <= 20 && Math.Abs(c.G - c.B) <= 20;
        bool isPureWhite = c.R == 255 && c.G == 255 && c.B == 255;
        if (dark && isDefaultDark)
        {
            mapped = Windows.UI.Colors.White;
            return true;
        }
        if (!dark && isPureWhite)
        {
            mapped = Windows.UI.Color.FromArgb(255, 30, 43, 48);
            return true;
        }
        mapped = c;
        return false;
    }

    private void DrawInk(
        D2D.DeviceContext context,
        IEnumerable<InkStroke> strokes,
        bool dark,
        float markerOpacity = .60f
    )
    {
        var pointer = context.NativePointer;
        var groups = strokes.ToLookup(s => s.DrawingAttributes.DrawAsHighlighter);
        if (groups.Contains(true))
        {
            var layer = new D2D.LayerParameters
            {
                ContentBounds = new RawRectangleF(
                    float.MinValue,
                    float.MinValue,
                    float.MaxValue,
                    float.MaxValue
                ),
                MaskTransform = new RawMatrix3x2 { M11 = 1, M22 = 1 },
                Opacity = markerOpacity,
            };
            context.PushLayer(ref layer, null);
            try
            {
                DrawBatch(pointer, groups[true].Select(MarkerGeometry).ToArray());
            }
            finally
            {
                context.PopLayer();
            }
        }
        DrawBatch(
            pointer,
            groups[false]
                .Select(stroke =>
                {
                    var attrs = stroke.DrawingAttributes;
                    if (!ShouldAutoInvertForPaper(attrs.Color, dark, out var mapped))
                        return stroke;
                    var copy = stroke.Clone();
                    attrs = copy.DrawingAttributes;
                    attrs.Color = mapped;
                    copy.DrawingAttributes = attrs;
                    return copy;
                })
                .ToArray()
        );
    }

    public void Dispose()
    {
        lock (_renderGate)
        {
            _d3d.ImmediateContext?.ClearState();
            _d3d.ImmediateContext?.Flush();
            Marshal.ReleaseComObject(_ink);
            _device.Dispose();
            _d3d.Dispose();
        }
    }
}
