using System.IO;
using FluentInk.Core;
using FluentInk.UI.Services;
using Windows.UI;
using Windows.UI.Text;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace FluentInk.UI;

internal sealed partial class Workspace
{
    private const double RightSidebarRailWidth = 46;
    private const double RightSidebarExpandedWidth = 236;
    private const double LeftFileDrawerWidth = 276;

    private Grid? _leftFileDrawerHost;
    private Border? _leftFileScrim,
        _leftFilePanel;
    private StackPanel? _leftFileContent;
    private TextBlock? _leftFileTitleBlock;

    private Border? _rightSidebarDock;
    private ScrollViewer? _rightSidebarScroll;
    private StackPanel? _rightSidebarStack;
    private Button? _rightSidebarToggleBtn,
        _sidebarOnAirBtn,
        _sidebarPresenterBtn,
        _sidebarOverlayBtn,
        _sidebarAutoTitleBtn;
    private TextBlock? _rightSidebarTitleText;
    private Border? _rightSidebarToggleDivider;
    private bool _rightSidebarExpanded;

    private sealed record RightSidebarEntry(
        Button Button,
        TextBlock LabelBlock,
        TextBlock? ShortcutBlock,
        Border? ProBadge,
        string LocKey,
        Func<bool>? IsActive,
        Func<string>? CustomLabel = null,
        bool IsDanger = false,
        bool IsPremiumFeature = false
    );

    private readonly List<RightSidebarEntry> _rightSidebarEntries = [];
    private readonly List<TextBlock> _rightSidebarSectionHeaders = [];

    private bool IsLeftFileDrawerOpen => _leftFileDrawerHost?.Visibility == Visibility.Visible;

    private double RightSidebarOccupiedWidth =>
        _rightSidebarDock == null || _rightSidebarDock.Visibility != Visibility.Visible
            ? 0
            : (_rightSidebarExpanded ? RightSidebarExpandedWidth : RightSidebarRailWidth) + 14;

    private static string CleanSidebarLabel(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return raw;
        string s = raw.Trim();
        int idx = s.IndexOf(" (R)", StringComparison.Ordinal);
        if (idx > 0)
            s = s[..idx];
        idx = s.IndexOf(" (P)", StringComparison.Ordinal);
        if (idx > 0)
            s = s[..idx];
        idx = s.IndexOf(" (Ctrl", StringComparison.Ordinal);
        if (idx > 0)
            s = s[..idx];
        idx = s.IndexOf("  Ctrl", StringComparison.Ordinal);
        if (idx > 0)
            s = s[..idx];
        return s.TrimEnd();
    }

    // =========================================================================
    // LEFT FILE & SETTINGS DRAWER
    // =========================================================================

    private void BuildLeftFileDrawer()
    {
        _leftFileDrawerHost = new Grid
        {
            Visibility = Visibility.Collapsed,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
        };
        Canvas.SetZIndex(_leftFileDrawerHost, 21);

        _leftFileScrim = new Border
        {
            Background = Brush(Color.FromArgb(72, 0, 0, 0)),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
        };
        _leftFileScrim.PointerPressed += (_, e) =>
        {
            e.Handled = true;
            CloseLeftFileDrawer();
        };

        var headerGrid = new Grid { Margin = new Thickness(4, 2, 2, 8) };
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var logo = BrandLogo.Create(22);
        Grid.SetColumn(logo, 0);
        headerGrid.Children.Add(logo);

        _leftFileTitleBlock = new TextBlock
        {
            Text = Loc.T("Sidebar.FileTitle"),
            FontSize = 14.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = _theme.TextPrimary,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 8, 0),
        };
        Grid.SetColumn(_leftFileTitleBlock, 1);
        headerGrid.Children.Add(_leftFileTitleBlock);

        var closeBtn = Button(Loc.T("App.Close"), "\uE8BB", CloseLeftFileDrawer);
        closeBtn.MinHeight = 30;
        closeBtn.Padding = new Thickness(7, 4, 7, 4);
        Grid.SetColumn(closeBtn, 2);
        headerGrid.Children.Add(closeBtn);

