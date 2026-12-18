using Windows.Foundation;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Markup;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Shapes;
using XamlPath = Windows.UI.Xaml.Shapes.Path;

namespace FluentInk.UI.Services;

internal static class BrandLogo
{
    public static FrameworkElement Create(double size = 24)
    {
        var tileBg = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 1),
        };
        tileBg.GradientStops.Add(new GradientStop { Color = Color.FromArgb(255, 11, 42, 43), Offset = 0 });
        tileBg.GradientStops.Add(new GradientStop { Color = Color.FromArgb(255, 15, 68, 70), Offset = 1 });

        var nibGradient = new LinearGradientBrush
        {
            StartPoint = new Point(0.1, 1),
            EndPoint = new Point(0.95, 0),
        };
        nibGradient.GradientStops.Add(new GradientStop { Color = Color.FromArgb(255, 0, 168, 150), Offset = 0 });
        nibGradient.GradientStops.Add(new GradientStop { Color = Color.FromArgb(255, 34, 211, 238), Offset = 1 });

        var accentRibbon = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0.5),
            EndPoint = new Point(1, 0.5),
        };
        accentRibbon.GradientStops.Add(new GradientStop { Color = Color.FromArgb(255, 94, 234, 212), Offset = 0 });
        accentRibbon.GradientStops.Add(new GradientStop { Color = Color.FromArgb(255, 34, 211, 238), Offset = 1 });

        var canvas = new Canvas { Width = 24, Height = 24 };

        // Flowing "F" upper crossbar ink ribbon
        canvas.Children.Add(new XamlPath
        {
            Fill = accentRibbon,
            Data = (Geometry)XamlBindingHelper.ConvertValue(
                typeof(Geometry),
                "M 7.5,6.2 C 9.4,4.6 13.5,4.2 18.6,4.9 C 19.3,5.0 19.6,5.8 19.1,6.4 C 17.8,7.9 15.0,8.2 11.4,8.0 L 9.8,10.2 C 13.2,10.1 15.8,10.2 17.2,10.8 C 17.9,11.1 17.9,12.1 17.1,12.5 C 15.6,13.2 12.8,13.2 9.4,13.0 L 7.5,15.6 Z"
            ),
        });

        // Stylized fountain pen nib stem
        canvas.Children.Add(new XamlPath
        {
            Fill = nibGradient,
            Data = (Geometry)XamlBindingHelper.ConvertValue(
                typeof(Geometry),
                "M 5.4,19.4 L 8.2,7.2 C 8.4,6.4 9.0,5.8 9.8,5.6 L 11.2,11.2 L 7.6,19.4 Z"
            ),
        });

        // Nib slit & breather hole highlight
        canvas.Children.Add(new Ellipse
        {
            Width = 2.2,
            Height = 2.2,
            Fill = new SolidColorBrush(Color.FromArgb(245, 11, 42, 43)),
            Margin = new Thickness(6.7, 13.4, 0, 0),
        });

        return new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(Math.Max(4, size * 0.24)),
            Background = tileBg,
            BorderBrush = new SolidColorBrush(Color.FromArgb(100, 94, 234, 212)),
            BorderThickness = new Thickness(Math.Max(0.75, size * 0.035)),
            Child = new Viewbox
            {
                Stretch = Stretch.Uniform,
                Margin = new Thickness(Math.Max(1.5, size * 0.08)),
                Child = canvas,
            },
        };
    }
}
