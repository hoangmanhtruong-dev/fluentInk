using FluentInk.Core;
using Microsoft.Win32;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Media;

namespace FluentInk.UI.Services;

internal sealed class ThemePalette
{
    public bool IsDark { get; private set; }
    public ElementTheme XamlTheme => IsDark ? ElementTheme.Dark : ElementTheme.Light;

    public SolidColorBrush DockBackground { get; } = new();
    public SolidColorBrush DockBorder { get; } = new();
    public SolidColorBrush ActiveButton { get; } = new();
    public SolidColorBrush ActiveChip { get; } = new();
    public SolidColorBrush TextPrimary { get; } = new();
    public SolidColorBrush TextSecondary { get; } = new();
    public SolidColorBrush AccentBrush { get; } = new();

    public Color BackdropColor(bool paged, BoardColor board)
    {
        if (board == BoardColor.OledBlack)
            return paged ? Color.FromArgb(255, 22, 26, 28) : Colors.Black;
        if (board == BoardColor.ChalkGreen)
            return paged ? Color.FromArgb(255, 18, 40, 29) : Color.FromArgb(255, 27, 59, 43);
        if (board == BoardColor.Cream)
            return paged ? Color.FromArgb(255, 220, 214, 200) : Color.FromArgb(255, 253, 248, 236);
        if (IsDark)
            return paged ? Color.FromArgb(255, 32, 37, 40) : Colors.White;
        return paged ? Color.FromArgb(255, 217, 222, 225) : Colors.White;
    }

    public static bool IsSystemDarkMode()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"
            );
            return key?.GetValue("AppsUseLightTheme") is int value && value == 0;
        }
        catch
        {
            return false;
        }
    }

    public void Update(string themeSetting, bool oledPaper)
    {
        bool dark = oledPaper || themeSetting switch
        {
            "Dark" => true,
            "Light" => false,
            _ => IsSystemDarkMode(),
        };
        IsDark = dark;

        if (dark)
        {
            DockBackground.Color = Color.FromArgb(244, 30, 34, 37);
            DockBorder.Color = Color.FromArgb(255, 62, 70, 74);
            ActiveButton.Color = Color.FromArgb(255, 26, 98, 90);
            ActiveChip.Color = Color.FromArgb(255, 34, 72, 68);
            TextPrimary.Color = Color.FromArgb(255, 240, 244, 246);
            TextSecondary.Color = Color.FromArgb(255, 174, 184, 190);
            AccentBrush.Color = Color.FromArgb(255, 45, 184, 168);
        }
        else
        {
            DockBackground.Color = Color.FromArgb(248, 248, 250, 250);
            DockBorder.Color = Color.FromArgb(255, 203, 212, 214);
            ActiveButton.Color = Color.FromArgb(255, 178, 220, 209);
            ActiveChip.Color = Color.FromArgb(255, 216, 236, 230);
            TextPrimary.Color = Color.FromArgb(255, 26, 34, 38);
            TextSecondary.Color = Color.FromArgb(255, 92, 106, 112);
            AccentBrush.Color = Color.FromArgb(255, 0, 121, 112);
        }
    }
}
