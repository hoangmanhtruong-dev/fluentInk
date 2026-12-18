using FluentInk.InkEngine;
using FluentInk.UI.Services;
using Windows.Storage.Streams;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Markup;
using Windows.UI.Xaml.Media.Imaging;

namespace FluentInk.UI;

internal sealed partial class Workspace
{
    private enum PdfPageFilter
    {
        All,
        Bookmarks,
        Annotated,
    }

    private sealed class PdfPageRow(int index, PdfSheet sheet)
    {
        public int Index { get; } = index;
        public PdfSheet Sheet { get; } = sheet;
        public string Caption => $"Trang {Index + 1}";
        public string Detail =>
            Sheet.Bookmark ?? (Sheet.SourceIndex == null ? "Trang A4 chèn" : "");
        public string InkStatus =>
            (Sheet.Ink is { VisibleCount: > 0 } || Sheet.Objects is { Count: > 0 }) ? "Có ghi chú" : "";
    }

    private sealed record ThumbnailRequest(Image Image, CancellationTokenSource Cancellation);

    private readonly Dictionary<SelectorItem, ThumbnailRequest> _pdfThumbnails = [];
    private readonly List<PdfPageRow> _pdfRows = [];
    private Border? _pdfPagePane;
    private ListView? _pdfPageList;
    private TextBlock? _pdfEmptyList;
    private Button? _pdfBookmarkButton, _pdfMoveUpBtn, _pdfMoveDownBtn, _pdfDeleteInsertedBtn;
    private PdfPageFilter _pdfFilter;
    private bool _pdfPaneOpen;
    private bool _presentationPdfPaneOpen;

