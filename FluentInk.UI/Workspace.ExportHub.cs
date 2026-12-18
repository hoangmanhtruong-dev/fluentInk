using System.IO;
using FluentInk.Core;
using FluentInk.InkEngine;
using FluentInk.PdfEngine;
using FluentInk.UI.Services;
using Microsoft.Win32;
using Windows.Foundation;
using Windows.Storage.Streams;
using Windows.UI;
using Windows.UI.Text;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;
using WpfControls = System.Windows.Controls;
using WpfDocuments = System.Windows.Documents;
using WpfImaging = System.Windows.Media.Imaging;
using WpfMedia = System.Windows.Media;

namespace FluentInk.UI;

internal sealed partial class Workspace
{
    private enum ExportHubMode
    {
        Png,
        Jpg,
        Webp,
        NotebookPdf,
        AnnotatedPdf,
        PdfSummary,
        FramesPdf,
    }

    private enum ExportStudioAction
    {
        None,
        ExportFile,
        CopyImage,
        Print,
    }

    private enum ExportBgOption
    {
        White,
        Board,
        Transparent,
    }

    private enum PageRangeMode
    {
        All,
        Current,
        Custom,
    }

    // Exact signature preserved for VerifyRecovery --v4 reflection check.
    private (int Width, int Height, bool Clamped) EstimatePngDimensions(bool selectedOnly, double requestedScale)
    {
        var page = CurrentPageSize;
        var viewportOrigin = World(new Point(0, 0));
        var region = page is { } paper
            ? new Rect(0, 0, paper.Width, paper.Height)
            : new Rect(
                viewportOrigin.X,
                viewportOrigin.Y,
                Math.Max(1, _field.ActualWidth / _zoom),
                Math.Max(1, _field.ActualHeight / _zoom));
        if (selectedOnly && _selected.Count > 0)
        {
            var selection = Bounds();
            region = new Rect(selection.X - 3, selection.Y - 3, selection.Width + 6, selection.Height + 6);
            if (page is { } clipped)
                region.Intersect(new Rect(0, 0, clipped.Width, clipped.Height));
        }
        if (region.IsEmpty || region.Width <= 0 || region.Height <= 0)
            return (0, 0, false);

        double maxScale = Math.Min(
            4096 / Math.Max(region.Width, region.Height),
            Math.Sqrt(8_000_000 / (region.Width * region.Height)));
        double effectiveScale = Math.Min(requestedScale, maxScale);
        bool clamped = requestedScale > maxScale + 0.01;
        int pw = Math.Max(1, (int)Math.Round(region.Width * effectiveScale));
        int ph = Math.Max(1, (int)Math.Round(region.Height * effectiveScale));
        return (pw, ph, clamped);
    }

    internal static int[]? ParsePageRange(string? input, int totalPages)
    {
        if (totalPages <= 0 || string.IsNullOrWhiteSpace(input))
            return null;
        var selected = new SortedSet<int>();
        foreach (var rawPart in input.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int dash = rawPart.IndexOf('-');
            if (dash < 0)
            {
                if (!int.TryParse(rawPart, out int p) || p < 1 || p > totalPages)
                    return null;
                selected.Add(p - 1);
            }
            else
            {
                string left = rawPart[..dash].Trim();
                string right = rawPart[(dash + 1)..].Trim();
                if (!int.TryParse(left, out int start) || !int.TryParse(right, out int end)
                    || start < 1 || end < 1 || start > totalPages || end > totalPages || start > end)
                    return null;
                for (int p = start; p <= end; p++)
                    selected.Add(p - 1);
            }
        }
        return selected.Count > 0 ? selected.ToArray() : null;
    }

    private async void QuickExportNotebookPdf()
    {
        if (!CanEdit || InPdf)
            return;
        bool printWhite = _settings?.Data.LastNotebookPrintWhite ?? false;
        await Run(() => SaveNotebookPdfWithPickerAsync(printWhite));
    }

    private async void QuickPrintDocument()
    {
        if (!CanEdit)
            return;
        await Run(() => PrintExportAsync(
            selectedOnly: _selected.Count > 0,
            printWhite: _settings?.Data.LastNotebookPrintWhite ?? false,
            pageIndices: null));
    }

