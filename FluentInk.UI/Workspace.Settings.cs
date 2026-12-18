using System.Diagnostics;
using System.IO;
using FluentInk.Core;
using FluentInk.InkEngine;
using FluentInk.UI.Services;
using Microsoft.Win32;
using Windows.UI;
using Windows.UI.Text;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace FluentInk.UI;

internal sealed partial class Workspace
{
    partial void AppendCloudStorageSection(StackPanel host);
    partial void BuildAiSettingsTab(StackPanel host);

    private void ShowSettings() => ShowSettings(0);

    private async void ShowSettings(int initialTab)
    {
        if (!CanEdit || _settings == null)
            return;
        await Run(async () =>
        {
            string[] langCodes = ["auto", "vi", "en", "ja", "ko", "zh-CN", "es"];
            int currentLangIdx = Array.IndexOf(langCodes, _settings.Data.Language);
            if (currentLangIdx < 0)
                currentLangIdx = 0;

            var langBox = new ComboBox
            {
                Header = Loc.T("Settings.Language"),
                ItemsSource = new[]
                {
                    Loc.T("Settings.LangAuto"),
                    Loc.T("Settings.LangVi"),
                    Loc.T("Settings.LangEn"),
                    Loc.T("Settings.LangJa"),
                    Loc.T("Settings.LangKo"),
                    Loc.T("Settings.LangZhCn"),
                    Loc.T("Settings.LangEs"),
                },
                SelectedIndex = currentLangIdx,
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            var themeBox = new ComboBox
            {
                Header = Loc.T("Settings.Theme"),
                ItemsSource = new[]
                {
                    Loc.T("Settings.ThemeSystem"),
                    Loc.T("Settings.ThemeLight"),
                    Loc.T("Settings.ThemeDark"),
                },
                SelectedIndex = _settings.Data.Theme switch { "Light" => 1, "Dark" => 2, _ => 0 },
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };

            bool reopenOnboarding = false;
            bool startTour = false;
            bool showPrivacy = false;
            bool openSampleBoard = false;
            string? openPremiumFeature = null;
            ContentDialog? dialog = null;

            int activeTab = Math.Clamp(initialTab, 0, 5);
            Action<int>? selectTab = null;

            // --- Tab 0: General & 6 Languages ---
            var appearanceCard = new StackPanel { Spacing = 10 };
            appearanceCard.Children.Add(new TextBlock
            {
                Text = Loc.T("Settings.SectionAppearance"),
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = _theme.TextPrimary,
            });
            appearanceCard.Children.Add(langBox);
            appearanceCard.Children.Add(themeBox);

            var boardOptions = HasPremium
                ? new[] { BoardColor.ChalkGreen, BoardColor.Cream, BoardColor.White, BoardColor.OledBlack }
                : new[] { BoardColor.ChalkGreen, BoardColor.Cream, BoardColor.White };
            var boardLabels = boardOptions.Select(b => Loc.T(b switch
            {
                BoardColor.Cream => "Board.Cream",
                BoardColor.White => "Board.White",
                BoardColor.OledBlack => "Board.OledBlack",
                _ => "Board.ChalkGreen",
            })).ToArray();
            var configuredBoard = GetConfiguredDefaultBoard();
            int boardIdx = Array.IndexOf(boardOptions, configuredBoard);
            var defaultBoardBox = new ComboBox
            {
                Header = Loc.T("Settings.DefaultBoard"),
                ItemsSource = boardLabels,
                SelectedIndex = boardIdx >= 0 ? boardIdx : 0,
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };

            var paperOptions = new[] { Paper.Grid, Paper.Dots, Paper.SchoolGrid, Paper.Ruled, Paper.White };
            var paperLabels = paperOptions.Select(p => Loc.T(p switch
            {
                Paper.Dots => "Paper.Dots",
                Paper.SchoolGrid => "Paper.SchoolGrid",
                Paper.Ruled => "Paper.Ruled",
                Paper.White => "Paper.White",
                _ => "Paper.Grid",
            })).ToArray();
            int paperIdx = Array.IndexOf(paperOptions, GetConfiguredDefaultPaper());
            var defaultPaperBox = new ComboBox
            {
                Header = Loc.T("Settings.DefaultPaper"),
                ItemsSource = paperLabels,
                SelectedIndex = paperIdx >= 0 ? paperIdx : 0,
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };

            var formatOptions = new[] { PageFormat.Infinite, PageFormat.A4, PageFormat.Letter, PageFormat.Slide16x9 };
            var formatLabels = formatOptions.Select(f => Loc.T(f switch
            {
                PageFormat.A4 => "Page.A4",
                PageFormat.Letter => "Page.Letter",
                PageFormat.Slide16x9 => "Page.Slide",
                _ => "Page.Infinite",
            })).ToArray();
            int fmtIdx = Array.IndexOf(formatOptions, GetConfiguredDefaultPageFormat());
            var defaultFormatBox = new ComboBox
            {
                Header = Loc.T("Settings.DefaultFormat"),
                ItemsSource = formatLabels,
                SelectedIndex = fmtIdx >= 0 ? fmtIdx : 0,
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };

            var defaultBoardCard = new StackPanel { Spacing = 8 };
            defaultBoardCard.Children.Add(new TextBlock
            {
                Text = Loc.T("Settings.SectionDefaultBoard"),
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = _theme.TextPrimary,
            });
            defaultBoardCard.Children.Add(defaultBoardBox);
            defaultBoardCard.Children.Add(defaultPaperBox);
            defaultBoardCard.Children.Add(defaultFormatBox);
            defaultBoardCard.Children.Add(new TextBlock
            {
                Text = Loc.T("Settings.DefaultBoardHint"),
                FontSize = 11.5,
                Foreground = _theme.TextSecondary,
                TextWrapping = TextWrapping.Wrap,
            });

            var quickGuideActions = new StackPanel { Spacing = 8 };
            quickGuideActions.Children.Add(new TextBlock
            {
                Text = Loc.T("Settings.SectionQuickGuide"),
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = _theme.TextPrimary,
            });
            var quickPenBtn = IconTextButton(Loc.T("Settings.PenSettingsBtn"), "\uEDFB", () => selectTab?.Invoke(1));
            quickPenBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
            var quickOnboardBtn = IconTextButton(Loc.T("Settings.OpenOnboarding"), "\uE946", () =>
            {
                reopenOnboarding = true;
                dialog?.Hide();
            });
            quickOnboardBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
            var quickTourBtn = IconTextButton(Loc.T("Settings.StartTour"), "\uE768", () =>
            {
                startTour = true;
                dialog?.Hide();
            });
            quickTourBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
            quickGuideActions.Children.Add(quickPenBtn);
            quickGuideActions.Children.Add(quickOnboardBtn);
            quickGuideActions.Children.Add(quickTourBtn);

            var tab0General = new StackPanel { Spacing = 10 };
            tab0General.Children.Add(DialogSectionCard(appearanceCard));
            tab0General.Children.Add(DialogSectionCard(defaultBoardCard));
            tab0General.Children.Add(DialogSectionCard(quickGuideActions));

            // --- Tab 1: Pen & Paper ---
            var penDraft = BuildPenAndPaperSettingsPanel();
            var tab1PenPaper = penDraft.Panel;

            // --- Tab 2: Storage & History ---
            int[] retentionOptions = [5, 10, 20];
            int selectedRetention = _settings.Data.HistoryRetention is 5 or 10 or 20
                ? _settings.Data.HistoryRetention
                : 5;
            if (!HasPremium && selectedRetention > 5)
                selectedRetention = 5;

            var retentionBox = new ComboBox
            {
                Header = Loc.T("Settings.HistoryRetention"),
                ItemsSource = new[]
                {
                    Loc.T("Settings.HistoryRetention5"),
                    Loc.T("Settings.HistoryRetention10"),
                    Loc.T("Settings.HistoryRetention20"),
                },
                SelectedIndex = Array.IndexOf(retentionOptions, selectedRetention),
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            var retentionPremNote = new TextBlock
            {
                Text = Loc.T("Settings.HistoryRetentionPremiumNote"),
                FontSize = 11.5,
                Foreground = Brush(Color.FromArgb(255, 202, 114, 24)),
                TextWrapping = TextWrapping.Wrap,
                Visibility = !HasPremium && retentionBox.SelectedIndex > 0
                    ? Visibility.Visible
                    : Visibility.Collapsed,
            };
            retentionBox.SelectionChanged += (_, _) =>
            {
                int idx = Math.Clamp(retentionBox.SelectedIndex, 0, 2);
                selectedRetention = retentionOptions[idx];
                retentionPremNote.Visibility = !HasPremium && idx > 0
                    ? Visibility.Visible
                    : Visibility.Collapsed;
            };

            var retentionCard = new StackPanel { Spacing = 6 };
            retentionCard.Children.Add(retentionBox);
            retentionCard.Children.Add(new TextBlock
            {
                Text = Loc.T("Settings.HistoryRetentionHint"),
                FontSize = 11.5,
                Foreground = _theme.TextSecondary,
                TextWrapping = TextWrapping.Wrap,
            });
            retentionCard.Children.Add(retentionPremNote);

            string? defaultFolder = _settings.Data.DefaultFolder;
            var folderValueText = new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(defaultFolder)
                    ? Loc.T("Settings.DefaultFolderUnset")
                    : defaultFolder,
                FontSize = 12,
                Foreground = _theme.TextSecondary,
                TextWrapping = TextWrapping.Wrap,
            };
            var browseFolderBtn = IconTextButton(Loc.T("Settings.BrowseFolder"), "\uE8B7", () =>
            {
                var picker = new OpenFolderDialog
                {
                    Title = Loc.T("Settings.DefaultFolder"),
                };
                if (!string.IsNullOrWhiteSpace(defaultFolder) && Directory.Exists(defaultFolder))
                    picker.InitialDirectory = defaultFolder;
                if (picker.ShowDialog(_window) == true && !string.IsNullOrWhiteSpace(picker.FolderName))
                {
                    defaultFolder = picker.FolderName;
                    folderValueText.Text = defaultFolder;
                }
            });
            var clearFolderBtn = IconTextButton(Loc.T("Settings.ClearFolder"), "\uE711", () =>
            {
                defaultFolder = null;
                folderValueText.Text = Loc.T("Settings.DefaultFolderUnset");
            });
            var folderBtnRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            folderBtnRow.Children.Add(browseFolderBtn);
            folderBtnRow.Children.Add(clearFolderBtn);

            var folderCard = new StackPanel { Spacing = 8 };
            folderCard.Children.Add(new TextBlock
            {
                Text = Loc.T("Settings.DefaultFolder"),
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = _theme.TextPrimary,
            });
            folderCard.Children.Add(folderValueText);
            folderCard.Children.Add(folderBtnRow);

            var draftsBtnRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            draftsBtnRow.Children.Add(IconTextButton(Loc.T("Settings.OpenDraftsFolder"), "\uE8DA", () => OpenFolderInExplorer(_folder)));
            draftsBtnRow.Children.Add(IconTextButton(Loc.T("Settings.OpenLogsFolder"), "\uE9F9", ErrorDiagnostics.OpenLogsFolder));

            var draftsCard = new StackPanel { Spacing = 8 };
            draftsCard.Children.Add(new TextBlock
            {
                Text = Loc.T("Settings.AutoDraftHeader"),
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = _theme.TextPrimary,
            });
            draftsCard.Children.Add(new TextBlock
            {
                Text = Loc.T("Settings.AutoDraftDesc"),
                FontSize = 12,
                Foreground = _theme.TextSecondary,
                TextWrapping = TextWrapping.Wrap,
            });
            draftsCard.Children.Add(draftsBtnRow);

            var tab2Storage = new StackPanel { Spacing = 10 };
            tab2Storage.Children.Add(DialogSectionCard(retentionCard));
            tab2Storage.Children.Add(DialogSectionCard(folderCard));
            tab2Storage.Children.Add(DialogSectionCard(draftsCard));

            // Hook for Phase 4 Cloud Storage (OneDrive & Google Drive)
            var cloudHost = new StackPanel { Spacing = 8 };
            AppendCloudStorageSection(cloudHost);
            if (cloudHost.Children.Count > 0)
                tab2Storage.Children.Add(cloudHost);

            // --- Tab 3: Handwriting OCR ---
            var ocrStatus = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12.5, Foreground = _theme.TextSecondary };
            var ocrProgress = new ProgressBar { Minimum = 0, Maximum = 1, Visibility = Visibility.Collapsed };
            Button downloadBtn = null!;
            Button removeBtn = null!;

            void RefreshOcrStatus()
            {
                bool installed = VietnameseModelManager.IsInstalled();
                ocrStatus.Text = installed
                    ? Loc.F("Settings.OcrInstalled", VietnameseModelManager.InstalledBytes() / (1024.0 * 1024.0))
                    : Loc.T("Settings.OcrNotInstalled");
                downloadBtn.IsEnabled = !installed;
                removeBtn.IsEnabled = installed;
            }

            using var cts = new CancellationTokenSource();
            downloadBtn = IconTextButton(Loc.T("Settings.OcrDownload"), "\uE896", async () =>
            {
                downloadBtn.IsEnabled = removeBtn.IsEnabled = false;
                ocrProgress.Visibility = Visibility.Visible;
                ocrProgress.Value = 0;
                try
                {
                    var progress = new Progress<(string FileName, double Fraction)>(p =>
                    {
                        ocrProgress.Value = p.Fraction;
                        ocrStatus.Text = Loc.F("Settings.OcrDownloading", p.FileName, p.Fraction);
                    });
                    await VietnameseModelManager.DownloadAsync(progress, cts.Token);
                    ocrStatus.Text = Loc.T("Settings.OcrDone");
                }
                catch (OperationCanceledException) { }
                catch (Exception ex)
                {
                    ocrStatus.Text = ex.Message;
                }
                finally
                {
                    ocrProgress.Visibility = Visibility.Collapsed;
                    RefreshOcrStatus();
                }
            }, accent: true);

            removeBtn = IconTextButton(Loc.T("Settings.OcrRemove"), "\uE74D", () =>
            {
                VietnameseModelManager.Uninstall();
                RefreshOcrStatus();
            });
            RefreshOcrStatus();

            var ocrBtnRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            ocrBtnRow.Children.Add(downloadBtn);
            ocrBtnRow.Children.Add(removeBtn);

            var ocrCard = new StackPanel { Spacing = 8 };
            ocrCard.Children.Add(new TextBlock
            {
                Text = Loc.T("Settings.OcrHeader"),
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = _theme.TextPrimary,
            });
            ocrCard.Children.Add(ocrStatus);
            ocrCard.Children.Add(ocrProgress);
            ocrCard.Children.Add(ocrBtnRow);

            var tab3Ocr = new StackPanel { Spacing = 10 };
            tab3Ocr.Children.Add(DialogSectionCard(ocrCard, Color.FromArgb(255, 79, 70, 229)));

            // --- Tab 4: API & Agent AI (Hook for Phase 3 with Phase 1 fallback preview) ---
            var tab4Ai = new StackPanel { Spacing = 10 };
            BuildAiSettingsTab(tab4Ai);
            if (tab4Ai.Children.Count == 0)
            {
                var aiAccent = Color.FromArgb(255, 110, 80, 182);
                var aiHeaderRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                aiHeaderRow.Children.Add(new FontIcon
                {
                    Glyph = "\uE72E",
                    FontFamily = new FontFamily("Segoe MDL2 Assets"),
                    FontSize = 16,
                    Foreground = Brush(_theme.IsDark ? Colors.White : aiAccent),
                    VerticalAlignment = VerticalAlignment.Center,
                });
                aiHeaderRow.Children.Add(new TextBlock
                {
                    Text = Loc.T("Settings.AiTabTitle"),
                    FontSize = 13.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = _theme.TextPrimary,
                    TextWrapping = TextWrapping.Wrap,
                    VerticalAlignment = VerticalAlignment.Center,
                });
                var aiBadge = new Border
                {
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(7, 2, 7, 2),
                    Background = Brush(Color.FromArgb(_theme.IsDark ? (byte)140 : (byte)28, aiAccent.R, aiAccent.G, aiAccent.B)),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Child = new TextBlock
                    {
                        Text = Loc.T("Settings.AiLockedBadge"),
                        FontSize = 11,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = Brush(_theme.IsDark ? Colors.White : aiAccent),
                    },
                };
                var aiStack = new StackPanel { Spacing = 8 };
                aiStack.Children.Add(aiHeaderRow);
                aiStack.Children.Add(aiBadge);
                aiStack.Children.Add(new TextBlock
                {
                    Text = Loc.T("Settings.AiTabSubtitle"),
                    FontSize = 12,
                    Foreground = _theme.TextPrimary,
                    TextWrapping = TextWrapping.Wrap,
                });
                aiStack.Children.Add(new TextBlock
                {
                    Text = Loc.T("Settings.AiLockedBody"),
                    FontSize = 12,
                    Foreground = _theme.TextSecondary,
                    TextWrapping = TextWrapping.Wrap,
                });
                aiStack.Children.Add(new TextBlock
                {
                    Text = Loc.T("Settings.AiByokNote"),
                    FontSize = 11.5,
                    Foreground = _theme.TextSecondary,
                    TextWrapping = TextWrapping.Wrap,
                });
                aiStack.Children.Add(IconTextButton(Loc.T("Settings.AiUnlockBtn"), "\uE735", () =>
                {
                    openPremiumFeature = Loc.T("Settings.TabAi");
                    dialog?.Hide();
                }, accent: true));
                tab4Ai.Children.Add(DialogSectionCard(aiStack, aiAccent));
            }

            // --- Tab 5: Help & About (Fixes 3 missing-label buttons with IconTextButton) ---
            var helpBtnStack = new StackPanel { Spacing = 8 };
            helpBtnStack.Children.Add(new TextBlock
            {
                Text = Loc.T("Settings.SectionQuickGuide"),
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = _theme.TextPrimary,
            });
            var helpPenBtn = IconTextButton(Loc.T("Settings.PenSettingsBtn"), "\uE70F", () => selectTab?.Invoke(1));
            helpPenBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
            var helpOnboardBtn = IconTextButton(Loc.T("Settings.OpenOnboarding"), "\uE946", () =>
            {
                reopenOnboarding = true;
                dialog?.Hide();
            });
            helpOnboardBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
            var helpTourBtn = IconTextButton(Loc.T("Settings.StartTour"), "\uE768", () =>
            {
                startTour = true;
                dialog?.Hide();
            });
            helpTourBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
            var helpLogsBtn = IconTextButton(Loc.T("Settings.OpenLogsFolder"), "\uE8B7", ErrorDiagnostics.OpenLogsFolder);
            helpLogsBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
            var helpPrivacyBtn = IconTextButton(Loc.T("Settings.PrivacyBtn"), "\uE72E", () =>
            {
                showPrivacy = true;
                dialog?.Hide();
            });
            helpPrivacyBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
            var helpSampleBtn = IconTextButton(Loc.T("Menu.SampleBoard"), "\uE82D", () =>
            {
                openSampleBoard = true;
                dialog?.Hide();
            });
            helpSampleBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
            var helpRateBtn = IconTextButton(Loc.T("Review.RateBtn"), "\uE734", () => _ = TriggerStoreReviewAsync());
            helpRateBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
            helpBtnStack.Children.Add(helpPenBtn);
            helpBtnStack.Children.Add(helpOnboardBtn);
            helpBtnStack.Children.Add(helpTourBtn);
            helpBtnStack.Children.Add(helpSampleBtn);
            helpBtnStack.Children.Add(helpRateBtn);
            helpBtnStack.Children.Add(helpLogsBtn);
            helpBtnStack.Children.Add(helpPrivacyBtn);

            var shortcutsCard = new StackPanel { Spacing = 6 };
            shortcutsCard.Children.Add(new TextBlock
            {
                Text = Loc.T("Settings.ShortcutsTitle"),
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = _theme.TextPrimary,
            });
            shortcutsCard.Children.Add(new TextBlock
            {
                Text = Loc.T("Settings.ShortcutsBody"),
                FontSize = 11.5,
                LineHeight = 19,
                Foreground = _theme.TextSecondary,
                TextWrapping = TextWrapping.Wrap,
            });

            var aboutRow = new Grid { ColumnSpacing = 12 };
            aboutRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            aboutRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var aboutTextStack = new StackPanel { Spacing = 3 };
            aboutTextStack.Children.Add(new TextBlock
            {
                Text = Loc.T("Settings.AboutTitle"),
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = _theme.TextPrimary,
            });
            aboutTextStack.Children.Add(new TextBlock
            {
                Text = Loc.T("Settings.AboutVersion"),
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = _theme.AccentBrush,
            });
            aboutTextStack.Children.Add(new TextBlock
            {
                Text = Loc.T("Settings.AboutDesc"),
                FontSize = 11.5,
                Foreground = _theme.TextSecondary,
                TextWrapping = TextWrapping.Wrap,
            });
            var aboutLogo = BrandLogo.Create(34);
            Grid.SetColumn(aboutTextStack, 1);
            aboutRow.Children.Add(aboutLogo);
            aboutRow.Children.Add(aboutTextStack);

            var tab5Help = new StackPanel { Spacing = 10 };
            tab5Help.Children.Add(DialogSectionCard(helpBtnStack));
            tab5Help.Children.Add(DialogSectionCard(shortcutsCard));
            tab5Help.Children.Add(DialogSectionCard(aboutRow, Color.FromArgb(255, 0, 134, 120)));

            // --- Assemble 2-Column Fluent 2 Navigation Rail Layout ---
            var tabDefs = new (string Label, string Glyph, StackPanel Content)[]
            {
                (Loc.T("Settings.TabGeneral"), "\uE713", tab0General),
                (Loc.T("Settings.TabPenPaper"), "\uEDFB", tab1PenPaper),
                (Loc.T("Settings.TabStorage"), "\uE8B7", tab2Storage),
                (Loc.T("Settings.TabOcr"), "\uE8D2", tab3Ocr),
                (Loc.T("Settings.TabAi"), "\uE99A", tab4Ai),
                (Loc.T("Settings.TabHelp"), "\uE946", tab5Help),
            };

            bool compactLayout = _field.ActualWidth > 0 && _field.ActualWidth < 680;
            var contentScroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                MaxHeight = 440,
                Padding = new Thickness(0, 0, 6, 0),
            };

            var navButtons = new (Button Btn, Border Indicator)[tabDefs.Length];
            var tealAccent = Color.FromArgb(255, 0, 134, 120);

            void PaintTabs()
            {
                for (int i = 0; i < navButtons.Length; i++)
                {
                    bool selected = i == activeTab;
                    var (btn, indicator) = navButtons[i];
                    btn.Background = selected
                        ? _theme.ActiveChip
                        : Brush(Colors.Transparent);
                    btn.BorderBrush = selected ? _theme.AccentBrush : Brush(Colors.Transparent);
                    btn.BorderThickness = new Thickness(compactLayout && selected ? 1.5 : 0);
                    indicator.Visibility = !compactLayout && selected ? Visibility.Visible : Visibility.Collapsed;
                }
                contentScroll.Content = tabDefs[activeTab].Content;
                contentScroll.ChangeView(null, 0, null, disableAnimation: true);
            }

            selectTab = idx =>
            {
                activeTab = Math.Clamp(idx, 0, tabDefs.Length - 1);
                PaintTabs();
            };

            Panel navPanel = compactLayout
                ? new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 }
                : new StackPanel { Spacing = 4 };

            if (!compactLayout)
            {
                var railHeader = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 8,
                    Margin = new Thickness(8, 2, 6, 8),
                };
                railHeader.Children.Add(BrandLogo.Create(20));
                railHeader.Children.Add(new TextBlock
                {
                    Text = "FluentInk V4",
                    FontSize = 12.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = _theme.TextSecondary,
                    VerticalAlignment = VerticalAlignment.Center,
                });
                navPanel.Children.Add(railHeader);
            }