    private void BuildPdfPagePane()
    {
        var panel = new Grid { Width = 222 };
        panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        panel.RowDefinitions.Add(
            new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }
        );
        panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var filters = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(5, 4, 5, 4),
            ItemsSource = new[] { Loc.T("Pdf.AllPages"), Loc.T("Pdf.Bookmarks"), Loc.T("Pdf.Annotated") },
        };
        Windows.UI.Xaml.Automation.AutomationProperties.SetName(filters, "Lọc trang PDF");
        filters.SelectedIndex = 0;
        filters.SelectionChanged += (_, _) =>
        {
            if (filters.SelectedIndex < 0)
                return;
            _pdfFilter = (PdfPageFilter)filters.SelectedIndex;
            ApplyPdfFilter();
        };
        panel.Children.Add(filters);

        _pdfPageList = new ListView
        {
            IsItemClickEnabled = true,
            SelectionMode = ListViewSelectionMode.Single,
            ItemsPanel = (ItemsPanelTemplate)
                XamlReader.Load(
                    """
                    <ItemsPanelTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                        <ItemsStackPanel CacheLength="0" />
                    </ItemsPanelTemplate>
                    """
                ),
            ItemTemplate = (DataTemplate)
                XamlReader.Load(
                    """
                    <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                                  xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                      <Grid ColumnSpacing="10" Margin="0,4">
                        <Grid.ColumnDefinitions>
                          <ColumnDefinition Width="46"/>
                          <ColumnDefinition Width="*"/>
                        </Grid.ColumnDefinitions>
                        <Border Width="46" Height="58" Background="White" BorderBrush="#CED4D9" BorderThickness="1">
                          <Image x:Name="Thumbnail" Stretch="Uniform"/>
                        </Border>
                        <StackPanel Grid.Column="1" VerticalAlignment="Center">
                          <TextBlock x:Name="Caption" FontWeight="SemiBold"/>
                          <TextBlock x:Name="Detail" TextTrimming="CharacterEllipsis"/>
                          <TextBlock x:Name="InkStatus" Foreground="#007970" FontSize="12"/>
                        </StackPanel>
                      </Grid>
                    </DataTemplate>
                    """
                ),
        };
        _pdfPageList.ItemClick += (_, e) =>
        {
            if (e.ClickedItem is PdfPageRow row)
                NavigatePdf(row.Index);
        };
        _pdfPageList.ContainerContentChanging += PdfContainerChanged;
        Grid.SetRow(_pdfPageList, 1);
        panel.Children.Add(_pdfPageList);

        _pdfEmptyList = new TextBlock
        {
            Margin = new Thickness(10),
            TextWrapping = TextWrapping.Wrap,
            IsHitTestVisible = false,
        };
        Grid.SetRow(_pdfEmptyList, 1);
        panel.Children.Add(_pdfEmptyList);

        var actions = Row();
        _pdfBookmarkButton = Button(Loc.T("Pdf.BookmarkPage"), "\uE734", EditPdfBookmark);
        _pdfMoveUpBtn = Button(Loc.T("Pdf.MoveUp"), "\uE74A", () => MoveInsertedPdfPage(-1));
        _pdfMoveDownBtn = Button(Loc.T("Pdf.MoveDown"), "\uE74B", () => MoveInsertedPdfPage(1));
        _pdfDeleteInsertedBtn = Button(Loc.T("Pdf.DeleteInserted"), "\uE74D", DeleteInsertedPdfPage);
        actions.Children.Add(_pdfBookmarkButton);
        actions.Children.Add(_pdfMoveUpBtn);
        actions.Children.Add(_pdfMoveDownBtn);
        actions.Children.Add(_pdfDeleteInsertedBtn);
        actions.Children.Add(Button(Loc.T("Pdf.HidePane"), "\uE8BB", TogglePdfPages));
        Grid.SetRow(actions, 2);
        panel.Children.Add(actions);

        _pdfPagePane = Dock(
            panel,
            HorizontalAlignment.Left,
            VerticalAlignment.Stretch,
            new Thickness(12, 88, 0, 64)
        );
        _pdfPagePane.Visibility = Visibility.Collapsed;
        Canvas.SetZIndex(_pdfPagePane, 1);
        View.Children.Add(_pdfPagePane);
    }

    private void TogglePdfPages()
    {
        if (!InPdf)
            return;
        if (Presenting)
            _presentationPdfPaneOpen = !_presentationPdfPaneOpen;
        else
            _pdfPaneOpen = !_pdfPaneOpen;
        UpdatePdfPagePane();
    }

    private void UpdatePdfPagePane()
    {
        if (_pdfPagePane == null || _pdfPageList == null)
            return;
        bool visible = InPdf && (Presenting ? _presentationPdfPaneOpen : _pdfPaneOpen);
        _pdfPagePane.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        _pdfBookmarkButton!.Visibility = Presenting ? Visibility.Collapsed : Visibility.Visible;
        bool isInserted = InPdf && !Presenting && _pdfIndex >= 0 && _pdfIndex < _pdfPages.Count && _pdfPages[_pdfIndex].SourceIndex == null;
        _pdfMoveUpBtn!.Visibility = _pdfMoveDownBtn!.Visibility = _pdfDeleteInsertedBtn!.Visibility =
            isInserted ? Visibility.Visible : Visibility.Collapsed;
        if (isInserted)
        {
            _pdfMoveUpBtn.IsEnabled = _pdfIndex > 0;
            _pdfMoveDownBtn.IsEnabled = _pdfIndex < _pdfPages.Count - 1;
            _pdfDeleteInsertedBtn.IsEnabled = _pdfPages.Count > 1;
        }
        if (!visible)
        {
            StopPdfThumbnails();
            _pdfPageList.ItemsSource = null;
            if (!InPdf)
            {
                _pdfRows.Clear();
                _pdfPaneOpen = false;
            }
        }
        else if (_pdfPageList.ItemsSource == null)
            ApplyPdfFilter();
        else
            HighlightCurrentPdfRow();
    }

    private void RebuildPdfRows()
    {
        _pdfRows.Clear();
        _pdfRows.AddRange(_pdfPages.Select((sheet, index) => new PdfPageRow(index, sheet)));
        if (_pdfPagePane?.Visibility == Visibility.Visible)
            ApplyPdfFilter();
    }

    private void ApplyPdfFilter()
    {
        if (_pdfPagePane?.Visibility != Visibility.Visible || _pdfPageList == null)
            return;
        var rows = _pdfRows
            .Where(row =>
                _pdfFilter switch
                {
                    PdfPageFilter.Bookmarks => row.Sheet.Bookmark != null,
                    PdfPageFilter.Annotated => row.Sheet.Ink is { VisibleCount: > 0 } || row.Sheet.Objects is { Count: > 0 },
                    _ => true,
                }
            )
            .ToArray();
        StopPdfThumbnails();
        _pdfPageList.ItemsSource = rows;
        _pdfEmptyList!.Text =
            _pdfFilter == PdfPageFilter.Bookmarks
                ? "Chưa có bookmark."
                : "Chưa có trang đã ghi chú.";
        _pdfEmptyList.Visibility = rows.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        HighlightCurrentPdfRow();
    }

    private void HighlightCurrentPdfRow()
    {
        if (_pdfPageList?.ItemsSource is not PdfPageRow[] rows)
            return;
        var row = rows.FirstOrDefault(r => r.Index == _pdfIndex);
        if (_pdfPageList.SelectedItem == row)
            return;
        _pdfPageList.SelectedItem = row;
        if (row != null)
            _pdfPageList.ScrollIntoView(row);
    }

    private void UpdatePdfPageStatus(PdfSheet sheet)
    {
        if (
            _pdfIndex < _pdfRows.Count
            && _pdfRows[_pdfIndex].Sheet == sheet
            && _pdfPageList?.ContainerFromItem(_pdfRows[_pdfIndex]) is SelectorItem container
            && container.ContentTemplateRoot is FrameworkElement root
        )
            UpdatePdfRowLabels(root, _pdfRows[_pdfIndex]);
        if (
            _pdfPageList?.ItemsSource is PdfPageRow[] rows
            && _pdfFilter == PdfPageFilter.Annotated
            && (sheet.Ink is { VisibleCount: > 0 } || sheet.Objects is { Count: > 0 }) != rows.Any(row => row.Sheet == sheet)
        )
            ApplyPdfFilter();
    }

    private async void EditPdfBookmark()
    {
        if (!CanEdit || !InPdf)
            return;
        var page = _pdfPages[_pdfIndex];
        await Run(async () =>
        {
            var name = new TextBox
            {
                Text = page.Bookmark ?? "",
                PlaceholderText = "Tên bookmark",
                MaxLength = PdfProjectFile.MaxBookmarkLength,
            };
            var dialog = FeatureDialog(
                $"Bookmark trang {_pdfIndex + 1}",
                Loc.T("Sub.PdfBookmark"),
                "\uE8A4",
                Windows.UI.Color.FromArgb(255, 202, 114, 24),
                name,
                primary: Loc.T("Common.Save"),
                secondary: page.Bookmark == null ? "" : "Xóa bookmark",
                close: Loc.T("Common.Cancel"),
                defaultButton: ContentDialogButton.Primary,
                minWidth: 340
            );
            var result = await dialog.ShowAsync();
            if (result == ContentDialogResult.None)
                return;
            var text = result == ContentDialogResult.Secondary ? "" : name.Text.Trim();
            var bookmark = string.IsNullOrEmpty(text) ? null : text;
            if (page.Bookmark == bookmark)
                return;
            page.Bookmark = bookmark;
            MarkPdfChanged();
            if (_pdfFilter == PdfPageFilter.Bookmarks)
                ApplyPdfFilter();
        });
    }

    private void PdfContainerChanged(ListViewBase sender, ContainerContentChangingEventArgs e)
    {
        ClearPdfThumbnail(e.ItemContainer);
        if (!e.InRecycleQueue)
            e.RegisterUpdateCallback(1, PdfThumbnailReady);
    }

    private async void PdfThumbnailReady(ListViewBase sender, ContainerContentChangingEventArgs e)
    {
        if (
            _pdf is not { } source
            || _pdfPagePane?.Visibility != Visibility.Visible
            || e.Item is not PdfPageRow row
            || e.ItemContainer.ContentTemplateRoot is not FrameworkElement root
        )
            return;
        UpdatePdfRowLabels(root, row);
        if (
            row.Sheet.SourceIndex is not int index
            || root.FindName("Thumbnail") is not Image target
        )
            return;

        var container = e.ItemContainer;
        ClearPdfThumbnail(container);
        var request = new ThumbnailRequest(target, new CancellationTokenSource());
        _pdfThumbnails[container] = request;
        var token = request.Cancellation.Token;
        try
        {
            using var stream = new InMemoryRandomAccessStream();
            await source.RenderThumbnailAsync(index, stream, token);
            if (token.IsCancellationRequested)
                return;
            var bitmap = new BitmapImage();
            await bitmap.SetSourceAsync(stream);
            if (!token.IsCancellationRequested && _pdf == source)
                target.Source = bitmap;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceWarning("PDF thumbnail {0}: {1}", index + 1, ex.Message);
        }
    }

    private static void UpdatePdfRowLabels(FrameworkElement root, PdfPageRow row)
    {
        ((TextBlock)root.FindName("Caption")).Text = row.Caption;
        ((TextBlock)root.FindName("Detail")).Text = row.Detail;
        ((TextBlock)root.FindName("InkStatus")).Text = row.InkStatus;
    }

    private void ClearPdfThumbnail(SelectorItem container)
    {
        if (!_pdfThumbnails.Remove(container, out var request))
            return;
        request.Cancellation.Cancel();
        request.Cancellation.Dispose();
        request.Image.Source = null;
    }

    private void StopPdfThumbnails()
    {
        foreach (var container in _pdfThumbnails.Keys.ToArray())
            ClearPdfThumbnail(container);
    }
}
