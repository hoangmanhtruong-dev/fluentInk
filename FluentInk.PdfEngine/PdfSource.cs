using Windows.Data.Pdf;
using Windows.Foundation;
using Windows.Storage.Streams;

namespace FluentInk.PdfEngine;

public sealed class PdfSource : IDisposable
{
    private readonly IRandomAccessStream _input;
    private readonly PdfDocument _document;
    private readonly SemaphoreSlim _renderGate = new(1, 1);
    private readonly object _lifetime = new();
    private bool _rendering,
        _disposed;
    public string Path { get; }
    public int PageCount => checked((int)_document.PageCount);

    private PdfSource(string path, IRandomAccessStream input, PdfDocument document)
    {
        Path = path;
        _input = input;
        _document = document;
    }

    public static Task<PdfSource> OpenAsync(string path, bool allowDelete = false)
    {
        path = System.IO.Path.GetFullPath(path);
        var sharing = allowDelete ? FileShare.Read | FileShare.Delete : FileShare.Read;
        var file = new FileStream(path, FileMode.Open, FileAccess.Read, sharing);
        return OpenAsync(file, path);
    }

    public static async Task<PdfSource> OpenAsync(Stream file, string path)
    {
        IRandomAccessStream? stream = null;
        try
        {
            stream = file.AsRandomAccessStream();
            var document = await PdfDocument.LoadFromStreamAsync(stream);
            if (document.PageCount == 0)
                throw new InvalidDataException("PDF không có trang.");
            return new PdfSource(path, stream, document);
        }
        catch
        {
            if (stream != null)
                stream.Dispose();
            else
                file.Dispose();
            throw;
        }
    }

    public Task<Size> RenderAsync(int index, IRandomAccessStream output) =>
        Render(index, output, 2048, CancellationToken.None);

    public Task<Size> RenderForPngAsync(
        int index,
        IRandomAccessStream output,
        double scale,
        bool transparent
    ) => Render(index, output, 4096, CancellationToken.None, scale, transparent);

    public Task<Size> RenderThumbnailAsync(
        int index,
        IRandomAccessStream output,
        CancellationToken cancellationToken
    ) => Render(index, output, 144, cancellationToken);

    private async Task<Size> Render(
        int index,
        IRandomAccessStream output,
        int maxSide,
        CancellationToken cancellationToken,
        double preferredScale = 2,
        bool? transparentPng = null
    )
    {
        await _renderGate.WaitAsync(cancellationToken);
        try
        {
            lock (_lifetime)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                _rendering = true;
            }
            return await RenderPage(
                index,
                output,
                maxSide,
                cancellationToken,
                preferredScale,
                transparentPng
            );
        }
        finally
        {
            lock (_lifetime)
            {
                if (_rendering && _disposed)
                    _input.Dispose();
                _rendering = false;
            }
            _renderGate.Release();
        }
    }

    private async Task<Size> RenderPage(
        int index,
        IRandomAccessStream output,
        int maxSide,
        CancellationToken cancellationToken,
        double preferredScale,
        bool? transparentPng
    )
    {
        using var page = _document.GetPage(checked((uint)index));
        var size = page.Size;
        if (
            !double.IsFinite(size.Width)
            || !double.IsFinite(size.Height)
            || size.Width <= 0
            || size.Height <= 0
        )
            throw new InvalidDataException("Kích thước trang PDF không hợp lệ.");
        double scale = Math.Min(
            preferredScale,
            Math.Min(
                maxSide / Math.Max(size.Width, size.Height),
                Math.Sqrt(2_400_000 / (size.Width * size.Height))
            )
        );
        var options = new PdfPageRenderOptions
        {
            DestinationWidth = (uint)Math.Max(1, Math.Floor(size.Width * scale)),
            DestinationHeight = (uint)Math.Max(1, Math.Floor(size.Height * scale)),
        };
        if (transparentPng is { } transparent)
        {
            options.BackgroundColor = transparent
                ? Windows.UI.Colors.Transparent
                : Windows.UI.Colors.White;
            options.BitmapEncoderId = Windows.Graphics.Imaging.BitmapEncoder.PngEncoderId;
        }
        await page.RenderToStreamAsync(output, options).AsTask(cancellationToken);
        output.Seek(0);
        return size;
    }

    public void Dispose()
    {
        lock (_lifetime)
        {
            if (_disposed)
                return;
            _disposed = true;
            if (!_rendering)
                _input.Dispose();
        }
    }
}