            for (int i = 0; i < tabDefs.Length; i++)
            {
                int idx = i;
                var def = tabDefs[i];
                var indicator = new Border
                {
                    Width = 3,
                    Height = 18,
                    CornerRadius = new CornerRadius(2),
                    Background = Brush(tealAccent),
                    VerticalAlignment = VerticalAlignment.Center,
                    Visibility = Visibility.Collapsed,
                };
                var innerRow = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 8,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                if (!compactLayout)
                    innerRow.Children.Add(indicator);
                innerRow.Children.Add(new FontIcon
                {
                    Glyph = def.Glyph,
                    FontFamily = new FontFamily("Segoe MDL2 Assets"),
                    FontSize = 14,
                    Foreground = _theme.TextPrimary,
                    VerticalAlignment = VerticalAlignment.Center,
                });
                innerRow.Children.Add(new TextBlock
                {
                    Text = def.Label,
                    FontSize = 12.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = _theme.TextPrimary,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                });
                var navBtn = new Button
                {
                    Content = innerRow,
                    HorizontalAlignment = compactLayout ? HorizontalAlignment.Left : HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                    Padding = compactLayout ? new Thickness(10, 6, 10, 6) : new Thickness(6, 8, 10, 8),
                    MinHeight = 34,
                    CornerRadius = new CornerRadius(8),
                    Background = Brush(Colors.Transparent),
                    BorderThickness = new Thickness(0),
                };
                navBtn.Click += (_, _) => selectTab(idx);
                navButtons[i] = (navBtn, indicator);
                navPanel.Children.Add(navBtn);
            }

