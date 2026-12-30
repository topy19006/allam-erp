using System.Windows;
using System.Windows.Controls;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// نفس موارد App.xaml بالظبط (توكنز + كنترولز + تايبوجرافي + موشن + الكونفرترات):
/// أي نافذة بتفتح في الاختبار محتاجة السلّم ده، وإلا XamlParseException «Cannot find resource».
/// </summary>
internal static class WpfThemeResources
{
    private static readonly string[] Dictionaries =
    {
        "Theme/Tokens.xaml", "Theme/Controls.xaml", "Theme/Typography.xaml", "Theme/Motion.xaml"
    };

    public static void Merge(System.Windows.Application app)
    {
        foreach (var dictionary in Dictionaries)
        {
            app.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri($"pack://application:,,,/AllamErp;component/{dictionary}")
            });
        }

        app.Resources["BoolToVis"] = new BooleanToVisibilityConverter();
        app.Resources["EmptyToCollapsed"] = new AllamErp.Wpf.Converters.EmptyToCollapsedConverter();
        app.Resources["EmptyCollection"] = new AllamErp.Wpf.Converters.EmptyCollectionToVisibleConverter();
        app.Resources["FilledCollection"] = new AllamErp.Wpf.Converters.FilledCollectionToVisibleConverter();
        app.Resources["InverseBoolToVisibility"] = new AllamErp.Wpf.Converters.InverseBoolToVisibilityConverter();
        app.Resources["StatusToArabic"] = new AllamErp.Wpf.Converters.StatusToArabicConverter();
        app.Resources["Placeholder"] = new AllamErp.Wpf.Converters.CollapsedWhenFilledConverter();
        app.Resources["RatioStar"] = new AllamErp.Wpf.Converters.RatioStarConverter();
    }
}
