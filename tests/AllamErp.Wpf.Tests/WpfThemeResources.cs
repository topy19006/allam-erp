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

    /// <summary>
    /// بيرجّع Application واحد للـAppDomain كله وموارده محمّلة. أي اختبار بيفتح XAML فيه
    /// {StaticResource AppFont} لازم يمر من هنا، وإلا النتيجة بتعتمد على ترتيب تشغيل الاختبارات.
    /// </summary>
    public static System.Windows.Application Ensure()
    {
        var app = System.Windows.Application.Current;
        if (app is null)
        {
            app = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            Merge(app);
            return app;
        }

        if (!app.Resources.Contains("AppFont")) Merge(app);
        return app;
    }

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
        app.Resources["ImagePath"] = new AllamErp.Wpf.Converters.ImagePathConverter();
        app.Resources["Percent"] = new AllamErp.Wpf.Converters.PercentConverter();
        // نفس الكونفرتر بتلات إعدادات زي App.xaml — والحارس بيمسك أي واحد يتنسى.
        // (MoneyText موجود كمان كـStyle في Typography.xaml، فالحارس بيعدّي عليه غلط
        // من غير تسجيل — وده اللي بيخلّي الشاشات اللي بتستخدمه كـConverter تقع.)
        // الاسم الجديد للكونفرتر: MoneyText متسجل في Typography.xaml كـStyle، فأي شاشة
        // بتستخدمه كـConverter كانت بتاخد Style مكان IValueConverter وتقع بـXamlParseException.
        app.Resources["MoneyTextConverter"] = new AllamErp.Wpf.Converters.NumberTextConverter();
        app.Resources["MoneyText0"] = new AllamErp.Wpf.Converters.NumberTextConverter { Format = "N0" };
        app.Resources["ZoomText"] = new AllamErp.Wpf.Converters.NumberTextConverter { Format = "N1", Suffix = "×" };
        app.Resources["SelectionBoxContent"] = new AllamErp.Wpf.Converters.SelectionBoxContentConverter();
    }
}
