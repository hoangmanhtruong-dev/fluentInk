using FluentInk.Core;
using FluentInk.UI.Services;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.Text;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Shapes;

namespace FluentInk.UI;

internal sealed partial class Workspace
{
    private Grid? _onboardingOverlay;
    private int _onboardingStep;
    private bool IsGuideOpen => _onboardingOverlay != null || _tourOverlay != null;

    private void MaybeShowOnboarding()
    {
        if (_settings == null
            || _settings.Data.SeenOnboarding
            || InPdf
            || _document.Count > 0
            || _startupFile != null
            || _notebookDraft.Path != null
            || Environment.GetEnvironmentVariable("FLUENTINK_DATA_DIR") != null)
            return;

        ShowOnboarding(0);
    }

    private void ShowOnboarding(int step = 0)
    {
        CloseTour(persist: false);
        DismissQuickStart(persist: false);
        _onboardingStep = Math.Clamp(step, 0, 2);

        if (_onboardingOverlay != null)
            View.Children.Remove(_onboardingOverlay);

        var scrim = new Grid
        {
            Background = Brush(Color.FromArgb(158, 9, 14, 18)),
            RequestedTheme = _theme.XamlTheme,
        };
        Canvas.SetZIndex(scrim, 25);

        var card = new Border
        {
            Width = 572,
            MaxWidth = 572,
            CornerRadius = new CornerRadius(20),
            Background = _theme.DockBackground,
            BorderBrush = _theme.DockBorder,
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            RequestedTheme = _theme.XamlTheme,
        };

        var root = new StackPanel();
        root.Children.Add(BuildOnboardingHero());
        root.Children.Add(BuildOnboardingBody());
        root.Children.Add(BuildOnboardingFooter());
        card.Child = root;

        scrim.Children.Add(card);
        _onboardingOverlay = scrim;
        View.Children.Add(scrim);
        UpdateWritingInput();
    }

