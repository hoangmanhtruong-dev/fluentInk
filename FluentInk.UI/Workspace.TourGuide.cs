using FluentInk.UI.Services;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.Text;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using WShapes = Windows.UI.Xaml.Shapes;

namespace FluentInk.UI;

internal sealed partial class Workspace
{
    private sealed record TourStepSpec(
        string TitleKey,
        string BodyKey,
        string KeysKey,
        string Glyph,
        Func<Rect?> TargetRect
    );

    private Grid? _tourOverlay;
    private Canvas? _tourCanvas;
    private WShapes.Path? _tourScrim;
    private RectangleGeometry? _tourFullRect, _tourCutoutRect;
    private Border? _tourHalo, _tourRing, _tourCard;
    private TextBlock? _tourStepBadge, _tourTitle, _tourBody, _tourKeysText;
    private FontIcon? _tourIcon;
    private StackPanel? _tourDots;
    private Button? _tourBackBtn, _tourNextBtn;
    private int _tourStep;

    private TourStepSpec[] TourSteps() =>
    [
        new(
            "Tour.S1Title",
            "Tour.S1Body",
            "Tour.S1Keys",
            "\uEDFB",
            () => UnionRect(
                _tools.TryGetValue(Tool.Pen, out var pen) ? pen : null,
                _tools.TryGetValue(Tool.Fountain, out var ftn) ? ftn : null,
                _tools.TryGetValue(Tool.Marker, out var mrk) ? mrk : null,
                _tools.TryGetValue(Tool.Eraser, out var ers) ? ers : null,
                _tools.TryGetValue(Tool.SegmentEraser, out var seg) ? seg : null,
                _tools.TryGetValue(Tool.Lasso, out var las) ? las : null,
                _quickColorButtons[0],
                _quickColorButtons[1],
                _quickColorButtons[2],
                _quickColorButtons[3],
                _quickColorButtons[4]
            )
        ),
        new("Tour.S2Title", "Tour.S2Body", "Tour.S2Keys", "\uE710", () => ElementRect(_insertButton)),
        new(
            "Tour.S3Title",
            "Tour.S3Body",
            "Tour.S3Keys",
            "\uE809",
            () => ElementRect(_paperPicker) ?? ElementRect(_rightSidebarDock)
        ),
        new(
            "Tour.S4Title",
            "Tour.S4Body",
            "Tour.S4Keys",
            "\uECC6",
            () => ElementRect(_rightSidebarDock)
        ),
        new("Tour.S5Title", "Tour.S5Body", "Tour.S5Keys", "\uE8B7", () => ElementRect(_fileButton)),
        new("Tour.S6Title", "Tour.S6Body", "Tour.S6Keys", "\uE70E", () => ElementRect(_focusCollapseButton) ?? ElementRect(_page)),
    ];

    private void StartTour(int step = 0)
    {
        if (Presenting)
            return;
        CloseOnboarding(persist: true, startTour: false);
        CloseLeftFileDrawer();
        DismissQuickStart(persist: true);
        if (_toolbarCollapsed)
        {
            _toolbarCollapsed = false;
            UpdateToolbarLayout(_field.ActualWidth);
        }

        _tourStep = Math.Clamp(step, 0, 5);
        if (_tourOverlay != null)
            View.Children.Remove(_tourOverlay);

        _tourFullRect = new RectangleGeometry();
        _tourCutoutRect = new RectangleGeometry();
        var group = new GeometryGroup { FillRule = FillRule.EvenOdd };
        group.Children.Add(_tourFullRect);
        group.Children.Add(_tourCutoutRect);

        _tourScrim = new WShapes.Path
        {
            Data = group,
            Fill = Brush(Color.FromArgb(164, 8, 13, 17)),
            IsHitTestVisible = true,
        };

        _tourHalo = new Border
        {
            CornerRadius = new CornerRadius(14),
            BorderBrush = Brush(Color.FromArgb(90, 45, 212, 191)),
            BorderThickness = new Thickness(5),
            IsHitTestVisible = false,
        };
        _tourRing = new Border
        {
            CornerRadius = new CornerRadius(10),
            BorderBrush = Brush(Color.FromArgb(255, 45, 212, 191)),
            BorderThickness = new Thickness(2.5),
            IsHitTestVisible = false,
        };

        _tourCard = BuildTourCallout();
        _tourCanvas = new Canvas { RequestedTheme = _theme.XamlTheme };
        _tourCanvas.Children.Add(_tourScrim);
        _tourCanvas.Children.Add(_tourHalo);
        _tourCanvas.Children.Add(_tourRing);
        _tourCanvas.Children.Add(_tourCard);

        _tourOverlay = new Grid { RequestedTheme = _theme.XamlTheme };
        Canvas.SetZIndex(_tourOverlay, 24);
        _tourOverlay.Children.Add(_tourCanvas);
        View.Children.Add(_tourOverlay);

        UpdateWritingInput();
        PositionTourStep();
    }

