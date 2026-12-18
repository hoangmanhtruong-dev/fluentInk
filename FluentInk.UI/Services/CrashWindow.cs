using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FluentInk.UI.Services;

internal static class CrashWindow
{
    public static bool ShowDialog(FriendlyError error, bool canContinue, Window? owner = null)
    {
        bool dark = ThemePalette.IsSystemDarkMode();
        var bg = Solid(dark ? Color.FromRgb(26, 30, 34) : Color.FromRgb(249, 250, 251));
        var cardBg = Solid(dark ? Color.FromRgb(36, 41, 46) : Color.FromRgb(255, 255, 255));
        var tipBg = Solid(dark ? Color.FromRgb(32, 54, 53) : Color.FromRgb(234, 246, 244));
        var borderBrush = Solid(dark ? Color.FromRgb(64, 72, 80) : Color.FromRgb(212, 220, 224));
        var textPrimary = Solid(dark ? Color.FromRgb(242, 245, 248) : Color.FromRgb(24, 32, 36));
        var textSecondary = Solid(dark ? Color.FromRgb(176, 186, 194) : Color.FromRgb(88, 102, 110));
        var roseAccent = Solid(Color.FromRgb(204, 74, 65));
        var roseTint = Solid(dark ? Color.FromArgb(90, 204, 74, 65) : Color.FromArgb(26, 204, 74, 65));
        var tealAccent = Solid(Color.FromRgb(0, 121, 112));

        bool continueApp = false;
        var win = new Window
        {
            Title = "FluentInk · " + error.Code,
            Width = 560,
            SizeToContent = SizeToContent.Height,
            MaxHeight = 680,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
            Background = bg,
            Owner = owner,
        };
        try
        {
            win.Icon = BitmapFrame.Create(new Uri("pack://application:,,,/Assets/AppIcon.ico"));
        }
        catch { }

        var root = new StackPanel { Margin = new Thickness(22) };

        // Header badge + title
        var header = new Grid { Margin = new Thickness(0, 0, 0, 14) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var badge = new Border
        {
            Width = 44,
            Height = 44,
            CornerRadius = new CornerRadius(12),
            Background = roseTint,
            BorderBrush = roseAccent,
            BorderThickness = new Thickness(1),
            Child = new TextBlock
            {
                Text = "!",
                FontSize = 22,
                FontWeight = FontWeights.Bold,
                Foreground = roseAccent,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };

        var titleStack = new StackPanel { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        titleStack.Children.Add(new TextBlock
        {
            Text = error.Title,
            FontSize = 18,
            FontWeight = FontWeights.SemiBold,
            Foreground = textPrimary,
            TextWrapping = TextWrapping.Wrap,
        });
        titleStack.Children.Add(new TextBlock
        {
            Text = $"{Loc.T("Err.CrashSubtitle")} · [{error.Code}]",
            FontSize = 12,
            Foreground = textSecondary,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 0),
        });
        Grid.SetColumn(titleStack, 1);
        header.Children.Add(badge);
        header.Children.Add(titleStack);
        root.Children.Add(header);

        // Summary box
        root.Children.Add(new Border
        {
            Background = cardBg,
            BorderBrush = borderBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14, 10, 14, 10),
            Margin = new Thickness(0, 0, 0, 10),
            Child = new TextBlock
            {
                Text = error.Summary,
                FontSize = 13.5,
                Foreground = textPrimary,
                TextWrapping = TextWrapping.Wrap,
            },
        });

        // Suggestion tip
        root.Children.Add(new Border
        {
            Background = tipBg,
            BorderBrush = tealAccent,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 9, 12, 9),
            Margin = new Thickness(0, 0, 0, 10),
            Child = new TextBlock
            {
                Text = "💡 " + error.Suggestion,
                FontSize = 12.5,
                Foreground = textPrimary,
                TextWrapping = TextWrapping.Wrap,
            },
        });

        // Expandable technical details
        var techBox = new TextBox
        {
            Text = error.TechnicalDetails,
            IsReadOnly = true,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 11.5,
            MaxHeight = 160,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Background = cardBg,
            Foreground = textSecondary,
            BorderBrush = borderBrush,
            Padding = new Thickness(8),
        };
        var expander = new Expander
        {
            Header = Loc.T("Err.ShowDetails"),
            Foreground = textSecondary,
            Margin = new Thickness(0, 0, 0, 14),
            Content = techBox,
        };
        root.Children.Add(expander);

        // Action buttons
        var actions = new Grid();
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var leftBtns = new StackPanel { Orientation = Orientation.Horizontal };
        var copyBtn = MakeButton(Loc.T("Err.CopyReport"), cardBg, textPrimary, borderBrush);
        copyBtn.Margin = new Thickness(0, 0, 8, 0);
        copyBtn.Click += (_, _) =>
        {
            try
            {
                Clipboard.SetText(ErrorDiagnostics.FormatReport(error));
                copyBtn.Content = Loc.T("Err.CopiedReport");
            }
            catch { }
        };
        leftBtns.Children.Add(copyBtn);

        if (!string.IsNullOrEmpty(error.LogPath))
        {
            var logBtn = MakeButton(Loc.T("Err.OpenLogs"), cardBg, textPrimary, borderBrush);
            logBtn.Click += (_, _) => ErrorDiagnostics.OpenLogsFolder();
            leftBtns.Children.Add(logBtn);
        }

        var rightBtns = new StackPanel { Orientation = Orientation.Horizontal };
        if (canContinue)
        {
            var contBtn = MakeButton(Loc.T("Err.ContinueApp"), tealAccent, Brushes.White, tealAccent);
            contBtn.Margin = new Thickness(0, 0, 8, 0);
            contBtn.Click += (_, _) => { continueApp = true; win.Close(); };
            rightBtns.Children.Add(contBtn);
        }
        var exitBtn = MakeButton(Loc.T("Err.ExitApp"), cardBg, roseAccent, borderBrush);
        exitBtn.Click += (_, _) => { continueApp = false; win.Close(); };
        rightBtns.Children.Add(exitBtn);

        Grid.SetColumn(rightBtns, 1);
        actions.Children.Add(leftBtns);
        actions.Children.Add(rightBtns);
        root.Children.Add(actions);

        win.Content = root;
        win.ShowDialog();
        return continueApp;
    }

    private static Button MakeButton(string text, Brush bg, Brush fg, Brush border) =>
        new()
        {
            Content = text,
            Background = bg,
            Foreground = fg,
            BorderBrush = border,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12, 6, 12, 6),
            Cursor = System.Windows.Input.Cursors.Hand,
        };

    private static SolidColorBrush Solid(Color color)
    {
        var b = new SolidColorBrush(color);
        b.Freeze();
        return b;
    }
}