    private async void ShowExportHub()
    {
        if (!CanEdit)
            return;

        ExportStudioAction chosenAction = ExportStudioAction.None;
        ExportHubMode chosenMode = ExportHubMode.Png;
        bool chosenSelectedOnly = false;
        ExportBgOption chosenBg = ExportBgOption.White;
        double chosenScale = 2.0;
        bool chosenNotebookPrintWhite = _settings?.Data.LastNotebookPrintWhite ?? false;
        int[]? chosenPageIndices = null;

        await Run(async () =>
        {
            var modes = new List<(ExportHubMode Mode, string Title, string Desc, string Glyph, Color Accent)>
            {
                (ExportHubMode.Png, Loc.T("ExportHub.PngTitle"), Loc.T("ExportHub.PngDesc"), "\uEB9F", Color.FromArgb(255, 28, 152, 92)),
                (ExportHubMode.Jpg, Loc.T("ExportHub.JpgTitle"), Loc.T("ExportHub.JpgDesc"), "\uE91B", Color.FromArgb(255, 32, 126, 198)),
                (ExportHubMode.Webp, Loc.T("ExportHub.WebpTitle"), Loc.T("ExportHub.WebpDesc"), "\uE8B9", Color.FromArgb(255, 0, 148, 134)),
            };
            if (InPdf)
            {
                modes.Add((ExportHubMode.AnnotatedPdf, Loc.T("ExportHub.AnnotatedPdfTitle"), Loc.T("ExportHub.AnnotatedPdfDesc"), "\uEA90", Color.FromArgb(255, 0, 134, 120)));
                modes.Add((ExportHubMode.PdfSummary, Loc.T("ExportHub.SummaryPdfTitle"), Loc.T("ExportHub.SummaryPdfDesc"), "\uE8FD", Color.FromArgb(255, 202, 114, 24)));
            }
            else
            {
                modes.Add((ExportHubMode.NotebookPdf, Loc.T("ExportHub.NotebookPdfTitle"), Loc.T("ExportHub.NotebookPdfDesc"), "\uEA90", Color.FromArgb(255, 0, 134, 120)));
                if (HasFrameCanvas && _frames.Count > 0)
                    modes.Add((ExportHubMode.FramesPdf, Loc.T("ExportHub.FramesPdfTitle"), Loc.T("ExportHub.FramesPdfDesc"), "\uE786", Color.FromArgb(255, 110, 80, 182)));
            }

            ExportHubMode activeMode = ExportHubMode.Png;
            bool selectionAvailable = _selected.Count > 0;
            bool areaLasso = selectionAvailable;
            ExportBgOption bgOption = (_settings?.Data.LastPngTransparent == true)
                ? ExportBgOption.Transparent
                : ExportBgOption.White;
            int scaleChoice = (_settings?.Data.LastPngScale ?? 2.0) switch
            {
                <= 1.2 => 0,
                >= 2.6 => 2,
                _ => 1,
            };
            bool nbPrintWhite = _settings?.Data.LastNotebookPrintWhite ?? false;
            PageRangeMode rangeMode = PageRangeMode.All;
            string customRangeText = "";
            int totalPages = InPdf ? _pdfPages.Count : _notebookPages.Count;
            int currentPageIndex = InPdf ? _pdfIndex : _notebookPageIndex;

            bool isImageMode(ExportHubMode m) => m is ExportHubMode.Png or ExportHubMode.Jpg or ExportHubMode.Webp;

            var modeGrid = new Grid { ColumnSpacing = 8, RowSpacing = 8 };
            modeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            modeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            int rows = (modes.Count + 1) / 2;
            for (int r = 0; r < rows; r++)
                modeGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var modeButtons = new List<(ExportHubMode Mode, Button Btn)>();
            var optionsHost = new StackPanel { Spacing = 10, HorizontalAlignment = HorizontalAlignment.Stretch };

            // Right column: Live Thumbnail Preview + Dimensions + 3 Actions
            var previewImage = new Image
            {
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                MaxHeight = 175,
                MaxWidth = 240,
            };
            var previewStatus = new TextBlock
            {
                Text = Loc.T("ExportHub.PreviewRendering"),
                FontSize = 11.5,
                Foreground = _theme.TextSecondary,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
            };
            var previewContainer = new Grid { Height = 182 };
            previewContainer.Children.Add(previewStatus);
            previewContainer.Children.Add(previewImage);

            var previewBackdrop = new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(6),
                Background = Brush(_theme.IsDark
                    ? Color.FromArgb(140, 20, 26, 28)
                    : Color.FromArgb(255, 232, 236, 238)),
                BorderBrush = _theme.DockBorder,
                BorderThickness = new Thickness(1),
                Child = previewContainer,
            };

            var dimReadout = new TextBlock
            {
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = _theme.TextPrimary,
                TextWrapping = TextWrapping.Wrap,
            };
            var dimWarn = new TextBlock
            {
                FontSize = 11,
                Foreground = Brush(Color.FromArgb(255, 202, 114, 24)),
                TextWrapping = TextWrapping.Wrap,
                Visibility = Visibility.Collapsed,
            };

            CancellationTokenSource? previewCts = null;
            ContentDialog? dialog = null;
            Button exportActionBtn = null!;
            Button copyActionBtn = null!;
            Button printActionBtn = null!;

            int[]? ResolveCurrentPageIndices(out bool valid)
            {
                valid = true;
                if (activeMode is not (ExportHubMode.NotebookPdf or ExportHubMode.AnnotatedPdf))
                    return null;
                if (rangeMode == PageRangeMode.All)
                    return null;
                if (rangeMode == PageRangeMode.Current)
                    return [Math.Clamp(currentPageIndex, 0, Math.Max(0, totalPages - 1))];
                var parsed = ParsePageRange(customRangeText, totalPages);
                if (parsed == null)
                {
                    valid = false;
                    return null;
                }
                return parsed;
            }

            void UpdateActionAvailability()
            {
                bool canExport = true;
                if (activeMode == ExportHubMode.PdfSummary)
                    canExport = _pdfPages.Any(p => p.Ink?.VisibleCount > 0);
                else if (activeMode is ExportHubMode.NotebookPdf or ExportHubMode.AnnotatedPdf)
                    _ = ResolveCurrentPageIndices(out canExport);

                if (exportActionBtn != null)
                    exportActionBtn.IsEnabled = canExport;
            }

            void RefreshDimensionReadout()
            {
                double reqScale = scaleChoice switch { 0 => 1.0, 2 => 3.0, _ => 2.0 };
                bool sel = isImageMode(activeMode) && areaLasso && selectionAvailable;
                var (pw, ph, clamped) = EstimatePngDimensions(sel, reqScale);
                double mp = (pw * (double)ph) / 1_000_000.0;
                dimReadout.Text = Loc.F("ExportHub.PreviewSize", pw, ph, mp);
                if (isImageMode(activeMode) && clamped)
                {
                    dimWarn.Text = Loc.F("ExportHub.ClampedWarning", pw, ph);
                    dimWarn.Visibility = Visibility.Visible;
                }
                else
                {
                    dimWarn.Visibility = Visibility.Collapsed;
                }
            }

            async void SchedulePreviewRefresh()
            {
                previewCts?.Cancel();
                previewCts?.Dispose();
                var cts = new CancellationTokenSource();
                previewCts = cts;
                var token = cts.Token;

                RefreshDimensionReadout();
                previewStatus.Text = Loc.T("ExportHub.PreviewRendering");
                previewStatus.Visibility = Visibility.Visible;

                try
                {
                    await Task.Delay(50, token);
                    bool sel = isImageMode(activeMode) && areaLasso && selectionAvailable;
                    bool transparent = isImageMode(activeMode)
                        && activeMode != ExportHubMode.Jpg
                        && bgOption == ExportBgOption.Transparent;
                    bool useBoard = activeMode switch
                    {
                        ExportHubMode.NotebookPdf => !nbPrintWhite && EffectiveBoardColor != BoardColor.White,
                        _ when isImageMode(activeMode) => bgOption == ExportBgOption.Board,
                        _ => false,
                    };

                    var bmp = await RenderExportBitmapAsync(
                        selectedOnly: sel,
                        transparent: transparent,
                        useBoardBg: useBoard,
                        requestedScale: 1.0,
                        maxPreviewSide: 360
                    );
                    if (token.IsCancellationRequested)
                        return;

                    byte[] pngBytes = await Task.Run(() =>
                    {
                        var src = WpfImaging.BitmapSource.Create(
                            bmp.Width,
                            bmp.Height,
                            96,
                            96,
                            WpfMedia.PixelFormats.Pbgra32,
                            null,
                            bmp.PremultipliedBgra,
                            bmp.Width * 4
                        );
                        var enc = new WpfImaging.PngBitmapEncoder();
                        enc.Frames.Add(WpfImaging.BitmapFrame.Create(src));
                        using var ms = new MemoryStream();
                        enc.Save(ms);
                        return ms.ToArray();
                    }, token);
                    if (token.IsCancellationRequested)
                        return;

                    using var ras = new InMemoryRandomAccessStream();
                    using (var writer = new DataWriter(ras.GetOutputStreamAt(0)))
                    {
                        writer.WriteBytes(pngBytes);
                        await writer.StoreAsync();
                    }
                    ras.Seek(0);
                    var uwpImg = new BitmapImage();
                    await uwpImg.SetSourceAsync(ras);
                    if (!token.IsCancellationRequested)
                    {
                        previewImage.Source = uwpImg;
                        previewStatus.Visibility = Visibility.Collapsed;
                    }
                }
                catch (OperationCanceledException)
                {
                }
                catch
                {
                    if (!token.IsCancellationRequested)
                    {
                        previewImage.Source = null;
                        previewStatus.Text = Loc.T("ExportHub.PreviewUnavailable");
                        previewStatus.Visibility = Visibility.Visible;
                    }
                }
            }

            void PaintModes()
            {
                foreach (var (mode, btn) in modeButtons)
                {
                    bool selected = mode == activeMode;
                    btn.Background = selected
                        ? _theme.ActiveChip
                        : Brush(Color.FromArgb(_theme.IsDark ? (byte)26 : (byte)12, 128, 140, 148));
                    btn.BorderBrush = selected ? _theme.AccentBrush : _theme.DockBorder;
                    btn.BorderThickness = new Thickness(selected ? 1.5 : 1);
                }
            }

            void RebuildOptions()
            {
                optionsHost.Children.Clear();

                if (isImageMode(activeMode))
                {
                    if (activeMode == ExportHubMode.Jpg && bgOption == ExportBgOption.Transparent)
                        bgOption = ExportBgOption.White;

                    var areaChoices = new List<(bool Lasso, string Label)>
                    {
                        (false, CurrentPageSize == null ? Loc.T("ExportHub.AreaViewport") : Loc.T("ExportHub.AreaPage")),
                    };
                    if (selectionAvailable)
                        areaChoices.Add((true, Loc.T("ExportHub.AreaLasso")));

                    optionsHost.Children.Add(BuildChipGroup(
                        Loc.T("ExportHub.AreaHeader"),
                        areaChoices.Select(c => c.Label).ToArray(),
                        areaLasso && selectionAvailable ? 1 : 0,
                        idx =>
                        {
                            areaLasso = areaChoices[idx].Lasso;
                            SchedulePreviewRefresh();
                        }));

                    var bgChoices = new List<(ExportBgOption Opt, string Label)>
                    {
                        (ExportBgOption.White, Loc.T("ExportHub.BgWhite")),
                    };
                    if (!InPdf && EffectiveBoardColor != BoardColor.White)
                        bgChoices.Add((ExportBgOption.Board, Loc.T("ExportHub.BgBoard")));
                    if (activeMode != ExportHubMode.Jpg)
                        bgChoices.Add((ExportBgOption.Transparent, Loc.T("ExportHub.BgTransparent")));

                    int bgIdx = bgChoices.FindIndex(c => c.Opt == bgOption);
                    if (bgIdx < 0)
                    {
                        bgIdx = 0;
                        bgOption = bgChoices[0].Opt;
                    }
                    optionsHost.Children.Add(BuildChipGroup(
                        Loc.T("ExportHub.BgHeader"),
                        bgChoices.Select(c => c.Label).ToArray(),
                        bgIdx,
                        idx =>
                        {
                            bgOption = bgChoices[idx].Opt;
                            SchedulePreviewRefresh();
                        }));

                    optionsHost.Children.Add(BuildChipGroup(
                        Loc.T("ExportHub.ScaleHeader"),
                        ["1× (96 DPI)", "2× (192 DPI)", "3× (288 DPI)"],
                        scaleChoice,
                        idx =>
                        {
                            scaleChoice = idx;
                            RefreshDimensionReadout();
                        }));
                }
                else if (activeMode is ExportHubMode.NotebookPdf or ExportHubMode.AnnotatedPdf)
                {
                    string summaryText = activeMode == ExportHubMode.NotebookPdf
                        ? Loc.F("ExportHub.PagesSummary", _notebookPages.Count)
                        : Loc.F("ExportHub.AnnotatedSummary", _pdfPages.Count,
                            _pdfPages.Count(p => p.Ink?.VisibleCount > 0 || p.Objects is { Count: > 0 }));
                    optionsHost.Children.Add(DialogSectionCard(new TextBlock
                    {
                        Text = summaryText,
                        FontSize = 12,
                        TextWrapping = TextWrapping.Wrap,
                        Foreground = _theme.TextPrimary,
                    }, Color.FromArgb(255, 0, 134, 120)));

                    var customBox = new TextBox
                    {
                        PlaceholderText = Loc.T("ExportHub.PageRangePlaceholder"),
                        Text = customRangeText,
                        Visibility = rangeMode == PageRangeMode.Custom ? Visibility.Visible : Visibility.Collapsed,
                    };
                    var rangeErr = new TextBlock
                    {
                        Text = Loc.F("ExportHub.PageRangeInvalid", totalPages),
                        FontSize = 11,
                        Foreground = Brush(Color.FromArgb(255, 204, 74, 65)),
                        TextWrapping = TextWrapping.Wrap,
                        Visibility = Visibility.Collapsed,
                    };

                    void ValidateRange()
                    {
                        customRangeText = customBox.Text;
                        _ = ResolveCurrentPageIndices(out bool ok);
                        rangeErr.Visibility = rangeMode == PageRangeMode.Custom && !ok
                            ? Visibility.Visible
                            : Visibility.Collapsed;
                        UpdateActionAvailability();
                    }

                    customBox.TextChanged += (_, _) => ValidateRange();

                    optionsHost.Children.Add(BuildChipGroup(
                        Loc.T("ExportHub.PageRangeHeader"),
                        [Loc.T("ExportHub.PageRangeAll"), Loc.T("ExportHub.PageRangeCurrent"), Loc.T("ExportHub.PageRangeCustom")],
                        (int)rangeMode,
                        idx =>
                        {
                            rangeMode = (PageRangeMode)idx;
                            customBox.Visibility = rangeMode == PageRangeMode.Custom ? Visibility.Visible : Visibility.Collapsed;
                            ValidateRange();
                        }));
                    optionsHost.Children.Add(customBox);
                    optionsHost.Children.Add(rangeErr);

                    if (activeMode == ExportHubMode.NotebookPdf && EffectiveBoardColor != BoardColor.White)
                    {
                        optionsHost.Children.Add(BuildChipGroup(
                            Loc.T("Board.Header"),
                            [Loc.T("Export.KeepBoardBg"), Loc.T("Export.PrintWhiteBg")],
                            nbPrintWhite ? 1 : 0,
                            idx =>
                            {
                                nbPrintWhite = idx == 1;
                                SchedulePreviewRefresh();
                            }));
                    }
                    ValidateRange();
                }
                else if (activeMode == ExportHubMode.PdfSummary)
                {
                    int annotatedCount = _pdfPages.Count(p => p.Ink?.VisibleCount > 0);
                    optionsHost.Children.Add(DialogSectionCard(new TextBlock
                    {
                        Text = annotatedCount > 0
                            ? Loc.F("ExportHub.AnnotatedSummary", _pdfPages.Count, annotatedCount)
                            : Loc.T("ExportHub.NoAnnotatedPages"),
                        FontSize = 12,
                        TextWrapping = TextWrapping.Wrap,
                        Foreground = _theme.TextPrimary,
                    }, annotatedCount > 0 ? Color.FromArgb(255, 202, 114, 24) : Color.FromArgb(255, 204, 74, 65)));
                }
                else if (activeMode == ExportHubMode.FramesPdf)
                {
                    optionsHost.Children.Add(DialogSectionCard(new TextBlock
                    {
                        Text = Loc.F("ExportHub.FramesSummary", _frames.Count),
                        FontSize = 12,
                        TextWrapping = TextWrapping.Wrap,
                        Foreground = _theme.TextPrimary,
                    }, Color.FromArgb(255, 110, 80, 182)));
                }

                UpdateActionAvailability();
                SchedulePreviewRefresh();
            }

            for (int i = 0; i < modes.Count; i++)
            {
                var item = modes[i];
                var cardContent = new Grid { ColumnSpacing = 8 };
                cardContent.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                cardContent.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                var iconBox = new Border
                {
                    Width = 30,
                    Height = 30,
                    CornerRadius = new CornerRadius(8),
                    Background = Brush(Color.FromArgb(_theme.IsDark ? (byte)130 : (byte)26, item.Accent.R, item.Accent.G, item.Accent.B)),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new FontIcon
                    {
                        Glyph = item.Glyph,
                        FontFamily = new FontFamily("Segoe MDL2 Assets"),
                        FontSize = 14,
                        Foreground = Brush(_theme.IsDark ? Colors.White : item.Accent),
                    },
                };
                var textStack = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
                textStack.Children.Add(new TextBlock
                {
                    Text = item.Title,
                    FontSize = 12.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = _theme.TextPrimary,
                });
                textStack.Children.Add(new TextBlock
                {
                    Text = item.Desc,
                    FontSize = 10.5,
                    Foreground = _theme.TextSecondary,
                    TextWrapping = TextWrapping.Wrap,
                });
                Grid.SetColumn(textStack, 1);
                cardContent.Children.Add(iconBox);
                cardContent.Children.Add(textStack);

                var btn = new Button
                {
                    Content = cardContent,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Padding = new Thickness(9, 8, 9, 8),
                    CornerRadius = new CornerRadius(10),
                };
                var mode = item.Mode;
                btn.Click += (_, _) =>
                {
                    activeMode = mode;
                    PaintModes();
                    RebuildOptions();
                };
                Grid.SetRow(btn, i / 2);
                Grid.SetColumn(btn, i % 2);
                modeGrid.Children.Add(btn);
                modeButtons.Add((mode, btn));
            }

            void CommitSelectionAndClose(ExportStudioAction action)
            {
                var pages = ResolveCurrentPageIndices(out bool rangeValid);
                if (action == ExportStudioAction.ExportFile && !rangeValid)
                    return;
                chosenAction = action;
                chosenMode = activeMode;
                chosenSelectedOnly = areaLasso && selectionAvailable;
                chosenBg = bgOption;
                chosenScale = scaleChoice switch { 0 => 1.0, 2 => 3.0, _ => 2.0 };
                chosenNotebookPrintWhite = nbPrintWhite;
                chosenPageIndices = pages;
                dialog?.Hide();
            }

            exportActionBtn = IconTextButton(Loc.T("ExportHub.ExportBtn"), "\uEDE1", () => CommitSelectionAndClose(ExportStudioAction.ExportFile), accent: true);
            exportActionBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
            copyActionBtn = IconTextButton(Loc.T("ExportHub.CopyImageBtn"), "\uE8C8", () => CommitSelectionAndClose(ExportStudioAction.CopyImage));
            copyActionBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
            printActionBtn = IconTextButton(Loc.T("ExportHub.PrintBtn"), "\uE749", () => CommitSelectionAndClose(ExportStudioAction.Print));
            printActionBtn.HorizontalAlignment = HorizontalAlignment.Stretch;

            var leftCol = new StackPanel { Spacing = 10 };
            leftCol.Children.Add(new TextBlock
            {
                Text = Loc.T("ExportHub.FormatHeader"),
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = _theme.TextPrimary,
            });
            leftCol.Children.Add(modeGrid);
            leftCol.Children.Add(optionsHost);

            var previewCardBody = new StackPanel { Spacing = 8 };
            previewCardBody.Children.Add(new TextBlock
            {
                Text = Loc.T("ExportHub.PreviewHeader"),
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = _theme.TextPrimary,
            });
            previewCardBody.Children.Add(previewBackdrop);
            previewCardBody.Children.Add(dimReadout);
            previewCardBody.Children.Add(dimWarn);

            var rightCol = new StackPanel { Spacing = 10 };
            rightCol.Children.Add(DialogSectionCard(previewCardBody));
            rightCol.Children.Add(exportActionBtn);
            rightCol.Children.Add(copyActionBtn);
            rightCol.Children.Add(printActionBtn);

            bool compact = _field.ActualWidth > 0 && _field.ActualWidth < 700;
            UIElement studioRoot;
            double modalMinWidth;
            if (compact)
            {
                var single = new StackPanel { Spacing = 12 };
                single.Children.Add(leftCol);
                single.Children.Add(rightCol);
                studioRoot = single;
                modalMinWidth = 420;
            }
            else
            {
                var twoCol = new Grid { ColumnSpacing = 14 };
                twoCol.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.35, GridUnitType.Star) });
                twoCol.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(255) });
                Grid.SetColumn(rightCol, 1);
                twoCol.Children.Add(leftCol);
                twoCol.Children.Add(rightCol);
                studioRoot = twoCol;
                modalMinWidth = 680;
            }

            dialog = FeatureDialog(
                Loc.T("ExportHub.Title"),
                Loc.T("ExportHub.Subtitle"),
                "\uEDE1",
                Color.FromArgb(255, 0, 134, 120),
                studioRoot,
                close: Loc.T("Common.Cancel"),
                defaultButton: ContentDialogButton.None,
                minWidth: modalMinWidth,
                maxHeight: 520
            );
            dialog.Resources["ContentDialogMaxWidth"] = 780d;
            dialog.Resources["ContentDialogMinWidth"] = modalMinWidth + 40;

            PaintModes();
            RebuildOptions();

            try
            {
                await ShowNotice(dialog);
            }
            finally
            {
                previewCts?.Cancel();
                previewCts?.Dispose();
            }
        });

        if (chosenAction == ExportStudioAction.None || _closeAfterOperation)
            return;

        // Remember latest user preferences for 1-click Quick Export.
        _settings?.Update(s => s with
        {
            LastPngScale = chosenScale,
            LastPngTransparent = chosenBg == ExportBgOption.Transparent,
            LastNotebookPrintWhite = chosenNotebookPrintWhite,
        });

        if (chosenAction == ExportStudioAction.CopyImage)
        {
            await Run(() => CopyExportImageToClipboardAsync(
                chosenSelectedOnly,
                chosenBg == ExportBgOption.Transparent,
                chosenBg == ExportBgOption.Board,
                chosenScale));
            return;
        }

        if (chosenAction == ExportStudioAction.Print)
        {
            await Run(() => PrintExportAsync(
                chosenSelectedOnly && chosenMode is ExportHubMode.Png or ExportHubMode.Jpg or ExportHubMode.Webp,
                chosenNotebookPrintWhite,
                chosenPageIndices));
            return;
        }

        // ExportFile
        switch (chosenMode)
        {
            case ExportHubMode.Png:
            case ExportHubMode.Jpg:
            case ExportHubMode.Webp:
                await Run(async () =>
                {
                    var (fmt, ext, filterKey, titleKey) = chosenMode switch
                    {
                        ExportHubMode.Jpg => (ExportImageFormat.Jpg, ".jpg", "ExportHub.JpgFilter", "ExportHub.JpgTitle"),
                        ExportHubMode.Webp => (ExportImageFormat.Webp, ".webp", "ExportHub.WebpFilter", "ExportHub.WebpTitle"),
                        _ => (ExportImageFormat.Png, ".png", "ExportHub.PngFilter", "ExportHub.PngTitle"),
                    };
                    var picker = new SaveFileDialog
                    {
                        Filter = Loc.T(filterKey),
                        Title = CurrentProtection == null ? Loc.T(titleKey) : Loc.T("ExportHub.UnlockedExportTitle"),
                        DefaultExt = ext,
                        AddExtension = true,
                        FileName = Path.GetFileNameWithoutExtension(InPdf ? _pdfName : _path ?? "FluentInk"),
                    };
                    if (DefaultSaveDirectory() is { } initDir)
                        picker.InitialDirectory = initDir;
                    if (picker.ShowDialog(_window) != true)
                        return;
                    await WriteImageAsync(
                        picker.FileName,
                        fmt,
                        chosenSelectedOnly,
                        chosenBg == ExportBgOption.Transparent,
                        chosenBg == ExportBgOption.Board,
                        chosenScale);
                    ShowToast(
                        Loc.T("Toast.Exported"),
                        NoticeTone.Success,
                        Loc.T("Common.OpenFolder"),
                        () => ErrorDiagnostics.RevealFile(picker.FileName),
                        4200);
                    RecordSuccessfulMilestone();
                });
                break;

            case ExportHubMode.NotebookPdf:
                await Run(() => SaveNotebookPdfWithPickerAsync(chosenNotebookPrintWhite, chosenPageIndices));
                break;

            case ExportHubMode.AnnotatedPdf:
                await Run(() => SaveAnnotatedPdfWithRangeAsync(chosenPageIndices));
                break;

            case ExportHubMode.PdfSummary:
                ExportPdfSummary();
                break;

            case ExportHubMode.FramesPdf:
                ExportFrames(false);
                break;
        }
    }

    private async Task CopyExportImageToClipboardAsync(bool selectedOnly, bool transparent, bool useBoardBg, double scale)
    {
        var pixels = await RenderExportBitmapAsync(selectedOnly, transparent, useBoardBg, scale);
        var bmp = WpfImaging.BitmapSource.Create(
            pixels.Width,
            pixels.Height,
            96,
            96,
            WpfMedia.PixelFormats.Pbgra32,
            null,
            pixels.PremultipliedBgra,
            pixels.Width * 4
        );
        bmp.Freeze();
        System.Windows.Clipboard.SetImage(bmp);
        ShowToast(Loc.T("ExportHub.CopiedImageToast"), NoticeTone.Success);
    }

    private async Task PrintExportAsync(bool selectedOnly, bool printWhite, int[]? pageIndices)
    {
        var printDialog = new WpfControls.PrintDialog();
        if (printDialog.ShowDialog() != true)
            return;

        var bitmaps = new List<WpfImaging.BitmapSource>();
        if (!InPdf && !selectedOnly)
        {
            int[] pagesToPrint = pageIndices is { Length: > 0 }
                ? pageIndices
                : Enumerable.Range(0, _notebookPages.Count).ToArray();
            foreach (int idx in pagesToPrint)
            {
                if (idx < 0 || idx >= _notebookPages.Count)
                    continue;
                var px = await RenderNotebookPageBitmapAsync(idx, printWhite, 2.5);
                var src = WpfImaging.BitmapSource.Create(
                    px.Width, px.Height, 96, 96, WpfMedia.PixelFormats.Pbgra32, null, px.PremultipliedBgra, px.Width * 4);
                src.Freeze();
                bitmaps.Add(src);
            }
        }
        else
        {
            var px = await RenderExportBitmapAsync(selectedOnly, transparent: false, useBoardBg: !printWhite, requestedScale: 2.5);
            var src = WpfImaging.BitmapSource.Create(
                px.Width, px.Height, 96, 96, WpfMedia.PixelFormats.Pbgra32, null, px.PremultipliedBgra, px.Width * 4);
            src.Freeze();
            bitmaps.Add(src);
        }

        if (bitmaps.Count == 0)
            return;

        var pageSize = new System.Windows.Size(
            Math.Max(100, printDialog.PrintableAreaWidth),
            Math.Max(100, printDialog.PrintableAreaHeight));
        var paginator = new BitmapDocumentPaginator(bitmaps, pageSize);
        string jobTitle = Path.GetFileNameWithoutExtension(InPdf ? _pdfName : _path ?? "FluentInk");
        printDialog.PrintDocument(paginator, jobTitle);
        ShowToast(Loc.T("ExportHub.PrintStartedToast"), NoticeTone.Success);
    }

    private sealed class BitmapDocumentPaginator(
        IReadOnlyList<WpfImaging.BitmapSource> pages,
        System.Windows.Size pageSize
    ) : WpfDocuments.DocumentPaginator
    {
        public override bool IsPageCountValid => true;
        public override int PageCount => pages.Count;
        public override System.Windows.Size PageSize { get; set; } = pageSize;
        public override WpfDocuments.IDocumentPaginatorSource? Source => null;

        public override WpfDocuments.DocumentPage GetPage(int pageNumber)
        {
            var bmp = pages[pageNumber];
            const double margin = 24;
            double availW = Math.Max(48, PageSize.Width - margin * 2);
            double availH = Math.Max(48, PageSize.Height - margin * 2);
            double fitScale = Math.Min(availW / bmp.PixelWidth, availH / bmp.PixelHeight);
            double drawW = bmp.PixelWidth * fitScale;
            double drawH = bmp.PixelHeight * fitScale;
            double x = (PageSize.Width - drawW) / 2;
            double y = (PageSize.Height - drawH) / 2;

            var visual = new WpfMedia.DrawingVisual();
            using (var dc = visual.RenderOpen())
                dc.DrawImage(bmp, new System.Windows.Rect(x, y, drawW, drawH));

            return new WpfDocuments.DocumentPage(
                visual,
                PageSize,
                new System.Windows.Rect(0, 0, PageSize.Width, PageSize.Height),
                new System.Windows.Rect(margin, margin, availW, availH));
        }
    }

    private StackPanel BuildChipGroup(string header, string[] labels, int initialIndex, Action<int> onChanged)
    {
        var stack = new StackPanel { Spacing = 6 };
        stack.Children.Add(new TextBlock
        {
            Text = header,
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = _theme.TextSecondary,
        });
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var buttons = new Button[labels.Length];
        int selected = Math.Clamp(initialIndex, 0, Math.Max(0, labels.Length - 1));

        void Paint()
        {
            for (int i = 0; i < buttons.Length; i++)
            {
                bool active = i == selected;
                buttons[i].Background = active
                    ? _theme.ActiveChip
                    : Brush(Color.FromArgb(_theme.IsDark ? (byte)26 : (byte)12, 128, 140, 148));
                buttons[i].BorderBrush = active ? _theme.AccentBrush : _theme.DockBorder;
                buttons[i].BorderThickness = new Thickness(active ? 1.5 : 1);
            }
        }

        for (int i = 0; i < labels.Length; i++)
        {
            int idx = i;
            var btn = new Button
            {
                Content = labels[i],
                FontSize = 12,
                Padding = new Thickness(11, 5, 11, 5),
                MinHeight = 30,
                CornerRadius = new CornerRadius(15),
            };
            btn.Click += (_, _) =>
            {
                selected = idx;
                Paint();
                onChanged(idx);
            };
            buttons[i] = btn;
            row.Children.Add(btn);
        }
        Paint();
        stack.Children.Add(row);
        return stack;
    }

    private async Task SaveAnnotatedPdfWithRangeAsync(int[]? pageIndices)
    {
        if (pageIndices == null)
        {
            await WritePdf();
            return;
        }
        var picker = new SaveFileDialog
        {
            Filter = PdfFilter,
            Title = CurrentProtection == null ? Loc.T("ExportHub.AnnotatedPdfTitle") : Loc.T("ExportHub.UnlockedExportTitle"),
            DefaultExt = ".pdf",
            AddExtension = true,
            FileName = Path.GetFileNameWithoutExtension(_pdfProjectPath ?? _pdfName) + "-pages.pdf",
        };
        if (DefaultSaveDirectory() is { } initDir)
            picker.InitialDirectory = initDir;
        if (picker.ShowDialog(_window) != true)
            return;

        var source = _pdf!;
        var target = picker.FileName;
        if (!Path.GetExtension(target).Equals(".pdf", StringComparison.OrdinalIgnoreCase)
            || Path.GetFullPath(source.Path).Equals(Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
            throw new IOException(Loc.T("ExportHub.InvalidExtension"));

        var assets = CaptureActiveAssets();
        var pages = pageIndices
            .Where(i => i >= 0 && i < _pdfPages.Count)
            .Select(i => _pdfPages[i])
            .Select(p => new PdfExportPage(
                p.SourceIndex,
                p.Size,
                p.Ink?.CaptureVisibleStrokes() ?? [],
                p.Rotation,
                p.Objects?.Where(o => _pdfLayers?.IsVisible(o.Layer) ?? true).ToArray(),
                assets
            ))
            .ToArray();

        await Task.Run(() =>
        {
            using var input = OpenCurrentPdfSource();
            PdfExport.Save(input, target, pages);
        });
        ShowToast(
            Loc.T("Toast.Exported"),
            NoticeTone.Success,
            Loc.T("Common.OpenFolder"),
            () => ErrorDiagnostics.RevealFile(target),
            4200);
        RecordSuccessfulMilestone();
    }

    private async Task SaveNotebookPdfWithPickerAsync(bool printWhite, int[]? pageIndices = null)
    {
        var picker = new SaveFileDialog
        {
            Filter = PdfFilter,
            DefaultExt = ".pdf",
            AddExtension = true,
            FileName = (_path == null ? "FluentInk" : Path.GetFileNameWithoutExtension(_path)) + ".pdf",
        };
        if (DefaultSaveDirectory() is { } initDir)
            picker.InitialDirectory = initDir;
        if (picker.ShowDialog(_window) != true)
            return;

        var assets = CaptureActiveAssets();
        var fixedSize = PageFormatSizes.SizeOf(_pageFormat);
        int[] indices = pageIndices is { Length: > 0 }
            ? pageIndices.Where(i => i >= 0 && i < _notebookPages.Count).ToArray()
            : Enumerable.Range(0, _notebookPages.Count).ToArray();
        var exportPages = new List<PdfExport.NotebookPdfPage>(indices.Length);
        foreach (int i in indices)
        {
            var p = _notebookPages[i];
            var strokes = p.Ink.CaptureVisibleStrokes();
            var objects = p.Objects.Where(o => p.Ink.Layers.IsVisible(o.Layer)).ToArray();
            Size pageSize;
            Point origin;
            if (fixedSize is { } fs)
            {
                pageSize = fs;
                origin = default;
            }
            else
            {
                var rect = Rect.Empty;
                foreach (var s in strokes)
                    rect.Union(s.BoundingRect);
                foreach (var o in objects)
                    rect.Union(o.Bounds);
                if (rect.IsEmpty || rect.Width <= 0 || rect.Height <= 0)
                {
                    pageSize = PdfExportPage.A4;
                    origin = default;
                }
                else
                {
                    pageSize = new Size(Math.Max(200, rect.Width + 48), Math.Max(200, rect.Height + 48));
                    origin = new Point(rect.X - 24, rect.Y - 24);
                }
            }
            exportPages.Add(new PdfExport.NotebookPdfPage(
                Loc.F("Page.StatusFormat", i + 1, _notebookPages.Count),
                pageSize,
                origin,
                strokes,
                objects.Length > 0 ? objects : null,
                assets,
                EffectiveBoardColor
            ));
        }
        await Task.Run(() => PdfExport.SaveNotebook(picker.FileName, exportPages, printWhite));
        ShowToast(
            Loc.T("Toast.Exported"),
            NoticeTone.Success,
            Loc.T("Common.OpenFolder"),
            () => ErrorDiagnostics.RevealFile(picker.FileName),
            4200);
        RecordSuccessfulMilestone();
    }
}
