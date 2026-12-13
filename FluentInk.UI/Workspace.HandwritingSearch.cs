using System.Runtime.CompilerServices;
using FluentInk.InkEngine;
using Windows.Foundation;
using Windows.System;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;

namespace FluentInk.UI;

internal sealed partial class Workspace
{
    private sealed record InkSearchPage(InkDocument Ink, int? PdfIndex);

    private sealed record InkSearchHit(
        InkSearchPage Page,
        HandwritingSearchEntry Entry,
        string Location,
        HandwritingSearchMatch Match
    );

    private sealed record CachedTranscript(
        (long Ink, int Visibility) Revision, HandwritingSearchEntry[] Entries);

    private readonly ConditionalWeakTable<
        InkDocument,
        Dictionary<HandwritingLanguage, CachedTranscript>
    > _inkSearchCache = new();
    private HandwritingLanguage _searchLanguage = HandwritingLanguage.Vietnamese;
    private ContentDialog? _searchDialog;
    private Rect? _searchInkBounds;
    private readonly Border _searchHighlight = new()
    {
        Background = Brush(Color.FromArgb(60, 255, 197, 34)),
        BorderBrush = Brush(Color.FromArgb(255, 194, 125, 0)),
        BorderThickness = new Thickness(2),
        CornerRadius = new CornerRadius(5),
        Visibility = Visibility.Collapsed,
        IsHitTestVisible = false,
    };

    private void BuildHandwritingSearch()
    {
        var layer = new Canvas { IsHitTestVisible = false };
        layer.Children.Add(_searchHighlight);
        _field.Children.Add(layer);
    }