    private Border BuildTourCallout()
    {
        _tourStepBadge = new TextBlock
        {
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = _theme.AccentBrush,
        };
        var badgePill = new Border
        {
            Background = _theme.ActiveChip,
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 3, 8, 3),
            VerticalAlignment = VerticalAlignment.Center,
            Child = _tourStepBadge,
        };

        _tourIcon = new FontIcon
        {
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 15,
            Foreground = _theme.AccentBrush,
            Margin = new Thickness(8, 0, 0, 0),
        };
        var closeBtn = Button(Loc.T("Tour.Skip"), "\uE8BB", () => CloseTour(persist: true));
        closeBtn.Padding = new Thickness(6, 2, 6, 2);
        closeBtn.MinHeight = 26;

        var topRow = new Grid();
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _tourIcon.HorizontalAlignment = HorizontalAlignment.Left;
        Grid.SetColumn(_tourIcon, 1);
        Grid.SetColumn(closeBtn, 2);
        topRow.Children.Add(badgePill);
        topRow.Children.Add(_tourIcon);
        topRow.Children.Add(closeBtn);

        _tourTitle = new TextBlock
        {
            FontSize = 16,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
        };
        _tourBody = new TextBlock
        {
            FontSize = 13,
            Foreground = _theme.TextSecondary,
            TextWrapping = TextWrapping.Wrap,
        };
        _tourKeysText = new TextBlock
        {
            FontFamily = new FontFamily("Consolas"),
            FontSize = 11.5,
            TextWrapping = TextWrapping.Wrap,
        };
        var keysChip = new Border
        {
            CornerRadius = new CornerRadius(8),
            Background = _theme.ActiveChip,
            BorderBrush = _theme.DockBorder,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 6, 10, 6),
            Child = _tourKeysText,
        };

        _tourDots = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 5,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _tourBackBtn = Button(Loc.T("Tour.Back"), null, () =>
        {
            if (_tourStep > 0)
            {
                _tourStep--;
                PositionTourStep();
            }
        });
        _tourNextBtn = new Button
        {
            Background = _theme.AccentBrush,
            Foreground = Brush(Colors.White),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14, 6, 14, 6),
            FontWeight = FontWeights.SemiBold,
        };
        _tourNextBtn.Click += (_, _) =>
        {
            if (_tourStep < 5)
            {
                _tourStep++;
                PositionTourStep();
            }
            else
                CloseTour(persist: true);
        };

        var footer = new Grid { Margin = new Thickness(0, 4, 0, 0) };
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footer.Children.Add(_tourDots);
        var navRow = Row();
        navRow.Spacing = 6;
        navRow.Children.Add(_tourBackBtn);
        navRow.Children.Add(_tourNextBtn);
        Grid.SetColumn(navRow, 2);
        footer.Children.Add(navRow);

        var stack = new StackPanel { Spacing = 10 };
        stack.Children.Add(topRow);
        stack.Children.Add(_tourTitle);
        stack.Children.Add(_tourBody);
        stack.Children.Add(keysChip);
        stack.Children.Add(footer);

        return new Border
        {
            Width = 356,
            MaxWidth = 356,
            Padding = new Thickness(18, 15, 18, 15),
            CornerRadius = new CornerRadius(16),
            Background = _theme.DockBackground,
            BorderBrush = _theme.DockBorder,
            BorderThickness = new Thickness(1),
            RequestedTheme = _theme.XamlTheme,
            Child = stack,
        };
    }

    private void PositionTourStep()
    {
        if (_tourOverlay == null || _tourCard == null || _tourFullRect == null || _tourCutoutRect == null)
            return;

        double viewW = Math.Max(360, View.ActualWidth);
        double viewH = Math.Max(360, View.ActualHeight);
        _tourFullRect.Rect = new Rect(0, 0, viewW, viewH);

        var specs = TourSteps();
        var spec = specs[_tourStep];

        _tourStepBadge!.Text = Loc.F("Tour.StepFormat", _tourStep + 1, specs.Length);
        _tourIcon!.Glyph = spec.Glyph;
        _tourTitle!.Text = Loc.T(spec.TitleKey);
        _tourBody!.Text = Loc.T(spec.BodyKey);
        _tourKeysText!.Text = Loc.T(spec.KeysKey);
        _tourBackBtn!.IsEnabled = _tourStep > 0;
        _tourNextBtn!.Content = _tourStep == specs.Length - 1 ? Loc.T("Tour.Finish") : Loc.T("Tour.Next");

        _tourDots!.Children.Clear();
        for (int i = 0; i < specs.Length; i++)
        {
            bool active = i == _tourStep;
            _tourDots.Children.Add(new Border
            {
                Width = active ? 18 : 6,
                Height = 6,
                CornerRadius = new CornerRadius(3),
                Background = active ? _theme.AccentBrush : _theme.DockBorder,
            });
        }

        _tourCard.Measure(new Size(356, 500));
        double cardW = _tourCard.DesiredSize.Width > 0 ? _tourCard.DesiredSize.Width : 356;
        double cardH = _tourCard.DesiredSize.Height > 0 ? _tourCard.DesiredSize.Height : 230;

        if (spec.TargetRect() is { } target)
        {
            var pad = new Rect(
                Math.Max(2, target.X - 6),
                Math.Max(2, target.Y - 6),
                Math.Min(viewW - 4, target.Width + 12),
                Math.Min(viewH - 4, target.Height + 12)
            );
            _tourCutoutRect.Rect = pad;

            _tourRing!.Visibility = _tourHalo!.Visibility = Visibility.Visible;
            _tourRing.Width = pad.Width;
            _tourRing.Height = pad.Height;
            Canvas.SetLeft(_tourRing, pad.X);
            Canvas.SetTop(_tourRing, pad.Y);

            _tourHalo.Width = pad.Width + 8;
            _tourHalo.Height = pad.Height + 8;
            Canvas.SetLeft(_tourHalo, pad.X - 4);
            Canvas.SetTop(_tourHalo, pad.Y - 4);

            double cardX = Math.Clamp(pad.X + pad.Width / 2 - cardW / 2, 16, Math.Max(16, viewW - cardW - 16));
            double cardY = pad.Bottom + 16 + cardH <= viewH - 16
                ? pad.Bottom + 16
                : (pad.Top - 16 - cardH >= 16 ? pad.Top - 16 - cardH : (viewH - cardH) / 2);
            Canvas.SetLeft(_tourCard, cardX);
            Canvas.SetTop(_tourCard, cardY);
        }
        else
        {
            _tourCutoutRect.Rect = new Rect(0, 0, 0, 0);
            _tourRing!.Visibility = _tourHalo!.Visibility = Visibility.Collapsed;
            Canvas.SetLeft(_tourCard, Math.Max(16, (viewW - cardW) / 2));
            Canvas.SetTop(_tourCard, Math.Max(16, (viewH - cardH) / 2));
        }
    }

    private Rect? ElementRect(FrameworkElement? element)
    {
        if (element == null || element.Visibility != Visibility.Visible || element.ActualWidth <= 0 || element.ActualHeight <= 0)
            return null;
        try
        {
            var pt = element.TransformToVisual(View).TransformPoint(new Point(0, 0));
            return new Rect(pt.X, pt.Y, element.ActualWidth, element.ActualHeight);
        }
        catch
        {
            return null;
        }
    }

    private Rect? UnionRect(params FrameworkElement?[] elements)
    {
        var rect = Rect.Empty;
        foreach (var el in elements)
            if (ElementRect(el) is { } sub)
                rect.Union(sub);
        return rect.IsEmpty ? null : rect;
    }

    private void CloseTour(bool persist = true)
    {
        if (_tourOverlay != null)
        {
            View.Children.Remove(_tourOverlay);
            _tourOverlay = null;
            _tourCanvas = null;
            _tourScrim = null;
            _tourFullRect = _tourCutoutRect = null;
            _tourHalo = _tourRing = _tourCard = null;
            UpdateWritingInput();
        }
        if (persist && _settings != null)
            _settings.Update(s => s with { SeenTour = true, SeenOnboarding = true, SeenQuickStart = true });
    }
}
