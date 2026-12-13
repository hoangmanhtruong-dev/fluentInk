using System.IO;
using FluentInk.InkEngine;
using Microsoft.Win32;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using Windows.UI.Xaml.Controls;
using WpfImaging = System.Windows.Media.Imaging;
using WpfMedia = System.Windows.Media;

namespace FluentInk.UI;

internal sealed partial class Workspace
{
    private async void ExportPng()
    {
        if (!CanEdit)
            return;
        await Run(async () =>
        {
            var targets = CurrentPageSize == null ? "Vùng đang xem" : "Trang hiện tại";
            bool selectionAvailable = _selected.Count > 0;
            var area = new ComboBox
            {
                Header = "Vùng xuất",
                ItemsSource = selectionAvailable
                    ? new[] { targets, "Vùng chọn Lasso" }
                    : new[] { targets },
                SelectedIndex = selectionAvailable ? 1 : 0,
            };
            var background = new ComboBox
            {
                Header = "Nền",
                ItemsSource = new[] { "Trắng", "Trong suốt" },
                SelectedIndex = 0,
            };
            var panel = new StackPanel { Spacing = 8 };
            panel.Children.Add(area);
            panel.Children.Add(background);
            var dialog = new ContentDialog
            {
                XamlRoot = View.XamlRoot,
                Title = "Xuất ảnh PNG",
                Content = panel,
                PrimaryButtonText = "Tiếp tục",
                CloseButtonText = "Hủy",
                DefaultButton = ContentDialogButton.Primary,
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary)
                return;
            var picker = new SaveFileDialog
            {
                Filter = "Ảnh PNG (*.png)|*.png",
                Title = CurrentProtection == null ? "Xuất ảnh PNG" : "Xuất PNG không khóa PIN",
                DefaultExt = ".png",
                AddExtension = true,
                FileName = Path.GetFileNameWithoutExtension(
                    InPdf ? _pdfName : _path ?? "FluentInk"
                ),
            };
            if (picker.ShowDialog(_window) == true)
                await WritePng(
                    picker.FileName,
                    area.SelectedIndex == 1,
                    background.SelectedIndex == 1,
                    1
                );
        });
    }

    private async Task WritePng(
        string target,
        bool selectedOnly,
        bool transparent,
        double requestedScale
    )
    {
        if (!string.Equals(Path.GetExtension(target), ".png", StringComparison.OrdinalIgnoreCase))
            throw new IOException("Hãy chọn tên tệp có đuôi .png.");
        if (!double.IsFinite(requestedScale) || requestedScale <= 0)
            throw new ArgumentOutOfRangeException(nameof(requestedScale));
        var page = CurrentPageSize;
        var viewportOrigin = World(new Point(0, 0));
        var region = page is { } paper
            ? new Rect(0, 0, paper.Width, paper.Height)
            : new Rect(
                viewportOrigin.X,
                viewportOrigin.Y,
                _field.ActualWidth / _zoom,
                _field.ActualHeight / _zoom
            );
        if (selectedOnly)
        {
            if (_selected.Count == 0)
                throw new InvalidOperationException(
                    "Hãy chọn nét bằng Lasso trước khi xuất vùng chọn."
                );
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
            throw new InvalidOperationException("Không có vùng mực để xuất PNG.");

        double scale = Math.Min(
            requestedScale,
            Math.Min(
                4096 / Math.Max(region.Width, region.Height),
                Math.Sqrt(8_000_000 / (region.Width * region.Height))
            )
        );
        var items = selectedOnly
            ? _selected.ToArray()
            : _document.Query(
                new RBush.Envelope(region.Left, region.Top, region.Right, region.Bottom)
            );
        var strokes = InkDocument.InPaintOrder(items).Select(item => item.Value).ToArray();
        bool dark = transparent && _paper == Paper.Oled;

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

        await Task.Run(() =>
        {
            using var renderer = new TileRenderer();
            var pixels = renderer.RenderBitmap(
                region,
                scale,
                strokes,
                transparent,
                dark,
                pdf,
                pdfSize
            );
            var image = WpfImaging.BitmapSource.Create(
                pixels.Width,
                pixels.Height,
                96,
                96,
                WpfMedia.PixelFormats.Pbgra32,
                null,
                pixels.PremultipliedBgra,
                pixels.Width * 4
            );
            var encoder = new WpfImaging.PngBitmapEncoder();
            encoder.Frames.Add(WpfImaging.BitmapFrame.Create(image));
            string temporary = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (
                    var output = new FileStream(
                        temporary,
                        FileMode.CreateNew,
                        FileAccess.Write,
                        FileShare.None
                    )
                )
                {
                    encoder.Save(output);
                    output.Flush(true);
                }
                File.Move(temporary, target, overwrite: true);
            }
            finally
            {
                File.Delete(temporary);
            }
        });
    }
}