    private Border BuildOnboardingHero()
    {
        var gradient = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 1),
        };
        gradient.GradientStops.Add(new GradientStop { Color = Color.FromArgb(255, 0, 86, 78), Offset = 0 });
        gradient.GradientStops.Add(new GradientStop { Color = Color.FromArgb(255, 16, 152, 138), Offset = 1 });

        var hero = new Border
        {
            Background = gradient,
            CornerRadius = new CornerRadius(19, 19, 0, 0),
            Padding = new Thickness(24, 18, 18, 16),
        };

        var outer = new StackPanel { Spacing = 14 };

        var topRow = new Grid();
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var iconCircle = BrandLogo.Create(44);

        var titleStack = new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        titleStack.Children.Add(new TextBlock
        {
            Text = "FluentInk",
            FontSize = 20,
            FontWeight = FontWeights.Bold,
            Foreground = Brush(Colors.White),
        });
        titleStack.Children.Add(new TextBlock
        {
            Text = Loc.T("Onboard.Badge"),
            FontSize = 12,
            Foreground = Brush(Color.FromArgb(220, 224, 249, 245)),
        });

        var closeBtn = Button(Loc.T("Onboard.Skip"), "\uE8BB", () => CloseOnboarding(persist: true));
        closeBtn.Foreground = Brush(Colors.White);
        closeBtn.VerticalAlignment = VerticalAlignment.Top;

        Grid.SetColumn(titleStack, 1);
        Grid.SetColumn(closeBtn, 2);
        topRow.Children.Add(iconCircle);
        topRow.Children.Add(titleStack);
        topRow.Children.Add(closeBtn);
        outer.Children.Add(topRow);

        var pills = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        for (int i = 0; i < 3; i++)
        {
            int idx = i;
            bool active = idx == _onboardingStep;
            var pillBtn = new Button
            {
                Width = active ? 28 : 10,
                Height = 6,
                MinWidth = 6,
                MinHeight = 6,
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(3),
                BorderThickness = new Thickness(0),
                Background = Brush(active ? Colors.White : Color.FromArgb(100, 255, 255, 255)),
            };
            pillBtn.Click += (_, _) => ShowOnboarding(idx);
            pills.Children.Add(pillBtn);
        }
        outer.Children.Add(pills);

        hero.Child = outer;
        return hero;
    }

    private UIElement BuildOnboardingBody()
    {
        var body = new StackPanel
        {
            Padding = new Thickness(24, 18, 24, 10),
            Spacing = 12,
            MinHeight = 258,
        };

        if (_onboardingStep == 0)
        {
            body.Children.Add(new TextBlock
            {
                Text = Loc.T("Onboard.Step1Title"),
                FontSize = 18,
                FontWeight = FontWeights.SemiBold,
            });
            body.Children.Add(new TextBlock
            {
                Text = Loc.T("Onboard.Step1Sub"),
                FontSize = 13,
                Foreground = _theme.TextSecondary,
                TextWrapping = TextWrapping.Wrap,
            });

            var grid = new Grid { ColumnSpacing = 10, RowSpacing = 10, Margin = new Thickness(0, 4, 0, 0) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            void AddBoardCard(int col, int row, BoardColor board, Paper paper, string titleKey, string descKey, bool popular)
            {
                bool selected = EffectiveBoardColor == board && _paper == paper;
                var rgb = BoardColorInfo.SurfaceRgb(board);
                var preview = new Border
                {
                    Height = 46,
                    CornerRadius = new CornerRadius(7),
                    Background = Brush(Color.FromArgb(255, rgb.R, rgb.G, rgb.B)),
                    BorderBrush = Brush(Color.FromArgb(70, 128, 140, 148)),
                    BorderThickness = new Thickness(1),
                    Child = BuildMiniBoardPreview(paper, BoardColorInfo.IsDark(board)),
                };

                var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                titleRow.Children.Add(new TextBlock
                {
                    Text = Loc.T(titleKey),
                    FontWeight = FontWeights.SemiBold,
                    FontSize = 13,
                });
                if (popular)
                {
                    titleRow.Children.Add(new Border
                    {
                        Background = _theme.ActiveChip,
                        CornerRadius = new CornerRadius(4),
                        Padding = new Thickness(5, 1, 5, 1),
                        Child = new TextBlock
                        {
                            Text = Loc.T("Onboard.TagPopular"),
                            FontSize = 10,
                            FontWeight = FontWeights.SemiBold,
                            Foreground = _theme.AccentBrush,
                        },
                    });
                }

                var inner = new StackPanel { Spacing = 6, HorizontalAlignment = HorizontalAlignment.Stretch };
                inner.Children.Add(preview);
                inner.Children.Add(titleRow);
                inner.Children.Add(new TextBlock
                {
                    Text = Loc.T(descKey),
                    FontSize = 11.5,
                    Foreground = _theme.TextSecondary,
                    TextWrapping = TextWrapping.Wrap,
                });

                var btn = new Button
                {
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Padding = new Thickness(10),
                    CornerRadius = new CornerRadius(12),
                    Background = selected ? _theme.ActiveChip : Brush(Colors.Transparent),
                    BorderBrush = selected ? _theme.AccentBrush : _theme.DockBorder,
                    BorderThickness = new Thickness(selected ? 2 : 1),
                    Content = inner,
                };
                btn.Click += (_, _) =>
                {
                    _boardColor = board;
                    _paper = paper;
                    ApplyChromeTheme();
                    Refresh();
                    ShowOnboarding(0);
                };
                Grid.SetColumn(btn, col);
                Grid.SetRow(btn, row);
                grid.Children.Add(btn);
            }

            AddBoardCard(0, 0, BoardColor.White, Paper.Dots, "QuickStart.Whiteboard", "Onboard.BoardWhiteDesc", false);
            AddBoardCard(1, 0, BoardColor.ChalkGreen, Paper.SchoolGrid, "QuickStart.Chalkboard", "Onboard.BoardChalkDesc", true);
            AddBoardCard(0, 1, BoardColor.White, Paper.SchoolGrid, "QuickStart.SchoolGrid", "Onboard.BoardSchoolDesc", false);
            AddBoardCard(1, 1, BoardColor.Cream, Paper.Ruled, "Board.Cream", "Onboard.BoardCreamDesc", false);
            body.Children.Add(grid);
        }
        else if (_onboardingStep == 1)
        {
            body.Children.Add(new TextBlock
            {
                Text = Loc.T("Onboard.Step2Title"),
                FontSize = 18,
                FontWeight = FontWeights.SemiBold,
            });
            body.Children.Add(new TextBlock
            {
                Text = Loc.T("Onboard.Step2Sub"),
                FontSize = 13,
                Foreground = _theme.TextSecondary,
                TextWrapping = TextWrapping.Wrap,
            });

            Button ChoiceChip(string label, bool active, Action onClick)
            {
                var btn = new Button
                {
                    Content = label,
                    Padding = new Thickness(12, 6, 12, 6),
                    CornerRadius = new CornerRadius(8),
                    Background = active ? _theme.ActiveButton : Brush(Colors.Transparent),
                    BorderBrush = active ? _theme.AccentBrush : _theme.DockBorder,
                    BorderThickness = new Thickness(active ? 1.5 : 1),
                };
                btn.Click += (_, _) => onClick();
                return btn;
            }

            body.Children.Add(new TextBlock { Text = Loc.T("Settings.Language"), FontWeight = FontWeights.SemiBold, FontSize = 13 });
            var langRow = Row();
            langRow.Spacing = 8;
            foreach (var (code, key) in new[] { ("vi", "Settings.LangVi"), ("en", "Settings.LangEn"), ("auto", "Settings.LangAuto") })
            {
                langRow.Children.Add(ChoiceChip(Loc.T(key), (_settings?.Data.Language ?? "auto") == code, () =>
                {
                    _settings?.Update(s => s with { Language = code });
                    Loc.Configure(code);
                    RefreshLocalizedLabels();
                    ShowOnboarding(1);
                }));
            }
            body.Children.Add(langRow);

            body.Children.Add(new TextBlock { Text = Loc.T("Settings.Theme"), FontWeight = FontWeights.SemiBold, FontSize = 13 });
            var themeRow = Row();
            themeRow.Spacing = 8;
            foreach (var (th, key) in new[] { ("System", "Settings.ThemeSystem"), ("Light", "Settings.ThemeLight"), ("Dark", "Settings.ThemeDark") })
            {
                themeRow.Children.Add(ChoiceChip(Loc.T(key), (_settings?.Data.Theme ?? "System") == th, () =>
                {
                    _settings?.Update(s => s with { Theme = th });
                    ApplyChromeTheme();
                    Refresh();
                    ShowOnboarding(1);
                }));
            }
            body.Children.Add(themeRow);

            body.Children.Add(new TextBlock { Text = Loc.T("Onboard.PageFormatLabel"), FontWeight = FontWeights.SemiBold, FontSize = 13 });
            var fmtRow = Row();
            fmtRow.Spacing = 8;
            foreach (var (fmt, key) in new[]
            {
                (PageFormat.Infinite, "Page.Infinite"),
                (PageFormat.A4, "Page.A4"),
                (PageFormat.Letter, "Page.Letter"),
                (PageFormat.Slide16x9, "Page.Slide"),
            })
            {
                fmtRow.Children.Add(ChoiceChip(Loc.T(key), _pageFormat == fmt, () =>
                {
                    SetPageFormat(fmt);
                    ShowOnboarding(1);
                }));
            }
            body.Children.Add(fmtRow);
        }
        else
        {
            body.Children.Add(new TextBlock
            {
                Text = Loc.T("Onboard.Step3Title"),
                FontSize = 18,
                FontWeight = FontWeights.SemiBold,
            });
            body.Children.Add(new TextBlock
            {
                Text = Loc.T("Onboard.Step3Sub"),
                FontSize = 13,
                Foreground = _theme.TextSecondary,
                TextWrapping = TextWrapping.Wrap,
            });

            void AddTip(string glyph, Color badgeBg, string titleKey, string bodyKey)
            {
                var row = new Grid { ColumnSpacing = 12 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                var badge = new Border
                {
                    Width = 38,
                    Height = 38,
                    CornerRadius = new CornerRadius(10),
                    Background = Brush(badgeBg),
                    VerticalAlignment = VerticalAlignment.Top,
                    Child = new FontIcon
                    {
                        Glyph = glyph,
                        FontFamily = new FontFamily("Segoe MDL2 Assets"),
                        FontSize = 17,
                        Foreground = Brush(Colors.White),
                    },
                };
                var textStack = new StackPanel { Spacing = 2 };
                textStack.Children.Add(new TextBlock
                {
                    Text = Loc.T(titleKey),
                    FontWeight = FontWeights.SemiBold,
                    FontSize = 13.5,
                });
                textStack.Children.Add(new TextBlock
                {
                    Text = Loc.T(bodyKey),
                    FontSize = 12,
                    Foreground = _theme.TextSecondary,
                    TextWrapping = TextWrapping.Wrap,
                });
                Grid.SetColumn(textStack, 1);
                row.Children.Add(badge);
                row.Children.Add(textStack);

                body.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(12),
                    BorderBrush = _theme.DockBorder,
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(12, 9, 12, 9),
                    Child = row,
                });
            }

            AddTip("\uE8C8", Color.FromArgb(255, 0, 121, 112), "Onboard.Tip1Title", "Onboard.Tip1Body");
            AddTip("\uECC6", Color.FromArgb(255, 45, 114, 178), "Onboard.Tip2Title", "Onboard.Tip2Body");
            AddTip("\uE786", Color.FromArgb(255, 122, 82, 180), "Onboard.Tip3Title", "Onboard.Tip3Body");
        }

        return body;
    }

    private UIElement BuildMiniBoardPreview(Paper paper, bool dark)
    {
        var canvas = new Canvas { IsHitTestVisible = false };
        var lineColor = dark ? Color.FromArgb(95, 224, 240, 232) : Color.FromArgb(95, 110, 145, 165);
        var stroke = Brush(lineColor);
        if (paper == Paper.Dots)
        {
            for (int x = 14; x < 230; x += 22)
                for (int y = 11; y < 40; y += 14)
                {
                    var dot = new Ellipse { Width = 2.5, Height = 2.5, Fill = stroke };
                    Canvas.SetLeft(dot, x);
                    Canvas.SetTop(dot, y);
                    canvas.Children.Add(dot);
                }
        }
        else if (paper == Paper.Ruled)
        {
            for (int y = 11; y <= 35; y += 12)
                canvas.Children.Add(new Line { X1 = 8, Y1 = y, X2 = 228, Y2 = y, Stroke = stroke, StrokeThickness = 1 });
        }
        else if (paper == Paper.SchoolGrid)
        {
            for (int y = 8; y <= 40; y += 16)
                canvas.Children.Add(new Line { X1 = 6, Y1 = y, X2 = 232, Y2 = y, Stroke = stroke, StrokeThickness = 1 });
            for (int x = 14; x <= 222; x += 16)
                canvas.Children.Add(new Line { X1 = x, Y1 = 4, X2 = x, Y2 = 42, Stroke = stroke, StrokeThickness = 1 });
        }
        var sampleInk = new Polyline
        {
            Stroke = Brush(dark ? Colors.White : Color.FromArgb(255, 30, 43, 48)),
            StrokeThickness = 2.2,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
        };
        sampleInk.Points.Add(new Point(18, 28));
        sampleInk.Points.Add(new Point(34, 16));
        sampleInk.Points.Add(new Point(48, 29));
        sampleInk.Points.Add(new Point(68, 19));
        canvas.Children.Add(sampleInk);
        return canvas;
    }

    private UIElement BuildOnboardingFooter()
    {
        var footer = new Grid { Padding = new Thickness(24, 8, 24, 20) };
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var leftBtn = _onboardingStep == 0
            ? Button(Loc.T("Onboard.Skip"), null, () => CloseOnboarding(persist: true))
            : Button(Loc.T("Onboard.Back"), null, () => ShowOnboarding(_onboardingStep - 1));
        footer.Children.Add(leftBtn);

        var rightRow = Row();
        rightRow.Spacing = 8;
        if (_onboardingStep < 2)
        {
            var next = new Button
            {
                Content = Loc.T("Onboard.Next"),
                Background = _theme.AccentBrush,
                Foreground = Brush(Colors.White),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(16, 7, 16, 7),
                FontWeight = FontWeights.SemiBold,
            };
            next.Click += (_, _) => ShowOnboarding(_onboardingStep + 1);
            rightRow.Children.Add(next);
        }
        else
        {
            var writeBtn = new Button
            {
                Content = Loc.T("Onboard.StartWriting"),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(14, 7, 14, 7),
                BorderBrush = _theme.DockBorder,
                BorderThickness = new Thickness(1),
            };
            writeBtn.Click += (_, _) => CloseOnboarding(persist: true);
            rightRow.Children.Add(writeBtn);

            var tourBtn = new Button
            {
                Content = Loc.T("Onboard.StartTour"),
                Background = _theme.AccentBrush,
                Foreground = Brush(Colors.White),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(16, 7, 16, 7),
                FontWeight = FontWeights.SemiBold,
            };
            tourBtn.Click += (_, _) => CloseOnboarding(persist: true, startTour: true);
            rightRow.Children.Add(tourBtn);
        }
        Grid.SetColumn(rightRow, 2);
        footer.Children.Add(rightRow);
        return footer;
    }

    private void CloseOnboarding(bool persist = true, bool startTour = false)
    {
        if (_onboardingOverlay != null)
        {
            View.Children.Remove(_onboardingOverlay);
            _onboardingOverlay = null;
            UpdateWritingInput();
        }
        if (persist && _settings != null)
            _settings.Update(s => s with { SeenOnboarding = true, SeenQuickStart = true });
        if (startTour)
            StartTour(0);
    }

    private bool HandleGuideKey(int key)
    {
        if (_onboardingOverlay != null)
        {
            if (key == 0x1B)
                CloseOnboarding(persist: true);
            else if (key == 0x25 && _onboardingStep > 0)
                ShowOnboarding(_onboardingStep - 1);
            else if (key is 0x27 or 0x0D)
            {
                if (_onboardingStep < 2)
                    ShowOnboarding(_onboardingStep + 1);
                else
                    CloseOnboarding(persist: true, startTour: true);
            }
            return true;
        }
        if (_tourOverlay != null)
        {
            if (key == 0x1B)
                CloseTour(persist: true);
            else if (key == 0x25 && _tourStep > 0)
            {
                _tourStep--;
                PositionTourStep();
            }
            else if (key is 0x27 or 0x0D)
            {
                if (_tourStep < 5)
                {
                    _tourStep++;
                    PositionTourStep();
                }
                else
                    CloseTour(persist: true);
            }
            return true;
        }
        return false;
    }
}
