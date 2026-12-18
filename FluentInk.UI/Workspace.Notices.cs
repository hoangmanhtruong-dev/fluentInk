using FluentInk.UI.Services;
using Windows.UI;
using Windows.UI.Text;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace FluentInk.UI;

internal sealed partial class Workspace
{
    private enum NoticeTone { Info, Warning, Success, Error, Premium, Brand }
    private ContentDialog? _activeNotice;
    private ContentDialog? _activeModalDialog;
    private StackPanel? _toastHost;
    private readonly List<DispatcherTimer> _toastTimers = [];

    private static (string Glyph, Color Accent) ToneVisual(NoticeTone tone) =>
        tone switch
        {
            NoticeTone.Warning => ("\uE7BA", Color.FromArgb(255, 202, 114, 24)),
            NoticeTone.Success => ("\uE73E", Color.FromArgb(255, 28, 152, 92)),
            NoticeTone.Error => ("\uE783", Color.FromArgb(255, 204, 74, 65)),
            NoticeTone.Premium => ("\uE735", Color.FromArgb(255, 110, 80, 182)),
            NoticeTone.Brand => ("\uEDFB", Color.FromArgb(255, 0, 134, 120)),
            _ => ("\uE946", Color.FromArgb(255, 0, 134, 120)),
        };

