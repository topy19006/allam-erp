using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Data;
using AllamErp.Wpf.Formatting;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// بوابة المبالغ والكميات — زي بوابة النسب، بس للفلوس والكميات.
///
/// الرقم اللي بيتنسّق بكولتور الجهاز بيطلع بشكل على شاشة وبشكل تاني على جهاز تاني:
/// «1,234.50» على جهاز إنجليزي و«١٬٢٣٤٫٥٠» على جهاز عربي. وده اللي خلّى نفس الرقم
/// يظهر بـ«250,000.00» و«336 500.00» و«6.983.40» في نفس البناء.
/// القاعدة: أي رقم في الواجهة يعدّي على MoneyFormat / QtyFormat / HonestNumber.
///
/// والبوابة بتفحص النوع مش الاسم: في البرنامج <c>Style x:Key="MoneyText"</c> جنب
/// <c>NumberTextConverter x:Key="MoneyText"</c>، فحارس بيدوّر على الاسم بيلاقي الـStyle
/// ويقول «متسجل» — والكونفرتر مش متسجل. الفحص هنا بيسأل: المورد ده IValueConverter ولا Style؟
/// </summary>
public sealed class MoneyFormatGateTests
{
    /// <summary>«x.ToString("N2")» من غير وسيط كولتور. اللي بيمرّر CultureInfo.InvariantCulture مش مشكلة.</summary>
    private static readonly Regex NumberToStringWithoutCulture = new(
        @"\.ToString\(\s*""(?:N[0-9]|F[0-9]|0\.0+|0\.#+|#,##0(?:\.0+)?)""\s*\)",
        RegexOptions.Compiled);

    /// <summary>«StringFormat={}{0:N2}» في XAML — بيتنسّق بثقافة العنصر مش بثقافة البرنامج.</summary>
    private static readonly Regex NumberStringFormatInXaml = new(
        @"StringFormat=[^""\n]*\{0[^}]*:\s*(?:N[0-9]|F[0-9]|0\.0+|0\.#+|#,##0)",
        RegexOptions.Compiled);

    [Fact]
    public void No_view_model_formats_a_number_with_the_device_culture()
    {
        var folder = Path.Combine(SourceRoot(), "src", "AllamErp.Wpf", "ViewModels");
        Directory.Exists(folder).Should().BeTrue("مجلد الـViewModels لازم يكون موجود: " + folder);

        var problems = new List<string>();
        foreach (var file in Directory.GetFiles(folder, "*.cs", SearchOption.AllDirectories))
        {
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                if (line.TrimStart().StartsWith("//", StringComparison.Ordinal)) continue;
                if (!NumberToStringWithoutCulture.IsMatch(line)) continue;
                problems.Add($"{Path.GetFileName(file)}:{i + 1} {line.Trim()}");
            }
        }

