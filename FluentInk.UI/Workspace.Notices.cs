using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace FluentInk.UI;

internal sealed partial class Workspace
{
    private enum NoticeTone { Info, Warning, Success, Error, Premium }
    private ContentDialog? _activeNotice;

    private ContentDialog Notice(string title, string message, NoticeTone tone,
        string close = "Đóng", string primary = "", string secondary = "")
    {
        bool dark = _paper == Paper.Oled;
        var (glyph, accent) = tone switch
        {
            NoticeTone.Warning => ("\uE7BA", Color.FromArgb(255, 179, 100, 25)),
            NoticeTone.Success => ("\uE73E", Color.FromArgb(255, 34, 149, 89)),
            NoticeTone.Error => ("\uE783", Color.FromArgb(255, 204, 74, 65)),
            NoticeTone.Premium => ("\uE735", Color.FromArgb(255, 110, 80, 182)),
            _ => ("\uE946", Color.FromArgb(255, 0, 134, 120)),
        };
        var icon = new FontIcon
        {
            Glyph = glyph,
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 20,
            Foreground = Brush(dark ? Colors.White : accent),
        };
        var badge = new Border
        {
            Width = 42, Height = 42, CornerRadius = new CornerRadius(11),
            Background = Brush(Color.FromArgb(dark ? (byte)170 : (byte)28, accent.R, accent.G, accent.B)),
            Child = icon,
        };
        var heading = new TextBlock
        {
            Text = title, FontSize = 20, FontWeight = Windows.UI.Text.FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap,
        };
        var header = new Grid { ColumnSpacing = 12 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(heading, 1);
        header.Children.Add(badge);
        header.Children.Add(heading);
        var body = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, FontSize = 14 };
        var content = new StackPanel { Spacing = 14 };
        content.Children.Add(body);
        Windows.UI.Xaml.Automation.AutomationProperties.SetName(heading, title);
        var dialog = new ContentDialog
        {
            XamlRoot = View.XamlRoot,
            RequestedTheme = dark ? ElementTheme.Dark : ElementTheme.Light,
            CornerRadius = new CornerRadius(16),
            Title = header,
            Content = new ScrollViewer { Content = content, MaxHeight = 330 },
            PrimaryButtonText = primary,
            SecondaryButtonText = secondary,
            CloseButtonText = close,
            PrimaryButtonStyle = NoticeButtonStyle(true),
            SecondaryButtonStyle = NoticeButtonStyle(false),
            CloseButtonStyle = NoticeButtonStyle(false),
            DefaultButton = ContentDialogButton.Close,
        };
        Windows.UI.Xaml.Automation.AutomationProperties.SetName(dialog, title);
        return dialog;
    }

    private static Style NoticeButtonStyle(bool primary)
    {
        var style = new Style(typeof(Button));
        style.Setters.Add(new Setter(Control.CornerRadiusProperty, new CornerRadius(7)));
        style.Setters.Add(new Setter(FrameworkElement.MinHeightProperty, 36d));
        if (primary)
        {
            style.Setters.Add(new Setter(Control.BackgroundProperty, Brush(Color.FromArgb(255, 0, 105, 95))));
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

    private Task<ContentDialogResult> ShowError(Exception ex)
    {
        if (View.XamlRoot != null)
            return ShowNotice(Notice("FluentInk gặp lỗi", ex.Message, NoticeTone.Error));
        System.Windows.MessageBox.Show(_window, ex.Message, "FluentInk",
            System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
        return Task.FromResult(ContentDialogResult.None);
    }
}
