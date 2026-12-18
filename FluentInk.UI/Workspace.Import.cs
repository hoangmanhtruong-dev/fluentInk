using System.IO;
using System.Text;
using FluentInk.Core;
using FluentInk.InkEngine;
using FluentInk.UI.Services;
using Microsoft.Win32;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;
using Windows.UI;
using Windows.UI.Text;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace FluentInk.UI;

internal sealed partial class Workspace
{
    private Border? _dropOverlay;

    private void BuildDragDropSupport()
    {
        var teal = Color.FromArgb(255, 0, 134, 120);
        var cardStack = new StackPanel
        {
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        cardStack.Children.Add(new FontIcon
        {
            Glyph = "\uE898",
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 36,
            Foreground = Brush(teal),
            HorizontalAlignment = HorizontalAlignment.Center,
        });
        cardStack.Children.Add(new TextBlock
        {
            Text = Loc.T("Import.DropTitle"),
            FontSize = 18,
            FontWeight = FontWeights.SemiBold,
            Foreground = _theme.TextPrimary,
            HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center,
        });
        cardStack.Children.Add(new TextBlock
        {
            Text = Loc.T("Import.DropSubtitle"),
            FontSize = 12.5,
            Foreground = _theme.TextSecondary,
            HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center,
        });

        var innerCard = new Border
        {
            CornerRadius = new CornerRadius(18),
            Padding = new Thickness(36, 28, 36, 28),
            Background = _theme.DockBackground,
            BorderBrush = Brush(teal),
            BorderThickness = new Thickness(2),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Child = cardStack,
        };

        _dropOverlay = new Border
        {
            Background = Brush(Color.FromArgb(90, 0, 95, 86)),
            BorderBrush = Brush(teal),
            BorderThickness = new Thickness(3),
            CornerRadius = new CornerRadius(8),
            Margin = new Thickness(8),
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed,
            Child = innerCard,
        };
        Canvas.SetZIndex(_dropOverlay, 30);
        View.Children.Add(_dropOverlay);

        View.AllowDrop = true;
        View.DragOver += OnXamlDragOver;
        View.DragLeave += (_, _) => SetDropOverlayVisible(false);
        View.Drop += OnXamlDrop;
    }

    public void SetDropOverlayVisible(bool visible)
    {
        if (_dropOverlay == null)
            return;
        if (visible && (!CanEdit || Presenting))
            visible = false;
        _dropOverlay.RequestedTheme = _theme.XamlTheme;
        _dropOverlay.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
    }

    public void HandleDroppedFiles(string[] paths)
    {
        SetDropOverlayVisible(false);
        if (paths.Length == 0 || !CanEdit)
            return;
        _ = OpenInteractiveFilesAsync(paths);
    }

    private void OnXamlDragOver(object sender, DragEventArgs e)
    {
        if (!CanEdit || Presenting || !e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = DataPackageOperation.None;
            SetDropOverlayVisible(false);
            return;
        }
        e.AcceptedOperation = DataPackageOperation.Copy;
        if (e.DragUIOverride != null)
        {
            e.DragUIOverride.Caption = Loc.T("Import.DropTitle");
            e.DragUIOverride.IsCaptionVisible = true;
            e.DragUIOverride.IsGlyphVisible = true;
        }
        SetDropOverlayVisible(true);
    }

    private async void OnXamlDrop(object sender, DragEventArgs e)
    {
        SetDropOverlayVisible(false);
        if (!CanEdit || Presenting || !e.DataView.Contains(StandardDataFormats.StorageItems))
            return;
        try
        {
            var items = await e.DataView.GetStorageItemsAsync();
            var paths = items
                .OfType<StorageFile>()
                .Select(f => f.Path)
                .Where(p => !string.IsNullOrWhiteSpace(p) && File.Exists(p))
                .ToArray();
            if (paths.Length > 0)
                await OpenInteractiveFilesAsync(paths);
        }
        catch (Exception ex)
        {
            await ShowError(ex, "DragDrop");
        }
    }

    private async void OpenFile()
    {
        if (!CanEdit)
            return;
        var picker = new OpenFileDialog
        {
            Filter = ImportFileHelper.BuildOpenFileFilter(),
            Multiselect = true,
        };
        if (picker.ShowDialog(_window) != true)
            return;
        var files = picker.FileNames.Where(File.Exists).ToArray();
        if (files.Length > 0)
            await OpenInteractiveFilesAsync(files);
    }

    private Task OpenInteractiveFilesAsync(string[] files) =>
        Run(async () =>
        {
            var images = new List<string>();
            var texts = new List<string>();
            string? docToOpen = null;
            var unsupported = new List<string>();

            foreach (var file in files)
            {
                if (!File.Exists(file))
                    continue;
                switch (ImportFileHelper.Classify(file))
                {
                    case ImportFileKind.Image:
                        images.Add(file);
                        break;
                    case ImportFileKind.Text:
                        texts.Add(file);
                        break;
                    case ImportFileKind.Fink:
                    case ImportFileKind.Pdf:
                        docToOpen ??= file;
                        break;
                    default:
                        unsupported.Add(Path.GetFileName(file));
                        break;
                }
            }

            if (docToOpen != null)
                await OpenInteractiveDocumentCoreAsync(docToOpen);

            if (images.Count > 0)
                await ImportImagesCoreAsync(images);

            foreach (var txt in texts)
                await ImportTextCoreAsync(txt);

            if (unsupported.Count > 0)
                ShowToast(Loc.F("Import.UnsupportedFile", string.Join(", ", unsupported)), NoticeTone.Warning, durationMs: 3600);
        });

    private async Task OpenInteractiveDocumentCoreAsync(string file)
    {
        RememberCurrentLocation();
        if (Path.GetExtension(file).Equals(".pdf", StringComparison.OrdinalIgnoreCase))
        {
            await OpenPdf(file);
            return;
        }
        var key = await ReadProtection(file);
        try
        {
            if (PdfProjectFile.IsProject(file, key))
            {
                await OpenPdfProjectWithProtection(file, false, key);
            }
            else
            {
                var notebook = await FinkFile.ReadAsync(file, key);
                await OpenNotebookInNewSessionCoreAsync(
                    notebook,
                    file,
                    customDisplayName: null,
                    key: key,
                    applySavedCamera: true,
                    stashCurrentIfNonEmpty: true);
            }
        }
        finally
        {
            if (_pdfProtection != key && _notebookProtection != key)
                key?.Dispose();
        }
    }

    private async Task ImportImagesCoreAsync(IReadOnlyList<string> paths)
    {
        if (_document.Layers.Active is not { } layer)
        {
            await ShowNotice(Notice(Loc.T("Tool.InsertImage"), Loc.T("Layer.NoneActive"), NoticeTone.Warning));
            return;
        }

        var viewSize = CurrentImportViewportSize();
        var center = ViewportWorldCenter();
        CanvasObject? lastObj = null;

        for (int i = 0; i < paths.Count; i++)
        {
            string file = paths[i];
            var (bytes, ext, pxW, pxH) = await DecodeAndNormalizeImageAsync(file);
            var assetName = _assets.AddImage(bytes, ext);
            var fitted = ImportFileHelper.ComputeFittedImageSize(pxW, pxH, viewSize.Width, viewSize.Height);
            double offset = i * 24;
            var obj = new CanvasObject(
                Guid.NewGuid(),
                CanvasObjectKind.Image,
                center.X - fitted.Width / 2 + offset,
                center.Y - fitted.Height / 2 + offset,
                fitted.Width,
                fitted.Height,
                layer,
                AssetName: assetName
            );
            CurrentObjects.Add(obj);
            lastObj = obj;
        }

        if (lastObj != null)
        {
            Select(Tool.Lasso);
            _selectedObjectId = lastObj.Id;
            ShowObjectActions(lastObj);
            ObjectsChanged();
            ShowToast(
                paths.Count == 1
                    ? Loc.T("Import.InsertedImage")
                    : Loc.F("Import.InsertedImages", paths.Count),
                NoticeTone.Success);
        }
    }

    private async Task ImportTextCoreAsync(string file)
    {
        if (_document.Layers.Active is not { } layer)
        {
            await ShowNotice(Notice(Loc.T("Tool.InsertText"), Loc.T("Layer.NoneActive"), NoticeTone.Warning));
            return;
        }
        string content = await Task.Run(() => ImportFileHelper.ReadTextSafely(file, out _));
        if (string.IsNullOrWhiteSpace(content))
            return;
        bool wasLong = new FileInfo(file).Length > ImportFileHelper.MaxTextBytes || content.Length >= CanvasObject.MaxTextLength;

        var viewSize = CurrentImportViewportSize();
        double width = Math.Clamp(viewSize.Width * 0.55, 280, 520);
        int lineCount = Math.Max(1, content.Split('\n').Sum(l => Math.Max(1, (int)Math.Ceiling(l.Length / 44.0))));
        double fontSize = 18;
        double height = Math.Clamp(lineCount * fontSize * 1.4 + 24, 60, Math.Max(220, viewSize.Height * 0.70));
        var center = ViewportWorldCenter();
        var obj = new CanvasObject(
            Guid.NewGuid(),
            CanvasObjectKind.Text,
            center.X - width / 2,
            center.Y - height / 2,
            width,
            height,
            layer,
            Text: content,
            FontSize: fontSize,
            ColorArgb: SelectedTextColorArgb()
        );
        CurrentObjects.Add(obj);
        Select(Tool.Lasso);
        _selectedObjectId = obj.Id;
        ShowObjectActions(obj);
        ObjectsChanged();
        ShowToast(
            wasLong ? Loc.T("Import.TextTruncated") : Loc.T("Import.InsertedText"),
            wasLong ? NoticeTone.Warning : NoticeTone.Success,
            durationMs: 3400);
    }

    private Size CurrentImportViewportSize()
    {
        if (CurrentPageSize is { } page)
            return page;
        double w = _field.ActualWidth > 0 ? _field.ActualWidth / _zoom : 960;
        double h = _field.ActualHeight > 0 ? _field.ActualHeight / _zoom : 640;
        return new Size(w, h);
    }

    private static async Task<(byte[] Bytes, string Ext, uint PixelWidth, uint PixelHeight)> DecodeAndNormalizeImageAsync(string path)
    {
        byte[] raw = await File.ReadAllBytesAsync(path);
        string ext = Path.GetExtension(path).ToLowerInvariant();
        using var inputStream = new MemoryStream(raw, writable: false).AsRandomAccessStream();
        var decoder = await BitmapDecoder.CreateAsync(inputStream);
        uint w = decoder.PixelWidth;
        uint h = decoder.PixelHeight;
        if (ext is ".png" or ".jpg" or ".jpeg")
            return (raw, ext, w, h);

        // Convert WebP / BMP to PNG for full v1.4 .fink & PDF export compatibility.
        var pixelData = await decoder.GetPixelDataAsync(
            BitmapPixelFormat.Bgra8,
            BitmapAlphaMode.Premultiplied,
            new BitmapTransform(),
            ExifOrientationMode.RespectExifOrientation,
            ColorManagementMode.DoNotColorManage);
        byte[] pixels = pixelData.DetachPixelData();
        using var outStream = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, outStream);
        encoder.SetPixelData(
            BitmapPixelFormat.Bgra8,
            BitmapAlphaMode.Premultiplied,
            decoder.OrientedPixelWidth,
            decoder.OrientedPixelHeight,
            decoder.DpiX,
            decoder.DpiY,
            pixels);
        await encoder.FlushAsync();
        using var reader = outStream.AsStreamForRead();
        reader.Position = 0;
        using var ms = new MemoryStream();
        await reader.CopyToAsync(ms);
        return (ms.ToArray(), ".png", decoder.OrientedPixelWidth, decoder.OrientedPixelHeight);
    }
}