    private async void ShowHandwritingSearch()
    {
        if (!CanEdit)
            return;
        await Run(async () =>
        {
            InkSearchPage[] pages =
                InPdf
                    ? _pdfPages
                        .Select((page, index) => (page.Ink, index))
                        .Where(page => page.Ink is { VisibleCount: > 0 })
                        .Select(page => new InkSearchPage(page.Ink!, page.index))
                        .ToArray()
                : _document.VisibleCount > 0 ? [new(_document, null)]
                : [];
            using var cancellation = new CancellationTokenSource();
            var query = new TextBox { Header = "Từ hoặc cụm từ", MaxLength = 200 };
            var language = new ComboBox
            {
                Header = "Ngôn ngữ chữ viết",
                ItemsSource = new[] { "Tiếng Việt (beta)", "English" },
                SelectedIndex = (int)_searchLanguage,
            };
            var submit = Button("Tìm", null, () => { });
            var options = Row();
            options.Children.Add(language);
            submit.VerticalAlignment = VerticalAlignment.Bottom;
            options.Children.Add(submit);
            var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
            var languageHint = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 420,
                Text = "Tìm kiếm tiếng Việt đang thử nghiệm. Hãy đối chiếu kết quả có nhãn “Có thể sai dấu” với nét gốc.",
            };
            void UpdateLanguageHint() =>
                languageHint.Visibility = language.SelectedIndex == (int)HandwritingLanguage.Vietnamese
                    ? Visibility.Visible : Visibility.Collapsed;
            language.SelectionChanged += (_, _) => UpdateLanguageHint();
            UpdateLanguageHint();
            var list = new ListView { MaxHeight = 300, IsItemClickEnabled = true };
            AutomationProperties.SetName(list, "Kết quả tìm chữ viết tay");
            var panel = new StackPanel { Spacing = 8 };
            panel.Children.Add(query);
            panel.Children.Add(options);
            panel.Children.Add(languageHint);
            panel.Children.Add(status);
            panel.Children.Add(list);
            var dialog = new ContentDialog
            {
                XamlRoot = View.XamlRoot,
                Title = InPdf ? "Tìm chữ viết tay trong PDF" : "Tìm chữ viết tay trong sổ",
                Content = panel,
                CloseButtonText = "Đóng",
            };
            Task? search = null;
            InkSearchHit[] hits = [];
            InkSearchHit? picked = null;

            async Task Search()
            {
                var term = HandwritingSearchIndex.Normalize(query.Text);
                if (term.Length == 0)
                {
                    status.Text = "Nhập từ hoặc cụm từ cần tìm.";
                    query.Focus(FocusState.Programmatic);
                    return;
                }
                _searchLanguage = (HandwritingLanguage)language.SelectedIndex;
                submit.IsEnabled = query.IsEnabled = language.IsEnabled = false;
                hits = [];
                list.ItemsSource = null;
                status.Text = "Đang tìm trên máy…";
                try
                {
                    hits = await FindHandwriting(
                        pages,
                        _searchLanguage,
                        term,
                        status,
                        cancellation.Token
                    );
                    cancellation.Token.ThrowIfCancellationRequested();
                    list.ItemsSource = hits.Select(hit => new TextBlock
                        {
                            Text =
                                hit.Match == HandwritingSearchMatch.PossibleDiacritics
                                    ? $"{hit.Location} · Có thể sai dấu · {hit.Entry.Text}"
                                    : $"{hit.Location} · {hit.Entry.Text}",
                            TextWrapping = TextWrapping.Wrap,
                        })
                        .ToArray();
                    status.Text =
                        hits.Length == 0
                            ? "Không tìm thấy cụm nét phù hợp."
                            : $"{hits.Length:N0} kết quả";
                }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
                catch (Exception ex)
                {
                    if (!cancellation.IsCancellationRequested)
                        status.Text = ex.Message;
                }
                finally
                {
                    if (!cancellation.IsCancellationRequested)
                        submit.IsEnabled = query.IsEnabled = language.IsEnabled = true;
                }
            }

            void Submit()
            {
                if (search is not { IsCompleted: false })
                    search = Search();
            }

            submit.Click += (_, _) => Submit();
            query.KeyDown += (_, e) =>
            {
                if (e.Key != VirtualKey.Enter)
                    return;
                e.Handled = true;
                Submit();
            };
            void OpenResult(int index)
            {
                if (picked != null || index < 0 || index >= hits.Length)
                    return;
                picked = hits[index];
                dialog.Hide();
            }
            list.ItemClick += (_, e) =>
            {
                int index = list.Items.IndexOf(e.ClickedItem);
                OpenResult(index);
            };
            list.KeyDown += (_, e) =>
            {
                if (e.Key != VirtualKey.Enter || list.SelectedIndex < 0)
                    return;
                e.Handled = true;
                OpenResult(list.SelectedIndex);
            };
            dialog.Opened += (_, _) => query.Focus(FocusState.Programmatic);
            _searchDialog = dialog;
            try
            {
                await dialog.ShowAsync();
            }
            finally
            {
                cancellation.Cancel();
                if (search != null)
                    await search;
                _searchDialog = null;
            }
            if (picked != null && !_closeAfterOperation)
                await RevealHandwriting(picked);
        });
    }

    private async Task<InkSearchHit[]> FindHandwriting(
        InkSearchPage[] pages,
        HandwritingLanguage language,
        string query,
        TextBlock status,
        CancellationToken cancellationToken
    )
    {
        using var builder = new HandwritingSearchIndex.Builder(language);
        var pattern = new HandwritingSearchIndex.Query(query, language);
        var results = new List<InkSearchHit>();
        for (int i = 0; i < pages.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var page = pages[i];
            var cache = _inkSearchCache.GetOrCreateValue(page.Ink);
            var revision = (page.Ink.Revision, page.Ink.Layers.VisibilityRevision);
            if (!cache.TryGetValue(language, out var transcript) || transcript.Revision != revision)
            {
                status.Text = page.PdfIndex is { } index
                    ? $"Đang nhận dạng trang {index + 1} ({i + 1}/{pages.Length} trang có mực)…"
                    : "Đang nhận dạng nét trong sổ…";
                var entries = await builder.IndexAsync(
                    page.Ink.All.Select(item => item.Value).ToArray(),
                    cancellationToken
                );
                transcript = new(revision, entries);
                cache[language] = transcript;
            }
            foreach (var entry in transcript.Entries)
            {
                var match = pattern.Match(entry);
                if (match != HandwritingSearchMatch.None)
                    results.Add(new(page, entry, SearchLocation(page, entry.Bounds), match));
            }
        }
        return results.OrderBy(hit => hit.Match).ToArray();
    }

    private string SearchLocation(InkSearchPage page, Rect bounds)
    {
        if (page.PdfIndex is { } index)
            return $"Trang {index + 1}";
        var center = new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
        return _frames.FirstOrDefault(frame => frame.Bounds.Contains(center))?.Name
            ?? (_a4 ? "Trang A4" : "Canvas");
    }

    private async Task RevealHandwriting(InkSearchHit hit)
    {
        if (hit.Page.PdfIndex is { } index && index != _pdfIndex)
            DisplayPdfSheet(index, await ReadPdfSheet(_pdf!, _pdfPages[index]));
        ClearSelection();
        _searchInkBounds = hit.Entry.Bounds;
        var (left, top, width, height) = FrameViewport();
        if (InPdf && _pdfPaneOpen && width >= 360)
        {
            left = 248;
            width = Math.Max(1, _field.ActualWidth - left);
        }
        var bounds = hit.Entry.Bounds;
        _zoom = Math.Clamp(
            Math.Min(
                Math.Max(1, width - 48) / Math.Max(1, bounds.Width),
                Math.Max(1, height - 32) / Math.Max(1, bounds.Height)
            ),
            .125,
            Math.Max(1.5, _zoom)
        );
        _x = left + width / 2 - (bounds.X + bounds.Width / 2) * _zoom;
        _y = top + height / 2 - (bounds.Y + bounds.Height / 2) * _zoom;
        Refresh();
    }

    private void UpdateSearchHighlight()
    {
        if (_searchInkBounds is not { } bounds)
            return;
        var position = Screen(new(bounds.X, bounds.Y));
        _searchHighlight.Width = Math.Max(1, bounds.Width * _zoom) + 10;
        _searchHighlight.Height = Math.Max(1, bounds.Height * _zoom) + 8;
        Canvas.SetLeft(_searchHighlight, position.X - 5);
        Canvas.SetTop(_searchHighlight, position.Y - 4);
        _searchHighlight.Visibility = Visibility.Visible;
    }

    private void ClearSearchHighlight()
    {
        _searchInkBounds = null;
        _searchHighlight.Visibility = Visibility.Collapsed;
    }
}