        problems.Should().BeEmpty(
            "الرقم بيتنسّق بـMoneyFormat/QtyFormat/HonestNumber أو بـCultureInfo.InvariantCulture صريح:\n"
            + string.Join("\n", problems));
    }

    [Fact]
    public void No_xaml_formats_a_bound_number_with_string_format()
    {
        var folder = Path.Combine(SourceRoot(), "src", "AllamErp.Wpf", "Views");
        Directory.Exists(folder).Should().BeTrue("مجلد الـViews لازم يكون موجود: " + folder);

        var problems = new List<string>();
        foreach (var file in Directory.GetFiles(folder, "*.xaml", SearchOption.AllDirectories))
        {
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                if (!NumberStringFormatInXaml.IsMatch(lines[i])) continue;
                problems.Add($"{Path.GetFileName(file)}:{i + 1} {lines[i].Trim()}");
            }
        }

        problems.Should().BeEmpty(
            "التنسيق في XAML بيتبع ثقافة العنصر — استخدم محوّل MoneyText/MoneyText0/ZoomText:\n"
            + string.Join("\n", problems));
    }

    [Fact]
    public void Every_converter_key_from_app_xaml_resolves_to_a_converter_not_a_style()
    {
        var appXaml = File.ReadAllText(Path.Combine(SourceRoot(), "src", "AllamErp.Wpf", "App.xaml"));
        var keys = Regex.Matches(appXaml, @"<conv:(?<type>[A-Za-z0-9_]+)\s+x:Key=""(?<key>[^""]+)""")
            .Select(m => (Type: m.Groups["type"].Value, Key: m.Groups["key"].Value))
            .Distinct()
            .ToList();
        keys.Should().NotBeEmpty("App.xaml لازم يعرّف الكونفرترات");

        var problems = new List<string>();
        UiTestThread.Run(() =>
        {
            var app = WpfThemeResources.Ensure();
            foreach (var (type, key) in keys)
            {
                if (!app.Resources.Contains(key))
                {
                    problems.Add($"{key} ({type}) مش متسجل في WpfThemeResources");
                    continue;
                }

                // SelectionBoxContentConverter بيحقّق IMultiValueConverter مش IValueConverter:
                // استخدامه الوحيد MultiBinding Converter={StaticResource SelectionBoxContent}.
                // الاتنين كونفرتر — اللي مرفوض هو Style أو Brush أو Template مكان كونفرتر.
                if (app.Resources[key] is not (IValueConverter or IMultiValueConverter))
                    problems.Add($"{key} ({type}) متسجل كـ{app.Resources[key].GetType().Name} "
                                 + "مش كونفرتر — فيه مورد تاني بنفس الاسم بيغطّي عليه");
            }
        });

        problems.Should().BeEmpty("كل كونفرتر في App.xaml لازم يتحل لـIValueConverter:\n" + string.Join("\n", problems));
    }

    [Fact]
    public void No_key_is_a_converter_in_app_xaml_and_something_else_in_the_theme()
    {
        // الحالة اللي ضربتنا: NumberTextConverter x:Key="MoneyText" في App.xaml،
        // وStyle x:Key="MoneyText" في Typography.xaml. اللي بيستخدم {StaticResource MoneyText}
        // كـConverter بياخد Style ⇒ InvalidCastException ⇒ الشاشة مش بتفتح خالص.
        //
        // والفحص بالنوع مش بالاسم: نفس المفتاح كـConverter في المكانين مش عيب —
        // Controls.xaml بيحط مفاتيح محلية للقوالب عن قصد (القوالب بتحل StaticResource
        // في نطاق الديكشنري). العيب هو Converter في مكان وStyle/قالب في المكان التاني.
        var root = SourceRoot();
        var appXaml = File.ReadAllText(Path.Combine(root, "src", "AllamErp.Wpf", "App.xaml"));
        var converterKeys = Regex.Matches(appXaml, @"<conv:(?<type>[A-Za-z0-9_]+)\s+x:Key=""(?<key>[^""]+)""")
            .Select(m => m.Groups["key"].Value)
            .Distinct()
            .ToList();
        converterKeys.Should().NotBeEmpty("App.xaml لازم يعرّف الكونفرترات");

        var theme = Path.Combine(root, "src", "AllamErp.Wpf", "Theme");
        Directory.Exists(theme).Should().BeTrue("مجلد الثيم لازم يكون موجود: " + theme);

        var conflicts = new List<string>();
        foreach (var file in Directory.GetFiles(theme, "*.xaml", SearchOption.AllDirectories))
        {
            foreach (Match match in Regex.Matches(File.ReadAllText(file),
                         @"<(?<element>[A-Za-z0-9_:]+)[^>]*?x:Key=""(?<key>[^""]+)"""))
            {
                var key = match.Groups["key"].Value;
                var element = match.Groups["element"].Value;
                if (!converterKeys.Contains(key)) continue;
                var isConverter = element.EndsWith("Converter", StringComparison.Ordinal)
                                  || element.StartsWith("conv:", StringComparison.Ordinal);
                if (!isConverter)
                    conflicts.Add($"{key}: Converter في App.xaml و<{element}> في {Path.GetFileName(file)}");
            }
        }

        conflicts.Should().BeEmpty(
            "المفتاح الواحد لازم يكون نفس النوع في المكانين — سمّي الكونفرتر باسم مختلف "
            + "(مثال: MoneyTextConverter):\n" + string.Join("\n", conflicts));
    }

    [Fact]
    public void Money_isolates_on_screen_and_the_export_pair_does_not()
    {
        // زوج متعمّد: Amount للشاشة (بعزل)، Plain للملفات (من غير عزل).
        MoneyFormat.Amount(-8352.5m).Should().Contain("\u202A").And.Contain("\u202C");
        MoneyFormat.Plain(-8352.5m).Should().Be("(8,352.50)");
        MoneyFormat.Plain(-8352.5m).Should().NotContain("\u202A");

        // HonestNumber بيسلّم نص خام — التصدير بياخده زي ما هو.
        HonestNumber.Money(-8352.5m).Should().Be("(8,352.50)");
        HonestNumber.Percent(12.5m, 100m).Should().Be("12.5%");
        HonestNumber.Count(1200).Should().Be("1,200");
        foreach (var text in new[] { HonestNumber.Money(-8352.5m), HonestNumber.Percent(12.5m, 100m), HonestNumber.Count(1200) })
            text.Should().NotContain("\u202A").And.NotContain("\u202C");
    }

    [Fact]
    public void Number_text_does_not_depend_on_the_machine_culture()
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("ar-EG");
            MoneyFormat.Plain(1234.5m).Should().Be("1,234.50");
            HonestNumber.Count(1234).Should().Be("1,234");
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    private static string SourceRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        for (var level = 0; level < 10 && directory is not null; level++, directory = directory.Parent)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "src", "AllamErp.Wpf", "ViewModels")))
                return directory.FullName;
        }

        throw new DirectoryNotFoundException("مش لاقي شجرة المصدر من " + AppContext.BaseDirectory);
    }
}
