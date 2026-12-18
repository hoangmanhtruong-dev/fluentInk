using System.IO;
using System.Numerics;
using FluentInk.Core;
using FluentInk.InkEngine;
using FluentInk.PdfEngine;
using FluentInk.UI.Services;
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

internal sealed class PdfPageLimitException(int pageCount, int limit)
    : InvalidOperationException(Loc.F("Dialog.PdfLimitBody", pageCount, limit))
{
    public int PageCount { get; } = pageCount;
    public int Limit { get; } = limit;
}

internal sealed partial class Workspace
{
    private const string PdfFilter = "Tài liệu PDF (*.pdf)|*.pdf";

    private sealed class PdfSheet(int? sourceIndex)
    {
        public int? SourceIndex { get; } = sourceIndex;
        public Size BaseSize { get; set; } = PdfExportPage.A4;
        public int Rotation { get; set; }
        public Size Size
        {
            get => ((Rotation % 180) + 180) % 180 == 0 ? BaseSize : new Size(BaseSize.Height, BaseSize.Width);
            set => BaseSize = value;
        }
        public InkDocument? Ink { get; set; }
        public List<CanvasObject>? Objects { get; set; }
        public string? Bookmark { get; set; }
    }

    private sealed record NotebookSession(
        InkDocument Ink,
        NotebookView View,
        bool Dirty,
        string Title,
        List<NotebookPage> Pages,
        int PageIndex,
        PageFormat PageFormat,
        IReadOnlyDictionary<string, byte[]> Assets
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
    private readonly RotateTransform _pdfRotate = new();
    private readonly Image _pdfImage = new() { Stretch = Stretch.Fill };
    private bool InPdf => _pdf != null;
    private Size? CurrentPageSize =>
        InPdf ? _pdfPages[_pdfIndex].Size
        : _pageFormat != PageFormat.Infinite ? PageFormatSizes.SizeOf(_pageFormat)
        : _a4 ? PageFormatSizes.SizeOf(PageFormat.A4)
        : null;

    private void BuildPdfNavigation()
    {
        _pdfImage.RenderTransform = _pdfRotate;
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
        row.Children.Add(Button(Loc.T("Pdf.Rotate"), "\uE7AD", RotatePdfPage));
        row.Children.Add(Button(Loc.T("Menu.InsertPdfPage"), "\uE710", InsertPdfPage));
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
        UpdateNotebookPageBar();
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
        ClearObjectSelection();
        _document.Changed -= DocumentChanged;
        _tiles.Bind(ink);
        _document = ink;
        _zoomTiles?.Bind(ink);
        _zoomFocus = null;
        _lastInkCount = ink.Count;
        _document.Changed += DocumentChanged;
        BindTimeline(ink);
        RehookAudioTrackingIfRecording();
        UpdateWritingInput();
    }

    private static async Task<BitmapImage?> ReadPdfSheet(PdfSource pdf, PdfSheet page)
    {
        if (page.SourceIndex is not { } index)
            return null;
        using var stream = new InMemoryRandomAccessStream();
        page.BaseSize = await pdf.RenderAsync(index, stream);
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
            throw new PdfPageLimitException(pages, FreePdfPageLimit);
    }

    private void BeginPdf(
        PdfSource source,
        IEnumerable<PdfSheet> pages,
        int index,
        BitmapImage? bitmap,
        string name,
        string? projectPath,
        PdfProjectAsset? asset,
        InkLayers? layers = null,
        IReadOnlyDictionary<string, byte[]>? pdfAssets = null
    )
    {
        _notebook = new(
            _document,
            State(),
            _dirty,
            _window.Title,
            _notebookPages.ToList(),
            _notebookPageIndex,
            _pageFormat,
            _assets.Snapshot()
        );
        _assets.Load(pdfAssets);
        InvalidateObjectCache();
        ClearObjectSelection();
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
        ApplyChromeTheme();
        DisplayPdfSheet(index, bitmap);
        RebuildPdfRows();
        UpdateSessionBar();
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

    private void RotatePdfPage()
    {
        if (!CanEdit || !InPdf)
            return;
        if (!RequirePremium(Loc.T("Pdf.Rotate")))
            return;
        var sheet = _pdfPages[_pdfIndex];
        var oldSize = sheet.Size;
        sheet.Rotation = (sheet.Rotation + 90) % 360;

        if (sheet.Ink is { Count: > 0 } ink)
        {
            var rot = Matrix3x2.CreateRotation(MathF.PI / 2)
                * Matrix3x2.CreateTranslation((float)oldSize.Height, 0);
            var items = ink.All.ToArray();
            ink.Replace(items, s => InkClipboard.TransformStroke(s, rot));
        }
        if (sheet.Objects is { Count: > 0 } objects)
        {
            for (int i = 0; i < objects.Count; i++)
            {
                var o = objects[i];
                double cx = o.X + o.Width / 2;
                double cy = o.Y + o.Height / 2;
                double newCx = oldSize.Height - cy;
                double newCy = cx;
                objects[i] = o with
                {
                    X = newCx - o.Height / 2,
                    Y = newCy - o.Width / 2,
                    Width = o.Height,
                    Height = o.Width,
                };
            }
        }
        FitPdf();
        MarkPdfChanged();
        Refresh();
    }

    private void InsertPdfPage()
    {
        if (!CanEdit || !InPdf)
            return;
        if (!RequirePremium(Loc.T("Premium.FeatInsertPdfPage")))
            return;
        int index = _pdfIndex + 1;
        _pdfPages.Insert(index, new PdfSheet(null));
        DisplayPdfSheet(index, null);
        RebuildPdfRows();
        MarkPdfChanged();
    }

    private async void DeleteInsertedPdfPage()
    {
        if (!CanEdit || !InPdf || _pdfPages[_pdfIndex].SourceIndex != null || _pdfPages.Count <= 1)
            return;
        if (!RequirePremium(Loc.T("Pdf.DeleteInserted")))
            return;
        int target = Math.Max(0, _pdfIndex - 1);
        _pdfPages.RemoveAt(_pdfIndex);
        RebuildPdfRows();
        await Run(async () => DisplayPdfSheet(target, await ReadPdfSheet(_pdf!, _pdfPages[target])));
        MarkPdfChanged();
    }

    private void MoveInsertedPdfPage(int delta)
    {
        if (!CanEdit || !InPdf || _pdfPages[_pdfIndex].SourceIndex != null)
            return;
        if (!RequirePremium(Loc.T("Pdf.MoveUp")))
            return;
        int next = _pdfIndex + delta;
        if (next < 0 || next >= _pdfPages.Count)
            return;
        (_pdfPages[_pdfIndex], _pdfPages[next]) = (_pdfPages[next], _pdfPages[_pdfIndex]);
        _pdfIndex = next;
        RebuildPdfRows();
        UpdatePdfNavigation();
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
        ShowToast(Loc.T("Toast.Exported"), NoticeTone.Success, Loc.T("Common.OpenFolder"), () => ErrorDiagnostics.RevealFile(dialog.FileName), 4200);
        return true;
    }

    private Task WriteAnnotatedPdf(string target)
    {
        var source = _pdf!;
        var assets = CaptureActiveAssets();
        var pages = _pdfPages
            .Select(p => new PdfExportPage(
                p.SourceIndex,
                p.Size,
                p.Ink?.CaptureVisibleStrokes() ?? [],
                p.Rotation,
                p.Objects?.Where(o => _pdfLayers?.IsVisible(o.Layer) ?? true).ToArray(),
                assets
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
        var answer = await ShowNotice(Notice(
            Loc.T("Dialog.ClosePdfTitle"),
            Loc.T("Dialog.ClosePdfBody"),
            NoticeTone.Warning,
            Loc.T("Common.Back"),
            Loc.T("Dialog.SaveProject"),
            Loc.T("Dialog.DiscardChanges")));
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

        _assets.Load(saved.Assets);
        InvalidateObjectCache();
        ClearObjectSelection();
        _notebookPages.Clear();
        _notebookPages.AddRange(saved.Pages);
        _notebookPageIndex = saved.PageIndex;
        _pageFormat = saved.PageFormat;
        BindInk(saved.Ink);
        RestoreView(saved.View);
        _dirty = saved.Dirty;
        _window.Title = saved.Title;
        UpdatePdfNavigation();
        UpdateSessionBar();
    }
}
