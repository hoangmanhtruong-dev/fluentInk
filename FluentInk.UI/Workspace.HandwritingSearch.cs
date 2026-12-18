using System.Runtime.CompilerServices;
using FluentInk.InkEngine;
using FluentInk.PdfEngine;
using FluentInk.UI.Services;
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
        HandwritingSearchEntry? Entry,
        string Location,
        HandwritingSearchMatch Match,
        bool IsPdfText = false,
        string? PdfSnippet = null
    );

    private sealed record CachedTranscript(
        (long Ink, int Visibility) Revision, HandwritingSearchEntry[] Entries);

    private readonly ConditionalWeakTable<
        InkDocument,
        Dictionary<HandwritingLanguage, CachedTranscript>
    > _inkSearchCache = new();
    private (string PdfPath, string[] Texts)? _pdfTextIndexCache;
    private readonly DispatcherTimer _idleIndexTimer = new() { Interval = TimeSpan.FromSeconds(6) };
    private CancellationTokenSource? _idleIndexCts;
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
        _searchLanguage = Loc.CurrentLanguage == "vi"
            ? HandwritingLanguage.Vietnamese
            : HandwritingLanguage.English;
        _idleIndexTimer.Tick += OnIdleIndexTick;
    }

    private void ScheduleIdleHandwritingIndex()
    {
        CancelIdleHandwritingIndex();
        if (Presenting || _wet || _busy || _document.VisibleCount == 0 || _document.Count > 1500)
            return;
        _idleIndexTimer.Stop();
        _idleIndexTimer.Start();
    }

    private void CancelIdleHandwritingIndex()
    {
        _idleIndexTimer.Stop();
        if (_idleIndexCts != null)
        {
            try { _idleIndexCts.Cancel(); _idleIndexCts.Dispose(); } catch { }
            _idleIndexCts = null;
        }
    }

    private async void OnIdleIndexTick(object? sender, object e)
    {
        _idleIndexTimer.Stop();
        if (Presenting || _wet || _busy || _document.VisibleCount == 0)
            return;

        var doc = _document;
        var lang = Loc.CurrentLanguage == "vi" ? HandwritingLanguage.Vietnamese : _searchLanguage;
        var cache = _inkSearchCache.GetOrCreateValue(doc);
        var rev = (doc.Revision, doc.Layers.VisibilityRevision);
        if (cache.TryGetValue(lang, out var existing) && existing.Revision == rev)
            return;

        _idleIndexCts = new CancellationTokenSource();
        var ct = _idleIndexCts.Token;
        try
        {
            var strokes = doc.All.Select(item => item.Value).ToArray();
            if (strokes.Length == 0) return;
            using var builder = new HandwritingSearchIndex.Builder(lang);
            var entries = await builder.IndexAsync(strokes, ct);
            if (!ct.IsCancellationRequested && doc.Revision == rev.Revision)
                cache[lang] = new(rev, entries);
        }
        catch { }
        finally
        {
            _idleIndexCts?.Dispose();
            _idleIndexCts = null;
        }
    }

    private async void ShowHandwritingSearch()
    {
        if (!CanEdit)
            return;
        CancelIdleHandwritingIndex();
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
            var query = new TextBox { Header = Loc.T("Search.QueryHeader"), MaxLength = 200 };
            var language = new ComboBox
            {
                Header = Loc.T("Search.LanguageHeader"),
                ItemsSource = new[] { Loc.T("Search.LangVi"), Loc.T("Search.LangEn") },
                SelectedIndex = (int)_searchLanguage,
            };
            var submit = Button(Loc.T("Search.SubmitBtn"), null, () => { });
            var options = Row();
            options.Children.Add(language);
            submit.VerticalAlignment = VerticalAlignment.Bottom;
            options.Children.Add(submit);
            var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
            var languageHint = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 420,
                Text = Loc.T("Search.ViBetaHint"),
            };
            var downloadBar = new ProgressBar { Minimum = 0, Maximum = 1, Visibility = Visibility.Collapsed };
            var downloadBtn = Button(Loc.T("Settings.OcrDownload"), null, () => { });
            void UpdateLanguageHint()
            {
                bool vi = language.SelectedIndex == (int)HandwritingLanguage.Vietnamese;
                languageHint.Visibility = vi ? Visibility.Visible : Visibility.Collapsed;
                downloadBtn.Visibility = vi && !VietnameseModelManager.IsInstalled()
                    ? Visibility.Visible : Visibility.Collapsed;
            }
            language.SelectionChanged += (_, _) => UpdateLanguageHint();
            UpdateLanguageHint();
            var list = new ListView { MaxHeight = 300, IsItemClickEnabled = true };
            AutomationProperties.SetName(list, Loc.T("Search.ResultsName"));
            var panel = new StackPanel { Spacing = 8 };
            panel.Children.Add(query);
            panel.Children.Add(options);
            panel.Children.Add(languageHint);
            panel.Children.Add(downloadBtn);
            panel.Children.Add(downloadBar);
            panel.Children.Add(status);
            panel.Children.Add(list);
            var dialog = FeatureDialog(
                Loc.T(InPdf ? "Search.TitlePdf" : "Search.TitleNotebook"),
                Loc.T("Sub.HandwritingSearch"),
                "\uE721",
                Color.FromArgb(255, 0, 134, 120),
                panel,
                close: Loc.T("Common.Close"),
                defaultButton: ContentDialogButton.Close,
                minWidth: 460,
                maxHeight: 520
            );
            downloadBtn.Click += async (_, _) =>
            {
                downloadBtn.IsEnabled = submit.IsEnabled = false;
                downloadBar.Visibility = Visibility.Visible;
                try
                {
                    var progress = new Progress<(string FileName, double Fraction)>(p =>
                    {
                        downloadBar.Value = p.Fraction;
                        status.Text = Loc.F("Settings.OcrDownloading", p.FileName, p.Fraction);
                    });
                    await VietnameseModelManager.DownloadAsync(progress, cancellation.Token);
                    status.Text = Loc.T("Settings.OcrDone");
                }
                catch (OperationCanceledException) { }
                catch (Exception ex)
                {
                    status.Text = ex.Message;
                }
                finally
                {
                    downloadBar.Visibility = Visibility.Collapsed;
                    downloadBtn.IsEnabled = submit.IsEnabled = true;
                    UpdateLanguageHint();
                }
            };
            Task? search = null;
            InkSearchHit[] hits = [];
            InkSearchHit? picked = null;

            async Task Search()
            {
                var term = HandwritingSearchIndex.Normalize(query.Text);
                if (term.Length == 0)
                {
                    status.Text = Loc.T("Search.EmptyPrompt");
                    query.Focus(FocusState.Programmatic);
                    return;
                }
                _searchLanguage = (HandwritingLanguage)language.SelectedIndex;
                submit.IsEnabled = query.IsEnabled = language.IsEnabled = false;
                hits = [];
                list.ItemsSource = null;
                status.Text = Loc.T("Search.Searching");
                try
                {
                    var inkHits = await FindHandwriting(
                        pages,
                        _searchLanguage,
                        term,
                        status,
                        cancellation.Token
                    );
                    var pdfTextHits = InPdf && _pdf != null
                        ? await FindPdfTextHitsAsync(query.Text.Trim(), cancellation.Token)
                        : [];

                    hits = pdfTextHits.Concat(inkHits).ToArray();
                    cancellation.Token.ThrowIfCancellationRequested();
                    list.ItemsSource = hits.Select(hit => new TextBlock
                        {
                            Text = hit.IsPdfText
                                ? $"[PDF] {hit.Location} · {hit.PdfSnippet}"
                                : hit.Match == HandwritingSearchMatch.PossibleDiacritics
                                    ? $"{hit.Location} · {Loc.T("Search.PossibleDiacritics")} · {hit.Entry?.Text}"
                                    : $"{hit.Location} · {hit.Entry?.Text}",
                            TextWrapping = TextWrapping.Wrap,
                        })
                        .ToArray();
                    status.Text =
                        hits.Length == 0
                            ? Loc.T("Search.NoResults")
                            : Loc.F("Search.ResultCount", hits.Length);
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

    private async Task<InkSearchHit[]> FindPdfTextHitsAsync(string rawQuery, CancellationToken ct)
    {
        if (!InPdf || _pdf == null || string.IsNullOrWhiteSpace(rawQuery))
            return [];

        string pdfPath = _pdf.Path;
        string[] pageTexts;
        if (_pdfTextIndexCache is { } cached && string.Equals(cached.PdfPath, pdfPath, StringComparison.OrdinalIgnoreCase))
        {
            pageTexts = cached.Texts;
        }
        else
        {
            pageTexts = await Task.Run(() => PdfTextExtractor.ExtractAllPageTexts(pdfPath, ct), ct);
            _pdfTextIndexCache = (pdfPath, pageTexts);
        }

        var results = new List<InkSearchHit>();
        for (int p = 0; p < _pdfPages.Count; p++)
        {
            if (_pdfPages[p].SourceIndex is not { } srcIdx || srcIdx < 0 || srcIdx >= pageTexts.Length)
                continue;
            var text = pageTexts[srcIdx];
            if (string.IsNullOrEmpty(text))
                continue;
            int idx = text.IndexOf(rawQuery, StringComparison.CurrentCultureIgnoreCase);
            if (idx < 0)
                continue;
            int start = Math.Max(0, idx - 28);
            int len = Math.Min(text.Length - start, rawQuery.Length + 64);
            string snippet = (start > 0 ? "…" : "") + text.Substring(start, len).Trim() + (start + len < text.Length ? "…" : "");
            var pageDoc = _pdfPages[p].Ink ?? _document;
            results.Add(new InkSearchHit(
                new InkSearchPage(pageDoc, p),
                null,
                Loc.F("Search.PageLabel", p + 1),
                HandwritingSearchMatch.Exact,
                IsPdfText: true,
                PdfSnippet: snippet
            ));
        }
        return results.ToArray();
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
                    ? Loc.F("Search.IndexingPdfPage", index + 1, i + 1, pages.Length)
                    : Loc.T("Search.IndexingNotebook");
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
            return Loc.F("Search.PageLabel", index + 1);
        var center = new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
        return _frames.FirstOrDefault(frame => frame.Bounds.Contains(center))?.Name
            ?? (_a4 ? Loc.T("Page.A4") : "Canvas");
    }

    private async Task RevealHandwriting(InkSearchHit hit)
    {
        if (hit.Page.PdfIndex is { } index && index != _pdfIndex)
            DisplayPdfSheet(index, await ReadPdfSheet(_pdf!, _pdfPages[index]));
        ClearSelection();
        if (hit.IsPdfText || hit.Entry == null)
        {
            FitPdf();
            Refresh();
            ShowToast(Loc.F("Search.JumpedToPdfPage", (hit.Page.PdfIndex ?? 0) + 1), NoticeTone.Info);
            return;
        }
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