    private void BuildToast()
    {
        _toastHost = new StackPanel
        {
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 44, 14, 0),
        };
        Canvas.SetZIndex(_toastHost, 22);
        View.Children.Add(_toastHost);
    }

    private void ShowToast(
        string message,
        NoticeTone tone = NoticeTone.Info,
        string? actionLabel = null,
        Action? action = null,
        int durationMs = 2800
    )
    {
        if (_toastHost == null || View.XamlRoot == null || ShouldSuppressToast(tone))
            return;
        bool dark = _theme.IsDark;
        var (glyph, accent) = ToneVisual(tone);

        var grid = new Grid { ColumnSpacing = 10 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var stripe = new Border
        {
            Width = 3.5,
            CornerRadius = new CornerRadius(2),
            Background = Brush(accent),
            Margin = new Thickness(0, 2, 0, 2),
        };
        var badge = new Border
        {
            Width = 26,
            Height = 26,
            CornerRadius = new CornerRadius(7),
            Background = Brush(Color.FromArgb(dark ? (byte)155 : (byte)28, accent.R, accent.G, accent.B)),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new FontIcon
            {
                Glyph = glyph,
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                FontSize = 13,
                Foreground = Brush(dark ? Colors.White : accent),
            },
        };
        var text = new TextBlock
        {
            Text = message,
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = _theme.TextPrimary,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 270,
            VerticalAlignment = VerticalAlignment.Center,
        };

        Grid.SetColumn(badge, 1);
        Grid.SetColumn(text, 2);
        grid.Children.Add(stripe);
        grid.Children.Add(badge);
        grid.Children.Add(text);

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Math.Max(1400, durationMs)) };
        Border card = null!;
        void Dismiss()
        {
            timer.Stop();
            _toastTimers.Remove(timer);
            _toastHost?.Children.Remove(card);
        }

        if (!string.IsNullOrWhiteSpace(actionLabel) && action != null)
        {
            var actBtn = new Button
            {
                Content = actionLabel,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Padding = new Thickness(10, 4, 10, 4),
                MinHeight = 26,
                CornerRadius = new CornerRadius(7),
                Background = Brush(Color.FromArgb(dark ? (byte)140 : (byte)24, accent.R, accent.G, accent.B)),
                Foreground = Brush(dark ? Colors.White : accent),
                VerticalAlignment = VerticalAlignment.Center,
            };
            actBtn.Click += (_, _) =>
            {
                Dismiss();
                action();
            };
            Grid.SetColumn(actBtn, 3);
            grid.Children.Add(actBtn);
        }

        var closeBtn = new Button
        {
            Content = new FontIcon
            {
                Glyph = "\uE8BB",
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                FontSize = 10,
            },
            Padding = new Thickness(6, 4, 6, 4),
            MinWidth = 24,
            MinHeight = 24,
            CornerRadius = new CornerRadius(6),
            Background = Brush(Colors.Transparent),
            VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetName(closeBtn, Loc.T("Common.Close"));
        closeBtn.Click += (_, _) => Dismiss();
        Grid.SetColumn(closeBtn, 4);
        grid.Children.Add(closeBtn);

        card = new Border
        {
            Background = _theme.DockBackground,
            BorderBrush = _theme.DockBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(10, 8, 8, 8),
            RequestedTheme = _theme.XamlTheme,
            Child = grid,
        };

        while (_toastHost.Children.Count >= 3)
        {
            _toastHost.Children.RemoveAt(0);
            if (_toastTimers.Count > 0)
            {
                _toastTimers[0].Stop();
                _toastTimers.RemoveAt(0);
            }
        }

        timer.Tick += (_, _) => Dismiss();
        _toastTimers.Add(timer);
        _toastHost.Children.Add(card);
        timer.Start();
    }

    private void StopToast()
    {
        foreach (var timer in _toastTimers)
            timer.Stop();
        _toastTimers.Clear();
        _toastHost?.Children.Clear();
    }

    private Grid BuildDialogHeader(
        string title,
        string? subtitle,
        string glyph,
        Color accent,
        bool useBrandLogo = false,
        string? badgeTag = null
    )
    {
        bool dark = _theme.IsDark;
        UIElement badge = useBrandLogo
            ? BrandLogo.Create(42)
            : new Border
            {
                Width = 42,
                Height = 42,
                CornerRadius = new CornerRadius(12),
                Background = Brush(Color.FromArgb(dark ? (byte)165 : (byte)28, accent.R, accent.G, accent.B)),
                BorderBrush = Brush(Color.FromArgb(dark ? (byte)120 : (byte)70, accent.R, accent.G, accent.B)),
                BorderThickness = new Thickness(1),
                Child = new FontIcon
                {
                    Glyph = glyph,
                    FontFamily = new FontFamily("Segoe MDL2 Assets"),
                    FontSize = 19,
                    Foreground = Brush(dark ? Colors.White : accent),
                },
            };

        var titleStack = new StackPanel
        {
            Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var titleRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
        };
        titleRow.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 18.5,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
        });
        if (!string.IsNullOrWhiteSpace(badgeTag))
        {
            titleRow.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(7, 2, 7, 2),
                Background = Brush(Color.FromArgb(dark ? (byte)140 : (byte)24, accent.R, accent.G, accent.B)),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = badgeTag,
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Brush(dark ? Colors.White : accent),
                },
            });
        }
        titleStack.Children.Add(titleRow);

        if (!string.IsNullOrWhiteSpace(subtitle))
        {
            titleStack.Children.Add(new TextBlock
            {
                Text = subtitle,
                FontSize = 12,
                Foreground = _theme.TextSecondary,
                TextWrapping = TextWrapping.Wrap,
            });
        }

        var topRow = new Grid { ColumnSpacing = 12, HorizontalAlignment = HorizontalAlignment.Stretch };
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(titleStack, 1);
        topRow.Children.Add(badge);
        topRow.Children.Add(titleStack);
        AutomationProperties.SetName(topRow, title);
        return topRow;
    }

    private UIElement WrapDialogContentWithDivider(UIElement inner, double minWidth, double maxHeight)
    {
        var outer = new Grid
        {
            MinWidth = minWidth,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            RowSpacing = 12,
        };
        outer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        outer.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var divider = new Border
        {
            Height = 1,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Background = _theme.DockBorder,
            Opacity = 0.78,
        };
        var scroll = new ScrollViewer
        {
            Content = inner,
            MaxHeight = maxHeight,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        Grid.SetRow(scroll, 1);
        outer.Children.Add(divider);
        outer.Children.Add(scroll);
        return outer;
    }

    private static void StyleDialogColors(ContentDialog dialog)
    {
        var teal = Color.FromArgb(255, 0, 115, 104);
        var tealHover = Color.FromArgb(255, 0, 137, 124);
        var tealPressed = Color.FromArgb(255, 0, 95, 86);
        var tealDisabled = Color.FromArgb(128, 0, 115, 104);

        dialog.Resources["AccentButtonBackground"] = Brush(teal);
        dialog.Resources["AccentButtonBackgroundPointerOver"] = Brush(tealHover);
        dialog.Resources["AccentButtonBackgroundPressed"] = Brush(tealPressed);
        dialog.Resources["AccentButtonBackgroundDisabled"] = Brush(tealDisabled);
        dialog.Resources["AccentButtonForeground"] = Brush(Colors.White);
        dialog.Resources["AccentButtonForegroundPointerOver"] = Brush(Colors.White);
        dialog.Resources["AccentButtonForegroundPressed"] = Brush(Colors.White);
        dialog.Resources["AccentButtonForegroundDisabled"] = Brush(Color.FromArgb(190, 255, 255, 255));
        dialog.Resources["AccentButtonBorderBrush"] = Brush(Colors.Transparent);
        dialog.Resources["AccentButtonBorderBrushPointerOver"] = Brush(Colors.Transparent);
        dialog.Resources["AccentButtonBorderBrushPressed"] = Brush(Colors.Transparent);
        dialog.Resources["SystemControlHighlightAccentBrush"] = Brush(teal);
        dialog.Resources["SystemControlBackgroundAccentBrush"] = Brush(teal);
        dialog.Resources["ContentDialogTopOverlay"] = Brush(Colors.Transparent);

        var tealLight = Color.FromArgb(255, 0, 152, 138);
        var trackOff = Color.FromArgb(90, 128, 140, 148);

        // FluentInk Teal overrides for Slider (replaces Windows system purple)
        dialog.Resources["SliderThumbBackground"] = Brush(teal);
        dialog.Resources["SliderThumbBackgroundPointerOver"] = Brush(tealHover);
        dialog.Resources["SliderThumbBackgroundPressed"] = Brush(tealPressed);
        dialog.Resources["SliderThumbBackgroundDisabled"] = Brush(tealDisabled);
        dialog.Resources["SliderTrackValueFill"] = Brush(teal);
        dialog.Resources["SliderTrackValueFillPointerOver"] = Brush(tealHover);
        dialog.Resources["SliderTrackValueFillPressed"] = Brush(tealPressed);
        dialog.Resources["SliderTrackValueFillDisabled"] = Brush(tealDisabled);
        dialog.Resources["SliderTrackFill"] = Brush(trackOff);

        // FluentInk Teal overrides for ToggleSwitch (replaces Windows system purple)
        dialog.Resources["ToggleSwitchFillOn"] = Brush(teal);
        dialog.Resources["ToggleSwitchFillOnPointerOver"] = Brush(tealHover);
        dialog.Resources["ToggleSwitchFillOnPressed"] = Brush(tealPressed);
        dialog.Resources["ToggleSwitchFillOnDisabled"] = Brush(tealDisabled);
        dialog.Resources["ToggleSwitchStrokeOn"] = Brush(teal);
        dialog.Resources["ToggleSwitchStrokeOnPointerOver"] = Brush(tealHover);
        dialog.Resources["ToggleSwitchStrokeOnPressed"] = Brush(tealPressed);
        dialog.Resources["ToggleSwitchStrokeOnDisabled"] = Brush(tealDisabled);
        dialog.Resources["ToggleSwitchKnobFillOn"] = Brush(Colors.White);
        dialog.Resources["ToggleSwitchKnobFillOnPointerOver"] = Brush(Colors.White);
        dialog.Resources["ToggleSwitchKnobFillOnPressed"] = Brush(Colors.White);

        // FluentInk Teal overrides for CheckBox & ProgressBar
        dialog.Resources["CheckBoxCheckBackgroundFillChecked"] = Brush(teal);
        dialog.Resources["CheckBoxCheckBackgroundFillCheckedPointerOver"] = Brush(tealHover);
        dialog.Resources["CheckBoxCheckBackgroundFillCheckedPressed"] = Brush(tealPressed);
        dialog.Resources["ProgressBarForeground"] = Brush(tealLight);

        if (!string.IsNullOrEmpty(dialog.PrimaryButtonText))
        {
            dialog.Opened += (_, _) =>
            {
                if (FindDialogElement<Button>(dialog, "PrimaryButton") is { } primaryBtn)
                {
                    primaryBtn.Background = Brush(teal);
                    primaryBtn.Foreground = Brush(Colors.White);
                    primaryBtn.BorderBrush = Brush(Colors.Transparent);
                    primaryBtn.Resources["ButtonBackground"] = Brush(teal);
                    primaryBtn.Resources["ButtonBackgroundPointerOver"] = Brush(tealHover);
                    primaryBtn.Resources["ButtonBackgroundPressed"] = Brush(tealPressed);
                    primaryBtn.Resources["ButtonBackgroundDisabled"] = Brush(tealDisabled);
                    primaryBtn.Resources["ButtonForeground"] = Brush(Colors.White);
                    primaryBtn.Resources["ButtonForegroundPointerOver"] = Brush(Colors.White);
                    primaryBtn.Resources["ButtonForegroundPressed"] = Brush(Colors.White);
                    primaryBtn.Resources["AccentButtonBackground"] = Brush(teal);
                    primaryBtn.Resources["AccentButtonBackgroundPointerOver"] = Brush(tealHover);
                    primaryBtn.Resources["AccentButtonBackgroundPressed"] = Brush(tealPressed);
                    primaryBtn.Resources["AccentButtonForeground"] = Brush(Colors.White);
                    primaryBtn.Resources["AccentButtonForegroundPointerOver"] = Brush(Colors.White);
                    primaryBtn.Resources["AccentButtonForegroundPressed"] = Brush(Colors.White);
                }
            };
        }
    }

    private static T? FindDialogElement<T>(DependencyObject root, string name) where T : FrameworkElement
    {
        if (root is T match && match.Name == name)
            return match;
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var found = FindDialogElement<T>(VisualTreeHelper.GetChild(root, i), name);
            if (found != null)
                return found;
        }
        return null;
    }

    private Button IconTextButton(string label, string glyph, Action action) =>
        IconTextButton(label, glyph, action, accent: false);

    private Button IconTextButton(string label, string glyph, Action action, bool accent)
    {
        var teal = Color.FromArgb(255, 0, 115, 104);
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 7,
            VerticalAlignment = VerticalAlignment.Center,
        };
        row.Children.Add(new FontIcon
        {
            Glyph = glyph,
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 14,
            Foreground = accent ? Brush(Colors.White) : _theme.TextPrimary,
            VerticalAlignment = VerticalAlignment.Center,
        });
        row.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 12.5,
            FontWeight = accent ? FontWeights.SemiBold : FontWeights.Normal,
            Foreground = accent ? Brush(Colors.White) : _theme.TextPrimary,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        var btn = new Button
        {
            Content = row,
            Padding = new Thickness(12, 6, 12, 6),
            MinHeight = 34,
            CornerRadius = new CornerRadius(8),
            Background = accent
                ? Brush(teal)
                : Brush(Color.FromArgb(_theme.IsDark ? (byte)36 : (byte)16, 128, 140, 148)),
            BorderBrush = accent ? Brush(Colors.Transparent) : _theme.DockBorder,
            BorderThickness = new Thickness(accent ? 0 : 1),
            HorizontalContentAlignment = HorizontalAlignment.Left,
        };
        AutomationProperties.SetName(btn, label);
        ToolTipService.SetToolTip(btn, label);
        btn.Click += (_, _) => action();
        return btn;
    }

    private Border DialogSectionCard(UIElement child, Color? tintAccent = null)
    {
        bool dark = _theme.IsDark;
        Color bg = tintAccent is { } accent
            ? Color.FromArgb(dark ? (byte)42 : (byte)18, accent.R, accent.G, accent.B)
            : Color.FromArgb(dark ? (byte)22 : (byte)12, 128, 140, 148);
        Color border = tintAccent is { } a
            ? Color.FromArgb(dark ? (byte)110 : (byte)75, a.R, a.G, a.B)
            : Color.FromArgb(dark ? (byte)55 : (byte)45, 128, 140, 148);
        return new Border
        {
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 10, 12, 10),
            Background = Brush(bg),
            BorderBrush = Brush(border),
            BorderThickness = new Thickness(1),
            Child = child,
        };
    }

    private ContentDialog FeatureDialog(
        string title,
        string? subtitle,
        string glyph,
        Color accent,
        UIElement body,
        string primary = "",
        string secondary = "",
        string close = "",
        ContentDialogButton defaultButton = ContentDialogButton.Primary,
        double minWidth = 380,
        bool useBrandLogo = false,
        double maxHeight = 460
    )
    {
        var contentHost = new Grid { HorizontalAlignment = HorizontalAlignment.Stretch };
        contentHost.Children.Add(body);
        var dialog = new ContentDialog
        {
            XamlRoot = View.XamlRoot,
            RequestedTheme = _theme.XamlTheme,
            CornerRadius = new CornerRadius(16),
            Title = BuildDialogHeader(title, subtitle, glyph, accent, useBrandLogo),
            Content = WrapDialogContentWithDivider(contentHost, minWidth, maxHeight),
            PrimaryButtonText = primary,
            SecondaryButtonText = secondary,
            CloseButtonText = close,
            PrimaryButtonStyle = NoticeButtonStyle(true),
            SecondaryButtonStyle = NoticeButtonStyle(false),
            CloseButtonStyle = NoticeButtonStyle(false),
            DefaultButton = defaultButton,
        };
        StyleDialogColors(dialog);
        AutomationProperties.SetName(dialog, title);
        return dialog;
    }

    private ContentDialog Notice(
        string title,
        string message,
        NoticeTone tone,
        string? close = null,
        string primary = "",
        string secondary = "",
        string? subtitle = null
    )
    {
        var (glyph, accent) = ToneVisual(tone);
        var body = new TextBlock
        {
            Text = message,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 13.5,
            LineHeight = 20,
        };
        var content = new StackPanel { Spacing = 12, HorizontalAlignment = HorizontalAlignment.Stretch };
        content.Children.Add(DialogSectionCard(body, tone == NoticeTone.Info ? null : accent));
        var dialog = new ContentDialog
        {
            XamlRoot = View.XamlRoot,
            RequestedTheme = _theme.XamlTheme,
            CornerRadius = new CornerRadius(16),
            Title = BuildDialogHeader(title, subtitle, glyph, accent, useBrandLogo: tone == NoticeTone.Brand),
            Content = WrapDialogContentWithDivider(content, 360, 360),
            PrimaryButtonText = primary,
            SecondaryButtonText = secondary,
            CloseButtonText = close ?? Loc.T("Common.Close"),
            PrimaryButtonStyle = NoticeButtonStyle(true),
            SecondaryButtonStyle = NoticeButtonStyle(false),
            CloseButtonStyle = NoticeButtonStyle(false),
            DefaultButton = string.IsNullOrEmpty(primary) ? ContentDialogButton.Close : ContentDialogButton.Primary,
        };
        StyleDialogColors(dialog);
        AutomationProperties.SetName(dialog, title);
        return dialog;
    }

    private Style NoticeButtonStyle(bool primary)
    {
        var style = new Style(typeof(Button));
        style.Setters.Add(new Setter(Control.CornerRadiusProperty, new CornerRadius(8)));
        style.Setters.Add(new Setter(FrameworkElement.MinHeightProperty, 36d));
        style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(14, 6, 14, 6)));
        if (primary)
        {
            style.Setters.Add(new Setter(Control.BackgroundProperty, Brush(Color.FromArgb(255, 0, 115, 104))));
            style.Setters.Add(new Setter(Control.ForegroundProperty, Brush(Colors.White)));
        }
        return style;
    }

    private async Task<ContentDialogResult> ShowNotice(ContentDialog dialog)
    {
        _activeNotice = dialog;
        try { return await dialog.ShowAsync(); }
        finally { _activeNotice = null; }
    }

    private async Task<ContentDialogResult> ShowTrackedDialogAsync(ContentDialog dialog)
    {
        _activeModalDialog = dialog;
        try { return await dialog.ShowAsync(); }
        finally { if (_activeModalDialog == dialog) _activeModalDialog = null; }
    }

    private Task<ContentDialogResult> ShowError(Exception ex, string? context = null)
    {
        var friendly = ErrorDiagnostics.Classify(ex, context, writeLog: true);
        if (View.XamlRoot == null)
        {
            if (Environment.GetEnvironmentVariable("FLUENTINK_DATA_DIR") == null)
                CrashWindow.ShowDialog(friendly, canContinue: true, _window);
            return Task.FromResult(ContentDialogResult.None);
        }

        var errorAccent = Color.FromArgb(255, 204, 74, 65);
        var tipAccent = Color.FromArgb(255, 0, 134, 120);

        var summaryBlock = new TextBlock
        {
            Text = friendly.Summary,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 13.5,
            LineHeight = 20,
        };
        var tipBlock = new TextBlock
        {
            Text = "💡 " + friendly.Suggestion,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12.5,
            Foreground = _theme.TextPrimary,
        };

        var techBox = new TextBox
        {
            Text = friendly.TechnicalDetails,
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 11.5,
            MaxHeight = 160,
        };
        ScrollViewer.SetVerticalScrollBarVisibility(techBox, ScrollBarVisibility.Auto);

        var detailsPanel = new StackPanel { Spacing = 8, Visibility = Visibility.Collapsed };
        detailsPanel.Children.Add(techBox);
        if (!string.IsNullOrEmpty(friendly.LogPath))
        {
            var logRow = new StackPanel { Spacing = 4 };
            logRow.Children.Add(new TextBlock
            {
                Text = Loc.F("Err.LogSaved", friendly.LogPath),
                FontSize = 11,
                Foreground = _theme.TextSecondary,
                TextWrapping = TextWrapping.Wrap,
            });
            var openLogsBtn = IconTextButton(Loc.T("Err.OpenLogs"), "\uE8B7", ErrorDiagnostics.OpenLogsFolder);
            openLogsBtn.Padding = new Thickness(10, 4, 10, 4);
            openLogsBtn.MinHeight = 30;
            logRow.Children.Add(openLogsBtn);
            detailsPanel.Children.Add(logRow);
        }

        var toggleDetails = Button(Loc.T("Err.ShowDetails"), null, () => { });
        toggleDetails.Padding = new Thickness(10, 4, 10, 4);
        toggleDetails.MinHeight = 30;
        toggleDetails.Click += (_, _) =>
        {
            bool open = detailsPanel.Visibility == Visibility.Visible;
            detailsPanel.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
            toggleDetails.Content = Loc.T(open ? "Err.ShowDetails" : "Err.HideDetails");
        };

        var stack = new StackPanel { Spacing = 10, MinWidth = 380 };
        stack.Children.Add(DialogSectionCard(summaryBlock, errorAccent));
        stack.Children.Add(DialogSectionCard(tipBlock, tipAccent));
        stack.Children.Add(toggleDetails);
        stack.Children.Add(detailsPanel);

        var dialog = new ContentDialog
        {
            XamlRoot = View.XamlRoot,
            RequestedTheme = _theme.XamlTheme,
            CornerRadius = new CornerRadius(16),
            Title = BuildDialogHeader(
                friendly.Title,
                Loc.T("Err.Title"),
                "\uE783",
                errorAccent,
                useBrandLogo: false,
                badgeTag: friendly.Code
            ),
            Content = WrapDialogContentWithDivider(stack, 380, 420),
            SecondaryButtonText = Loc.T("Err.CopyReport"),
            CloseButtonText = Loc.T("Common.Close"),
            PrimaryButtonStyle = NoticeButtonStyle(true),
            SecondaryButtonStyle = NoticeButtonStyle(false),
            CloseButtonStyle = NoticeButtonStyle(false),
            DefaultButton = ContentDialogButton.Close,
        };
        StyleDialogColors(dialog);
        dialog.SecondaryButtonClick += (_, e) =>
        {
            e.Cancel = true;
            try
            {
                System.Windows.Clipboard.SetText(ErrorDiagnostics.FormatReport(friendly));
                ShowToast(Loc.T("Err.CopiedReport"), NoticeTone.Success);
            }
            catch { }
        };
        AutomationProperties.SetName(dialog, friendly.Title);
        return ShowNotice(dialog);
    }
}
