using FluentInk.Core;
using FluentInk.UI.Services;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace FluentInk.UI;

internal sealed partial class Workspace
{
    private Border? _quickStartCard;

    private void MaybeShowQuickStart()
    {
        // Keep initial chalkboard unobstructed on startup; card remains accessible via Onboarding/Menu if ever needed.
    }

    private void ShowQuickStartCard()
    {
        if (_quickStartCard != null)
        {
            _quickStartCard.RequestedTheme = _theme.XamlTheme;
            _quickStartCard.Visibility = Visibility.Visible;
            return;
        }

        var titleRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
        };
        titleRow.Children.Add(BrandLogo.Create(26));
        titleRow.Children.Add(new TextBlock
        {
            Text = Loc.T("QuickStart.Title"),
            FontSize = 14,
            FontWeight = Windows.UI.Text.FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
        });
        var closeBtn = Button(Loc.T("Common.Close"), "\uE8BB", () => DismissQuickStart());
        closeBtn.Padding = new Thickness(6, 2, 6, 2);
        closeBtn.MinHeight = 26;

        var header = new Grid();
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(closeBtn, 1);
        header.Children.Add(titleRow);
        header.Children.Add(closeBtn);

        var actions = Row();
        actions.Spacing = 6;
        actions.Children.Add(Button(Loc.T("QuickStart.Whiteboard"), null, () =>
        {
            DismissQuickStart();
            if (!InPdf && CanEdit)
            {
                _boardColor = BoardColor.White;
                _paper = Paper.Dots;
                ApplyChromeTheme();
                Refresh();
            }
        }));
        actions.Children.Add(Button(Loc.T("QuickStart.Chalkboard"), null, () =>
        {
            DismissQuickStart();
            if (!InPdf && CanEdit)
            {
                _boardColor = BoardColor.ChalkGreen;
                _paper = Paper.SchoolGrid;
                ApplyChromeTheme();
                Refresh();
            }
        }));
        actions.Children.Add(Button(Loc.T("QuickStart.SchoolGrid"), null, () =>
        {
            DismissQuickStart();
            if (!InPdf && CanEdit)
            {
                _boardColor = BoardColor.White;
                _paper = Paper.SchoolGrid;
                ApplyChromeTheme();
                Refresh();
            }
        }));
        actions.Children.Add(Button(Loc.T("QuickStart.OpenPdf"), null, () =>
        {
            DismissQuickStart();
            OpenFile();
        }));

        var tips = new TextBlock
        {
            Text = Loc.T("QuickStart.Tips"),
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Foreground = _theme.TextSecondary,
            MaxWidth = 380,
        };

        var stack = new StackPanel { Spacing = 8, Padding = new Thickness(8, 6, 8, 6) };
        stack.Children.Add(header);
        stack.Children.Add(actions);
        stack.Children.Add(tips);

        _quickStartCard = Dock(stack, HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(12, 0, 12, 16));
        _quickStartCard.RequestedTheme = _theme.XamlTheme;
        Canvas.SetZIndex(_quickStartCard, 4);
        View.Children.Add(_quickStartCard);
    }

    private void DismissQuickStart(bool persist = true)
    {
        if (_quickStartCard != null)
            _quickStartCard.Visibility = Visibility.Collapsed;
        if (persist && _settings is { Data.SeenQuickStart: false })
            _settings.Update(s => s with { SeenQuickStart = true });
    }
}