        _leftFileContent = new StackPanel { Spacing = 2, Padding = new Thickness(0, 0, 4, 4) };
        var scroll = new ScrollViewer
        {
            Content = _leftFileContent,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };

        var shellGrid = new Grid();
        shellGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        shellGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(headerGrid, 0);
        Grid.SetRow(scroll, 1);
        shellGrid.Children.Add(headerGrid);
        shellGrid.Children.Add(scroll);

        _leftFilePanel = new Border
        {
            Width = LeftFileDrawerWidth,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Stretch,
            Margin = new Thickness(8, 8, 0, 8),
            Padding = new Thickness(10, 10, 6, 10),
            CornerRadius = new CornerRadius(14),
            Background = _theme.DockBackground,
            BorderBrush = _theme.DockBorder,
            BorderThickness = new Thickness(1),
            RequestedTheme = _theme.XamlTheme,
            Child = shellGrid,
        };

        _leftFileDrawerHost.Children.Add(_leftFileScrim);
        _leftFileDrawerHost.Children.Add(_leftFilePanel);
        View.Children.Add(_leftFileDrawerHost);
    }

    private void ToggleLeftFileDrawer()
    {
        if (Presenting)
            return;
        if (IsLeftFileDrawerOpen)
            CloseLeftFileDrawer();
        else
            OpenLeftFileDrawer();
    }

    private void OpenLeftFileDrawer()
    {
        if (_leftFileDrawerHost == null || _leftFilePanel == null)
            return;
        if (Presenting)
            return;
        PopulateLeftFileDrawer();
        if (_leftFileTitleBlock != null)
            _leftFileTitleBlock.Text = Loc.T("Sidebar.FileTitle");
        _leftFilePanel.RequestedTheme = _theme.XamlTheme;
        _leftFilePanel.Background = _theme.DockBackground;
        _leftFilePanel.BorderBrush = _theme.DockBorder;
        _leftFileDrawerHost.Visibility = Visibility.Visible;
        if (_fileButton != null)
            _fileButton.Background = _theme.ActiveButton;
        UpdateWritingInput();
    }

    private void CloseLeftFileDrawer()
    {
        if (_leftFileDrawerHost == null || _leftFileDrawerHost.Visibility == Visibility.Collapsed)
            return;
        _leftFileDrawerHost.Visibility = Visibility.Collapsed;
        if (_fileButton != null)
            _fileButton.Background = Brush(Colors.Transparent);
        UpdateWritingInput();
    }

    private void PopulateLeftFileDrawer()
    {
        if (_leftFileContent == null)
            return;
        _leftFileContent.Children.Clear();

        void AddSectionHeader(string text)
        {
            _leftFileContent.Children.Add(new TextBlock
            {
                Text = text.ToUpperInvariant(),
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = _theme.TextSecondary,
                Opacity = 0.85,
                Margin = new Thickness(8, 8, 8, 3),
            });
        }

        void AddDivider()
        {
            _leftFileContent.Children.Add(new Border
            {
                Height = 1,
                Background = _theme.DockBorder,
                Opacity = 0.7,
                Margin = new Thickness(6, 5, 6, 3),
            });
        }

        void AddDrawerItem(
            string label,
            string glyph,
            string? shortcut,
            Action action,
            bool active = false,
            bool danger = false,
            bool isPremiumFeature = false,
            bool isGoldIcon = false
        )
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var icon = new FontIcon
            {
                Glyph = glyph,
                FontSize = 14.5,
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            if (danger)
                icon.Foreground = Brush(Color.FromArgb(255, 224, 92, 82));
            else if (isGoldIcon)
                icon.Foreground = Brush(Color.FromArgb(255, 245, 198, 66));
            Grid.SetColumn(icon, 0);
            g.Children.Add(icon);

            var labelHost = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 6, 0),
            };
            var tb = new TextBlock
            {
                Text = label,
                FontSize = 13,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
            };
            if (danger)
                tb.Foreground = Brush(Color.FromArgb(255, 224, 92, 82));
            labelHost.Children.Add(tb);

            if (isPremiumFeature && !HasPremium)
            {
                labelHost.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(5, 1, 5, 1),
                    Background = Brush(Color.FromArgb(46, 245, 196, 66)),
                    BorderBrush = Brush(Color.FromArgb(150, 245, 196, 66)),
                    BorderThickness = new Thickness(1),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock
                    {
                        Text = "PRO",
                        FontSize = 9,
                        FontWeight = FontWeights.Bold,
                        Foreground = Brush(Color.FromArgb(255, 235, 185, 48)),
                    },
                });
            }
            Grid.SetColumn(labelHost, 1);
            g.Children.Add(labelHost);

            if (!string.IsNullOrEmpty(shortcut))
            {
                var sc = new TextBlock
                {
                    Text = shortcut,
                    FontSize = 11,
                    Foreground = _theme.TextSecondary,
                    Opacity = 0.75,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                Grid.SetColumn(sc, 2);
                g.Children.Add(sc);
            }

            var btn = new Button
            {
                Content = g,
                Background = active ? _theme.ActiveChip : Brush(Colors.Transparent),
                BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(8),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                MinHeight = 32,
                Padding = new Thickness(6, 4, 8, 4),
            };
            Windows.UI.Xaml.Automation.AutomationProperties.SetName(btn, label);
            btn.Click += (_, _) =>
            {
                CloseLeftFileDrawer();
                action();
            };
            _leftFileContent.Children.Add(btn);
        }

        // Section 1: Documents & Inline Recent
        AddSectionHeader(Loc.T("Sidebar.SecDocs"));
        AddDrawerItem(Loc.T("Menu.NewNotebook"), "\uE8A5", "Ctrl+N", NewNotebook);
        AddDrawerItem(Loc.T("Menu.Open"), "\uE8E5", "Ctrl+O", OpenFile);
        AddDrawerItem(Loc.T("Menu.Library"), "\uE8F1", "Ctrl+L", ShowLibrary);

        var recentEntries = Library.List()
            .Where(e => File.Exists(e.Path))
            .Take(5)
            .ToArray();
        var recentHeaderRow = new Grid { Margin = new Thickness(8, 6, 6, 2) };
        recentHeaderRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        recentHeaderRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        recentHeaderRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var recentIcon = new FontIcon
        {
            Glyph = "\uE81C",
            FontSize = 12,
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            Foreground = _theme.TextSecondary,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(recentIcon, 0);
        recentHeaderRow.Children.Add(recentIcon);
        var recentLabel = new TextBlock
        {
            Text = Loc.T("Menu.Recent"),
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = _theme.TextSecondary,
            Margin = new Thickness(6, 0, 4, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(recentLabel, 1);
        recentHeaderRow.Children.Add(recentLabel);
        if (recentEntries.Length > 0)
        {
            var clearBtn = new Button
            {
                Content = new TextBlock
                {
                    Text = Loc.T("Menu.ClearRecent"),
                    FontSize = 11,
                    Foreground = _theme.AccentBrush,
                },
                Background = Brush(Colors.Transparent),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(4, 1, 4, 1),
                MinHeight = 20,
            };
            clearBtn.Click += (_, _) =>
            {
                Library.ClearRecent();
                ShowToast(Loc.T("Library.RecentCleared"), NoticeTone.Info);
                PopulateLeftFileDrawer();
            };
            Grid.SetColumn(clearBtn, 2);
            recentHeaderRow.Children.Add(clearBtn);
        }
        _leftFileContent.Children.Add(recentHeaderRow);

        if (recentEntries.Length == 0)
        {
            _leftFileContent.Children.Add(new TextBlock
            {
                Text = Loc.T("Menu.NoRecent"),
                FontSize = 11.5,
                Foreground = _theme.TextSecondary,
                Opacity = 0.7,
                Margin = new Thickness(24, 2, 8, 4),
            });
        }
        else
        {
            foreach (var entry in recentEntries)
            {
                string target = entry.Path;
                string glyph = LibraryStore.IsNotebookKind(entry.Kind) ? "\uE8A5" : "\uEA90";
                var rg = new Grid();
                rg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
                rg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                rg.Children.Add(new FontIcon
                {
                    Glyph = glyph,
                    FontSize = 12,
                    FontFamily = new FontFamily("Segoe MDL2 Assets"),
                    Foreground = _theme.TextSecondary,
                    VerticalAlignment = VerticalAlignment.Center,
                });
                var nameTb = new TextBlock
                {
                    Text = Path.GetFileName(target),
                    FontSize = 12,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(6, 0, 2, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                };
                Grid.SetColumn(nameTb, 1);
                rg.Children.Add(nameTb);
                var rb = new Button
                {
                    Content = rg,
                    Background = Brush(Colors.Transparent),
                    BorderThickness = new Thickness(0),
                    CornerRadius = new CornerRadius(6),
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    MinHeight = 26,
                    Padding = new Thickness(16, 2, 6, 2),
                };
                ToolTipService.SetToolTip(rb, target);
                rb.Click += (_, _) =>
                {
                    CloseLeftFileDrawer();
                    _ = OpenInteractiveFilesAsync([target]);
                };
                _leftFileContent.Children.Add(rb);
            }
        }

        // Section 2: Save & Export
        AddDivider();
        AddSectionHeader(Loc.T("Sidebar.SecSaveExport"));
        AddDrawerItem(Loc.T(InPdf ? "Menu.SaveProject" : "Menu.Save"), "\uE74E", "Ctrl+S", SaveFile);
        AddDrawerItem(Loc.T(InPdf ? "Menu.SaveProjectAs" : "Menu.SaveAs"), "\uE792", "Ctrl+Shift+S", SaveFileAs);
        AddDrawerItem(Loc.T("History.Title"), "\uF738", null, ShowCurrentHistory);
        AddDrawerItem(Loc.T("Menu.ExportHub"), "\uEDE1", "Ctrl+E", ShowExportHub);

        var quickRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            Margin = new Thickness(6, 4, 6, 2),
        };
        void AddQuickChip(string text, string tip, string glyph, Action act)
        {
            var stack = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            stack.Children.Add(new FontIcon
            {
                Glyph = glyph,
                FontSize = 12,
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                VerticalAlignment = VerticalAlignment.Center,
            });
            stack.Children.Add(new TextBlock
            {
                Text = text,
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center,
            });
            var chip = new Button
            {
                Content = stack,
                Background = _theme.ActiveChip,
                BorderBrush = _theme.DockBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7),
                MinHeight = 26,
                Padding = new Thickness(8, 3, 8, 3),
            };
            ToolTipService.SetToolTip(chip, tip);
            chip.Click += (_, _) =>
            {
                CloseLeftFileDrawer();
                act();
            };
            quickRow.Children.Add(chip);
        }
        AddQuickChip("PNG", Loc.T("Menu.ExportPng"), "\uEB9F", ExportPng);
        AddQuickChip(
            "PDF",
            Loc.T(InPdf ? "Menu.ExportPdf" : "Menu.ExportNotebookPdf"),
            "\uEA90",
            InPdf ? ExportPdf : QuickExportNotebookPdf
        );
        AddQuickChip(Loc.T("Menu.Print").TrimEnd('.', '…'), Loc.T("Menu.Print"), "\uE749", QuickPrintDocument);
        _leftFileContent.Children.Add(quickRow);

        if (InPdf)
            AddDrawerItem(Loc.T("Menu.ExportPdfSummary"), "\uE8FD", null, ExportPdfSummary);
        else if (HasFrameCanvas && _frames.Count > 0)
            AddDrawerItem(Loc.T("Menu.ExportFrames"), "\uE786", null, () => ExportFrames(false));

        // Section 3: Presentation & Protection
        AddDivider();
        AddSectionHeader(Loc.T("Sidebar.SecPresentProtect"));
        AddDrawerItem(Loc.T("Menu.Protection"), "\uE72E", null, ProtectDocument);
        AddDrawerItem(Loc.T("Menu.Presentation"), "\uE786", "F5", TogglePresentation, isPremiumFeature: true);
        AddDrawerItem(Loc.T("Live.Presenter"), "\uE7F4", null, ToggleCleanPresenterWindow, IsPresenterWindowOpen);
        AddDrawerItem(Loc.T("Live.Overlay"), "\uEE56", "Ctrl+Shift+O", ToggleScreenAnnotationOverlay, IsScreenOverlayOpen);

        // Section 4: AI & Settings
        AddDivider();
        AddSectionHeader(Loc.T("Sidebar.SecAiSettings"));
        AddDrawerItem(Loc.T("Ai.ChatTitle"), "\uE8BD", "Ctrl+Shift+A", ToggleAiChatPanel, IsAiChatOpen, isPremiumFeature: true);
        AddDrawerItem(Loc.T("Menu.AiKeyTour"), "\uE946", null, () => StartAiKeyTour(0));
        AddDrawerItem(Loc.T("Menu.PenSettings"), "\uEDFB", null, ShowPenSettings);
        AddDrawerItem(Loc.T("Menu.Settings"), "\uE713", "Ctrl+,", ShowSettings);
        AddDrawerItem(Loc.T("Menu.GuideTour"), "\uE946", null, () => ShowOnboarding(0));
        AddDrawerItem(Loc.T("Menu.SampleBoard"), "\uE82D", null, OpenSampleLessonBoard);
        AddDrawerItem(Loc.T("Menu.Premium"), "\uE735", null, () => ShowPremium(), isGoldIcon: true);

        if (InPdf)
        {
            AddDivider();
            AddDrawerItem(Loc.T("Menu.ClosePdf"), "\uE8BB", null, ClosePdf, danger: true);
        }
    }

    // =========================================================================
    // RIGHT TOOLS & TEACHING SIDEBAR
    // =========================================================================

    private void BuildRightToolsSidebar()
    {
        _rightSidebarEntries.Clear();
        _rightSidebarSectionHeaders.Clear();

        var toggleRow = new Grid { Margin = new Thickness(0, 0, 0, 2) };
        toggleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        toggleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _rightSidebarTitleText = new TextBlock
        {
            Text = Loc.T("Sidebar.ToolsTitle"),
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = _theme.TextPrimary,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(6, 0, 4, 0),
            Visibility = Visibility.Collapsed,
        };
        Grid.SetColumn(_rightSidebarTitleText, 0);
        toggleRow.Children.Add(_rightSidebarTitleText);

        _rightSidebarToggleBtn = Button(Loc.T("Sidebar.ExpandTools"), "\uE76B", ToggleRightSidebarExpanded);
        _rightSidebarToggleBtn.MinHeight = 30;
        _rightSidebarToggleBtn.Width = 34;
        _rightSidebarToggleBtn.Padding = new Thickness(0);
        Grid.SetColumn(_rightSidebarToggleBtn, 1);
        toggleRow.Children.Add(_rightSidebarToggleBtn);

        _rightSidebarToggleDivider = new Border
        {
            Height = 1,
            Background = _theme.DockBorder,
            Opacity = 0.7,
            Margin = new Thickness(3, 2, 3, 4),
        };

        _rightSidebarStack = new StackPanel { Spacing = 2 };

        void AddSec(string key)
        {
            var hdr = new TextBlock
            {
                Text = Loc.T(key).ToUpperInvariant(),
                Tag = key,
                FontSize = 10,
                FontWeight = FontWeights.SemiBold,
                Foreground = _theme.TextSecondary,
                Opacity = 0.8,
                Margin = new Thickness(6, 5, 4, 2),
                Visibility = Visibility.Collapsed,
            };
            _rightSidebarSectionHeaders.Add(hdr);
            _rightSidebarStack.Children.Add(hdr);
        }

        void AddSep()
        {
            _rightSidebarStack.Children.Add(new Border
            {
                Height = 1,
                Background = _theme.DockBorder,
                Opacity = 0.65,
                Margin = new Thickness(4, 3, 4, 3),
            });
        }

        Button AddTool(
            string locKey,
            string glyph,
            string? shortcut,
            Action click,
            Func<bool>? isActive = null,
            Func<string>? customLabel = null,
            bool isDanger = false,
            bool isPremiumFeature = false
        )
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var icon = new FontIcon
            {
                Glyph = glyph,
                FontSize = 15,
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            if (isDanger)
                icon.Foreground = Brush(Color.FromArgb(255, 224, 92, 82));
            Grid.SetColumn(icon, 0);
            g.Children.Add(icon);

            string rawTip = customLabel != null ? customLabel() : Loc.T(locKey);
            var labelTb = new TextBlock
            {
                Text = CleanSidebarLabel(rawTip),
                FontSize = 12.5,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 6, 0),
                Visibility = Visibility.Collapsed,
            };
            if (isDanger)
                labelTb.Foreground = Brush(Color.FromArgb(255, 224, 92, 82));
            Grid.SetColumn(labelTb, 1);
            g.Children.Add(labelTb);

            Border? proBadge = null;
            if (isPremiumFeature)
            {
                proBadge = new Border
                {
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(4, 1, 4, 1),
                    Margin = new Thickness(0, 0, 4, 0),
                    Background = Brush(Color.FromArgb(46, 245, 196, 66)),
                    BorderBrush = Brush(Color.FromArgb(150, 245, 196, 66)),
                    BorderThickness = new Thickness(1),
                    VerticalAlignment = VerticalAlignment.Center,
                    Visibility = Visibility.Collapsed,
                    Child = new TextBlock
                    {
                        Text = "PRO",
                        FontSize = 8.5,
                        FontWeight = FontWeights.Bold,
                        Foreground = Brush(Color.FromArgb(255, 235, 185, 48)),
                    },
                };
                Grid.SetColumn(proBadge, 2);
                g.Children.Add(proBadge);
            }

            TextBlock? shortcutTb = null;
            if (!string.IsNullOrEmpty(shortcut))
            {
                shortcutTb = new TextBlock
                {
                    Text = shortcut,
                    FontSize = 10.5,
                    Foreground = _theme.TextSecondary,
                    Opacity = 0.72,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 2, 0),
                    Visibility = Visibility.Collapsed,
                };
                Grid.SetColumn(shortcutTb, 3);
                g.Children.Add(shortcutTb);
            }

            var btn = new Button
            {
                Content = g,
                Background = Brush(Colors.Transparent),
                BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(7),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                MinHeight = 32,
                Padding = new Thickness(5, 4, 5, 4),
            };
            SetButtonTip(btn, rawTip);
            btn.Click += (_, _) => click();

            _rightSidebarEntries.Add(new RightSidebarEntry(
                btn, labelTb, shortcutTb, proBadge, locKey, isActive, customLabel, isDanger, isPremiumFeature));
            _rightSidebarStack.Children.Add(btn);
            return btn;
        }

        // Section 1: Board & Layers
        AddSec("Sidebar.SecBoard");
        _paperPicker = AddTool("Tool.Paper", "\uE809", null, () =>
        {
            if (_paperPicker != null)
                ShowPaperAndFormatMenu(_paperPicker);
        });
        _layersButton = AddTool("Tool.Layers", "\uE81E", "Ctrl+Shift+L", ShowInkLayers);
        _shapesButton = AddTool("Tool.InsertShape", "\uE80A", "Ctrl+Shift+G", ShowTemplates);

        // Section 2: Precision & Writing
        AddSep();
        AddSec("Sidebar.SecPrecision");
        _rulerButton = AddTool("Tool.Ruler", "\uECC6", "R", ToggleRuler, () => _rulerEnabled);
        _protractorButton = AddTool("Tool.Protractor", "\uEA3A", "P", ToggleProtractor, () => _protractorEnabled, isPremiumFeature: true);
        _zoomBoxButton = AddTool("Tool.ZoomBox", "\uE8A3", "Ctrl+Shift+W", ToggleWritingZoom, () => _zoomPanel != null);
        _spaceToolButton = AddTool("Tool.VerticalSpace", "\uE74A", null, ToggleVerticalSpaceTool, () => IsVerticalSpaceToolActive);
        _eyedropperButton = AddTool("Tool.Eyedropper", "\uEF3C", null, ToggleEyedropper, () => IsEyedropperActive);
        _autoButton = AddTool(
            "Tool.AutoScrollOn",
            "\uE72A",
            null,
            () =>
            {
                _auto = !_auto;
                UpdateAutoButtonState();
            },
            () => _auto,
            () => Loc.T(_auto ? "Tool.AutoScrollOn" : "Tool.AutoScrollOff")
        );

        // Section 3: Audio & Teaching
        AddSep();
        AddSec("Sidebar.SecTeaching");
        _audioSyncButton = AddTool(
            "Tool.AudioSync",
            "\uE720",
            null,
            HandleAudioToolbarClick,
            () => IsAudioRecording || _audioTrack?.HasAudio == true
        );
        _sidebarOnAirBtn = AddTool("Live.OnAir", "\uE714", null, ToggleOnAirSafeMode, () => IsOnAirSafeMode);
        _sidebarPresenterBtn = AddTool("Live.Presenter", "\uE7F4", null, ToggleCleanPresenterWindow, () => IsPresenterWindowOpen);
        _sidebarOverlayBtn = AddTool("Live.Overlay", "\uEE56", "Ctrl+Shift+O", ToggleScreenAnnotationOverlay, () => IsScreenOverlayOpen);
        _sidebarAutoTitleBtn = AddTool("PowerUp.AutoTitleBtn", "\uE8D2", null, () => _ = AutoTitleFromTopStrokesAsync());

        // Section 4: Page
        AddSep();
        AddSec("Sidebar.SecPage");
        _clearPageButton = AddTool("Tool.ClearPage", "\uE74D", null, ClearCurrentPage, isDanger: true);

        _rightSidebarScroll = new ScrollViewer
        {
            Content = _rightSidebarStack,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            MaxHeight = 520,
        };

        var outerStack = new StackPanel();
        outerStack.Children.Add(toggleRow);
        outerStack.Children.Add(_rightSidebarToggleDivider);
        outerStack.Children.Add(_rightSidebarScroll);

        _rightSidebarDock = Dock(
            outerStack,
            HorizontalAlignment.Right,
            VerticalAlignment.Center,
            new Thickness(0, 44, 8, 54)
        );
        _rightSidebarDock.CornerRadius = new CornerRadius(14);
        _rightSidebarDock.Padding = new Thickness(5, 5, 5, 5);
        _rightSidebarDock.Width = RightSidebarRailWidth;
        Canvas.SetZIndex(_rightSidebarDock, 15);
        AddEditorControl(_rightSidebarDock);

        ApplyRightSidebarExpansion();
        RefreshRightSidebarVisuals();
    }

    private void ToggleRightSidebarExpanded()
    {
        if (Presenting)
            return;
        _rightSidebarExpanded = !_rightSidebarExpanded;
        ApplyRightSidebarExpansion();
        if (IsAiChatOpen)
            UpdateAiChatLayout(View.ActualWidth > 0 ? View.ActualWidth : _field.ActualWidth);
    }

    private void ApplyRightSidebarExpansion()
    {
        if (_rightSidebarDock == null || _rightSidebarToggleBtn == null)
            return;

        _rightSidebarDock.Width = _rightSidebarExpanded ? RightSidebarExpandedWidth : RightSidebarRailWidth;
        if (_rightSidebarTitleText != null)
            _rightSidebarTitleText.Visibility = _rightSidebarExpanded ? Visibility.Visible : Visibility.Collapsed;

        _rightSidebarToggleBtn.Content = new FontIcon
        {
            Glyph = _rightSidebarExpanded ? "\uE76C" : "\uE76B",
            FontSize = 14,
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
        };
        SetButtonTip(
            _rightSidebarToggleBtn,
            Loc.T(_rightSidebarExpanded ? "Sidebar.CollapseTools" : "Sidebar.ExpandTools")
        );

        foreach (var hdr in _rightSidebarSectionHeaders)
            hdr.Visibility = _rightSidebarExpanded ? Visibility.Visible : Visibility.Collapsed;

        foreach (var entry in _rightSidebarEntries)
        {
            entry.LabelBlock.Visibility = _rightSidebarExpanded ? Visibility.Visible : Visibility.Collapsed;
            if (entry.ShortcutBlock != null)
                entry.ShortcutBlock.Visibility = _rightSidebarExpanded ? Visibility.Visible : Visibility.Collapsed;
            if (entry.ProBadge != null)
                entry.ProBadge.Visibility = _rightSidebarExpanded && entry.IsPremiumFeature && !HasPremium
                    ? Visibility.Visible
                    : Visibility.Collapsed;
            entry.Button.HorizontalContentAlignment =
                _rightSidebarExpanded ? HorizontalAlignment.Stretch : HorizontalAlignment.Center;
            entry.Button.Padding =
                _rightSidebarExpanded ? new Thickness(6, 5, 8, 5) : new Thickness(4, 5, 4, 5);
        }
    }

    private void UpdateRightSidebarLayout(double viewportHeight)
    {
        if (_rightSidebarScroll == null)
            return;
        double h = viewportHeight > 0 ? viewportHeight : 680;
        _rightSidebarScroll.MaxHeight = Math.Max(200, h - 148);
    }

    private void RefreshRightSidebarVisuals()
    {
        foreach (var entry in _rightSidebarEntries)
        {
            bool active = entry.IsActive?.Invoke() == true;
            entry.Button.Background = active ? _theme.ActiveButton : Brush(Colors.Transparent);
            entry.Button.BorderThickness = new Thickness(active ? 1 : 0);
            entry.Button.BorderBrush = active ? _theme.AccentBrush : Brush(Colors.Transparent);
            if (entry.ProBadge != null)
                entry.ProBadge.Visibility = _rightSidebarExpanded && entry.IsPremiumFeature && !HasPremium
                    ? Visibility.Visible
                    : Visibility.Collapsed;
        }
    }

    private void ApplySidebarsTheme()
    {
        if (_leftFilePanel != null)
        {
            _leftFilePanel.RequestedTheme = _theme.XamlTheme;
            _leftFilePanel.Background = _theme.DockBackground;
            _leftFilePanel.BorderBrush = _theme.DockBorder;
            if (_leftFileTitleBlock != null)
                _leftFileTitleBlock.Foreground = _theme.TextPrimary;
            if (IsLeftFileDrawerOpen)
                PopulateLeftFileDrawer();
        }
        if (_rightSidebarDock != null)
        {
            _rightSidebarDock.RequestedTheme = _theme.XamlTheme;
            if (_rightSidebarTitleText != null)
                _rightSidebarTitleText.Foreground = _theme.TextPrimary;
            if (_rightSidebarToggleDivider != null)
                _rightSidebarToggleDivider.Background = _theme.DockBorder;
            foreach (var hdr in _rightSidebarSectionHeaders)
                hdr.Foreground = _theme.TextSecondary;
            foreach (var entry in _rightSidebarEntries)
            {
                if (entry.ShortcutBlock != null)
                    entry.ShortcutBlock.Foreground = _theme.TextSecondary;
            }
            RefreshRightSidebarVisuals();
        }
    }

    private void RefreshSidebarsLocalizedLabels()
    {
        if (_leftFileTitleBlock != null)
            _leftFileTitleBlock.Text = Loc.T("Sidebar.FileTitle");
        if (IsLeftFileDrawerOpen)
            PopulateLeftFileDrawer();

        if (_rightSidebarTitleText != null)
            _rightSidebarTitleText.Text = Loc.T("Sidebar.ToolsTitle");
        if (_rightSidebarToggleBtn != null)
            SetButtonTip(
                _rightSidebarToggleBtn,
                Loc.T(_rightSidebarExpanded ? "Sidebar.CollapseTools" : "Sidebar.ExpandTools")
            );

        foreach (var hdr in _rightSidebarSectionHeaders)
            if (hdr.Tag is string key)
                hdr.Text = Loc.T(key).ToUpperInvariant();

        foreach (var entry in _rightSidebarEntries)
        {
            string tip = entry.CustomLabel != null ? entry.CustomLabel() : Loc.T(entry.LocKey);
            entry.LabelBlock.Text = CleanSidebarLabel(tip);
            SetButtonTip(entry.Button, tip);
        }
        RefreshRightSidebarVisuals();
    }
}
