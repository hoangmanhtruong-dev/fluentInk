using System.IO;
using FluentInk.InkEngine;
using FluentInk.PdfEngine;
using Microsoft.Win32;
using Windows.Foundation;
using Windows.Storage.Streams;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;
using W = System.Windows;

namespace FluentInk.UI;

internal sealed partial class Workspace
{
    private const string PdfFilter = "Tài liệu PDF (*.pdf)|*.pdf";

    private sealed class PdfSheet(int? sourceIndex)
    {
        public int? SourceIndex { get; } = sourceIndex;
        public Size Size { get; set; } = PdfExportPage.A4;
        public InkDocument? Ink { get; set; }
        public string? Bookmark { get; set; }
    }

    private sealed record NotebookSession(
        InkDocument Ink,
        NotebookView View,
        bool Dirty,
        string Title
    );

    private PdfSource? _pdf;
    private InkLayers? _pdfLayers;
    private NotebookSession? _notebook;
    private readonly List<PdfSheet> _pdfPages = [];
    private int _pdfIndex;
    private bool _pdfDirty;
    private Border? _pdfNavigation;
    private TextBox? _pdfNumber;
    private TextBlock? _pdfTotal;
    private Button? _pdfPrevious,
        _pdfNext;
    private Button? _paperPicker;
    private readonly Canvas _pdfLayer = new() { IsHitTestVisible = false };
    private readonly Image _pdfImage = new() { Stretch = Stretch.Fill };
    private bool InPdf => _pdf != null;
    private Size? CurrentPageSize =>
        InPdf ? _pdfPages[_pdfIndex].Size
        : _a4 ? new Size(PageWidth, PageHeight)
        : null;