            UIElement rootLayout;
            double minModalWidth;
            if (compactLayout)
            {
                var navScroll = new ScrollViewer
                {
                    Content = navPanel,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                };
                var stack = new StackPanel { Spacing = 10 };
                stack.Children.Add(navScroll);
                stack.Children.Add(contentScroll);
                rootLayout = stack;
                minModalWidth = 380;
            }
            else
            {
                var railBorder = new Border
                {
                    Width = 195,
                    Padding = new Thickness(6),
                    CornerRadius = new CornerRadius(10),
                    Background = Brush(Color.FromArgb(_theme.IsDark ? (byte)24 : (byte)12, 128, 140, 148)),
                    BorderBrush = _theme.DockBorder,
                    BorderThickness = new Thickness(1),
                    VerticalAlignment = VerticalAlignment.Stretch,
                    Child = navPanel,
                };
                var twoCol = new Grid { ColumnSpacing = 14, MinHeight = 400 };
                twoCol.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(195) });
                twoCol.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                Grid.SetColumn(contentScroll, 1);
                twoCol.Children.Add(railBorder);
                twoCol.Children.Add(contentScroll);
                rootLayout = twoCol;
                minModalWidth = 680;
            }

            PaintTabs();

            dialog = FeatureDialog(
                Loc.T("Settings.Title"),
                Loc.T("Sub.Settings"),
                "\uE713",
                tealAccent,
                rootLayout,
                primary: Loc.T("Common.Save"),
                close: Loc.T("Common.Cancel"),
                defaultButton: ContentDialogButton.Primary,
                minWidth: minModalWidth,
                maxHeight: 500
            );
            dialog.Resources["ContentDialogMaxWidth"] = 780d;
            dialog.Resources["ContentDialogMinWidth"] = minModalWidth + 40;

            ContentDialogResult result;
            try
            {
                result = await ShowNotice(dialog);
            }
            finally
            {
                cts.Cancel();
            }

            if (result == ContentDialogResult.Primary)
            {
                int langIndex = Math.Clamp(langBox.SelectedIndex, 0, langCodes.Length - 1);
                string newLang = langCodes[langIndex];
                string newTheme = themeBox.SelectedIndex switch { 1 => "Light", 2 => "Dark", _ => "System" };
                int savedRetention = HasPremium ? selectedRetention : 5;
                var chosenBoard = boardOptions[Math.Clamp(defaultBoardBox.SelectedIndex, 0, boardOptions.Length - 1)];
                var chosenPaper = paperOptions[Math.Clamp(defaultPaperBox.SelectedIndex, 0, paperOptions.Length - 1)];
                var chosenFormat = formatOptions[Math.Clamp(defaultFormatBox.SelectedIndex, 0, formatOptions.Length - 1)];

                _settings.Update(s => s with
                {
                    Language = newLang,
                    Theme = newTheme,
                    DefaultFolder = defaultFolder,
                    HistoryRetention = savedRetention,
                    TouchWriteEnabled = penDraft.GetTouchWrite(),
                    RightDragErase = penDraft.GetRightDragErase(),
                    SmartShapeLinesOnly = penDraft.GetLinesOnly(),
                    DefaultBoardColor = chosenBoard.ToString(),
                    DefaultPaper = chosenPaper.ToString(),
                    DefaultPageFormat = chosenFormat.ToString(),
                });
                penDraft.SavePen();
                if (!InPdf && !_dirty && _document.Count == 0 && CurrentObjects.Count == 0 && _notebookPages.Count <= 1)
                {
                    _boardColor = chosenBoard;
                    _paper = chosenPaper;
                    if (_paper == Paper.Oled)
                        _boardColor = BoardColor.OledBlack;
                    _pageFormat = chosenFormat;
                    _a4 = chosenFormat == PageFormat.A4;
                    UpdatePageFormatLabel();
                }
                Loc.Configure(newLang);
                ApplyChromeTheme();
                RefreshLocalizedLabels();
                Refresh();
            }

            if (openSampleBoard && !_closeAfterOperation)
                OpenSampleLessonBoard();
            else if (showPrivacy && !_closeAfterOperation)
            {
                await ShowNotice(Notice(
                    Loc.T("Settings.PrivacyTitle"),
                    Loc.T("Settings.PrivacyBody"),
                    NoticeTone.Info,
                    Loc.T("Common.Close"),
                    subtitle: Loc.T("Settings.AboutVersion")
                ));
            }
            if (openPremiumFeature != null && !_closeAfterOperation)
                ShowPremium(openPremiumFeature);
            else if (reopenOnboarding && !_closeAfterOperation)
                ShowOnboarding(0);
            else if (startTour && !_closeAfterOperation)
                StartTour(0);
        });
    }

    private static void OpenFolderInExplorer(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
        }
        catch { }
    }

    private async Task<bool> EnsureVietnameseModelAvailableAsync()
    {
        if (VietnameseModelManager.IsInstalled())
            return true;

        var status = new TextBlock { Text = Loc.T("Ocr.MissingBody"), TextWrapping = TextWrapping.Wrap };
        var bar = new ProgressBar { Minimum = 0, Maximum = 1, Visibility = Visibility.Collapsed };
        var panel = new StackPanel { Spacing = 8, MinWidth = 320 };
        panel.Children.Add(status);
        panel.Children.Add(bar);

        using var cts = new CancellationTokenSource();
        var dialog = FeatureDialog(
            Loc.T("Ocr.MissingTitle"),
            Loc.T("Sub.OcrMissing"),
            "\uE896",
            Color.FromArgb(255, 79, 70, 229),
            panel,
            primary: Loc.T("Ocr.DownloadNow"),
            close: Loc.T("Common.Cancel"),
            defaultButton: ContentDialogButton.Primary,
            minWidth: 360
        );
        bool downloaded = false;
        dialog.PrimaryButtonClick += async (_, e) =>
        {
            var deferral = e.GetDeferral();
            dialog.IsPrimaryButtonEnabled = false;
            bar.Visibility = Visibility.Visible;
            try
            {
                var progress = new Progress<(string FileName, double Fraction)>(p =>
                {
                    bar.Value = p.Fraction;
                    status.Text = Loc.F("Settings.OcrDownloading", p.FileName, p.Fraction);
                });
                await VietnameseModelManager.DownloadAsync(progress, cts.Token);
                downloaded = true;
            }
            catch (OperationCanceledException)
            {
                e.Cancel = true;
            }
            catch (Exception ex)
            {
                e.Cancel = true;
                status.Text = ex.Message;
            }
            finally
            {
                dialog.IsPrimaryButtonEnabled = true;
                bar.Visibility = Visibility.Collapsed;
                deferral.Complete();
            }
        };
        try
        {
            await dialog.ShowAsync();
            return downloaded || VietnameseModelManager.IsInstalled();
        }
        finally
        {
            cts.Cancel();
        }
    }
}