    private void BuildPdfNavigation()
    {
        _pdfLayer.Children.Add(_pdfImage);
        var row = Row();
        _pdfPrevious = Button("Trang trước", "\uE76B", () => NavigatePdf(_pdfIndex - 1));
        _pdfNext = Button("Trang sau", "\uE76C", () => NavigatePdf(_pdfIndex + 1));
        _pdfNumber = new TextBox { Width = 58, InputScope = new InputScope() };
        _pdfNumber.InputScope.Names.Add(new InputScopeName(InputScopeNameValue.Number));
        Windows.UI.Xaml.Automation.AutomationProperties.SetName(_pdfNumber, "Số trang PDF");
        _pdfNumber.KeyDown += (_, e) =>
        {
            if (e.Key != Windows.System.VirtualKey.Enter)
                return;
            if (int.TryParse(_pdfNumber.Text, out var page) && page >= 1 && page <= _pdfPages.Count)
                NavigatePdf(page - 1);
            else
                UpdatePdfNavigation();
            e.Handled = true;
        };
        _pdfTotal = new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 0, 4, 0),
        };
        row.Children.Add(_pdfPrevious);
        row.Children.Add(_pdfNumber);
        row.Children.Add(_pdfTotal);
        row.Children.Add(_pdfNext);
        row.Children.Add(Button("Chèn trang A4 sau trang này", "\uE710", InsertPdfPage));
        row.Children.Add(Button("Thanh trang PDF", "\uE8A9", TogglePdfPages));
        _pdfNavigation = Dock(
            row,
            HorizontalAlignment.Center,
            VerticalAlignment.Bottom,
            new Thickness(12)
        );
        _pdfNavigation.Visibility = Visibility.Collapsed;
        View.Children.Add(_pdfNavigation);
        BuildPdfPagePane();
    }

    private void UpdatePdfNavigation()
    {
        _pdfNavigation!.Visibility =
            InPdf && !Presenting ? Visibility.Visible : Visibility.Collapsed;
        _page.Visibility = InPdf ? Visibility.Collapsed : Visibility.Visible;
        _paperPicker!.Visibility = InPdf ? Visibility.Collapsed : Visibility.Visible;
        UpdatePdfPagePane();
        if (!InPdf)
            return;
        _pdfNumber!.Text = (_pdfIndex + 1).ToString();
        _pdfTotal!.Text = $"/ {_pdfPages.Count}";
        _pdfPrevious!.IsEnabled = _pdfIndex > 0;
        _pdfNext!.IsEnabled = _pdfIndex < _pdfPages.Count - 1;
    }

    private void BindInk(InkDocument ink)
    {
        CancelTemplate();
        ClearSelection();
        _document.Changed -= DocumentChanged;
        _tiles.Bind(ink);
        _document = ink;
        _zoomTiles?.Bind(ink);
        _zoomFocus = null;
        _lastInkCount = ink.Count;
        _document.Changed += DocumentChanged;
        UpdateWritingInput();
    }

    private static async Task<BitmapImage?> ReadPdfSheet(PdfSource pdf, PdfSheet page)
    {
        if (page.SourceIndex is not { } index)
            return null;
        using var stream = new InMemoryRandomAccessStream();
        page.Size = await pdf.RenderAsync(index, stream);
        var image = new BitmapImage();
        await image.SetSourceAsync(stream);
        return image;
    }

    private void DisplayPdfSheet(int index, BitmapImage? image)
    {
        if (Presenting)
            ClearPresentationEffects();
        bool moved = _pdfIndex != index;
        _pdfIndex = index;
        var page = _pdfPages[index];
        BindInk(page.Ink ??= new InkDocument(_pdfLayers));
        _pdfImage.Source = image;
        FitPdf();
        UpdatePdfNavigation();
        Refresh();
        if (moved && _pdfDirty)
            MarkPdfChanged();
    }

    private void FitPdf()
    {
        var size = _pdfPages[_pdfIndex].Size;
        double width = _field.ActualWidth,
            height = _field.ActualHeight;
        _zoom = Math.Clamp(
            Math.Min((width - 24) / size.Width, (height - (Presenting ? 64 : 110)) / size.Height),
            .125,
            8
        );
        _x = (width - size.Width * _zoom) / 2;
        _y = (height - size.Height * _zoom) / 2;
    }

    private async Task OpenPdf(string path)
    {
        var source = await PdfSource.OpenAsync(path);
        var position = Library.Find(path);
        int index = Math.Min(position?.Page ?? 0, source.PageCount - 1);
        var pages = Enumerable.Range(0, source.PageCount).Select(i => new PdfSheet(i)).ToArray();
        BitmapImage? bitmap;
        try
        {
            await EnsurePdfEntitlement(source.PageCount);
            bitmap = await ReadPdfSheet(source, pages[index]);
            if (!await LeavePdf())
            {
                source.Dispose();
                return;
            }
        }
        catch
        {
            source.Dispose();
            throw;
        }

        BeginPdf(source, pages, index, bitmap, Path.GetFileName(path), null, null);
        RestorePdfLocation(path, position, index);
    }

    private async Task EnsurePdfEntitlement(int pages)
    {
        if (pages <= FreePdfPageLimit || HasPremium)
            return;
        if (_premium is { } premium)
            await premium.Restore();
        if (!HasPremium)
            throw new InvalidOperationException(
                $"Bản miễn phí mở tối đa {FreePdfPageLimit} trang PDF. Mở Premium trong menu Tệp để mua hoặc khôi phục giao dịch."
            );
    }

    private void BeginPdf(
        PdfSource source,
        IEnumerable<PdfSheet> pages,
        int index,
        BitmapImage? bitmap,
        string name,
        string? projectPath,
        PdfProjectAsset? asset,
        InkLayers? layers = null
    )
    {
        _notebook = new(_document, State(), _dirty, _window.Title);
        _pdf = source;
        _pdfLayers = layers ?? new InkLayers();
        _pdfName = name;
        _pdfProjectAsset = asset;
        _pdfProjectPath = projectPath;
        _pdfPages.AddRange(pages);
        _pdfIndex = index;
        _pdfDirty = false;
        _paper = Paper.White;
        SetPdfTitle();
        Select(_tool);
        DisplayPdfSheet(index, bitmap);
        RebuildPdfRows();
    }

    private async void NavigatePdf(int index)
    {
        if (
            !CanNavigate
            || _pdf is not { } source
            || index < 0
            || index >= _pdfPages.Count
            || index == _pdfIndex
        )
            return;
        await Run(async () => DisplayPdfSheet(index, await ReadPdfSheet(source, _pdfPages[index])));
    }

    private void InsertPdfPage()
    {
        if (!CanEdit || !InPdf)
            return;
        if (!RequirePremium("Chèn trang PDF"))
            return;
        int index = _pdfIndex + 1;
        _pdfPages.Insert(index, new PdfSheet(null));
        DisplayPdfSheet(index, null);
        RebuildPdfRows();
        MarkPdfChanged();
    }

    private async Task<bool> WritePdf()
    {
        var dialog = new SaveFileDialog
        {
            Filter = PdfFilter,
            Title = CurrentProtection == null ? "Xuất PDF" : "Xuất PDF không khóa PIN",
            DefaultExt = ".pdf",
            FileName =
                Path.GetFileNameWithoutExtension(_pdfProjectPath ?? _pdfName) + "-annotated.pdf",
        };
        if (dialog.ShowDialog(_window) != true)
            return false;
        await WriteAnnotatedPdf(dialog.FileName);
        return true;
    }

    private Task WriteAnnotatedPdf(string target)
    {
        var source = _pdf!;
        var pages = _pdfPages
            .Select(p => new PdfExportPage(
                p.SourceIndex,
                p.Size,
                p.Ink?.CaptureVisibleStrokes() ?? []
            ))
            .ToArray();
        if (!Path.GetExtension(target).Equals(".pdf", StringComparison.OrdinalIgnoreCase)
            || Path.GetFullPath(source.Path).Equals(Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
            throw new IOException("Hãy chọn tệp PDF mới để giữ nguyên tài liệu nguồn.");
        return Task.Run(() =>
        {
            using var input = OpenCurrentPdfSource();
            PdfExport.Save(input, target, pages);
        });
    }

    private async void ExportPdf()
    {
        if (CanEdit && InPdf)
            await Run(async () =>
            {
                await WritePdf();
            });
    }

    private async Task<bool> ConfirmClosePdf()
    {
        if (!_pdfDirty)
            return true;
        var answer = await ShowNotice(Notice("Lưu thay đổi trong PDF?",
            "Lưu dự án .fink để tiếp tục chỉnh sửa chú thích và trang đã chèn.",
            NoticeTone.Warning, "Quay lại", "Lưu dự án", "Bỏ thay đổi"));
        return answer == ContentDialogResult.Secondary
            || (answer == ContentDialogResult.Primary && await SavePdfProject());
    }

    private async void ClosePdf()
    {
        if (!CanEdit || !InPdf)
            return;
        await Run(async () =>
        {
            await LeavePdf();
        });
    }

    private void RestoreNotebook()
    {
        var saved = _notebook!;
        StopPdfThumbnails();
        _pdfImage.Source = null;
        _pdf!.Dispose();
        _pdfProjectAsset?.Dispose();
        _pdfProjectAsset = null;
        _pdfProtection?.Dispose();
        _pdfProtection = null;
        _pdfProjectPath = null;
        _pdfLibraryPath = null;
        _pdf = null;
        _pdfLayers = null;
        _pdfPages.Clear();
        _notebook = null;
        BindInk(saved.Ink);
        RestoreView(saved.View);
        _dirty = saved.Dirty;
        _window.Title = saved.Title;
        UpdatePdfNavigation();
    }
}
