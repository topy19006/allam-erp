using System.Globalization;
using System.IO;
using AllamErp.Wpf.Formatting;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// بوابة شكل الأرقام: كل رقم في البرنامج بيتعرض بشكل واحد — فاصلة آلاف، نقطة عشرية،
/// خانتين للمبلغ — مهما كانت لغة الجهاز. البرنامج بيثبّت ثقافة الثريد على ar-EG في
/// <c>App.OnStartup</c> (عشان ترتيب التاريخ في DatePicker)، وثقافة ar-EG فواصلها في ICU
/// «٬» و«٫» مش «,» و«.» — فأي <c>ToString("N2")</c> من غير ثقافة صريحة بيطلع شكل تاني
/// على نفس البيلد (وده اللي طلّع «6.983.40» و«336 500.00» جنب «250,000.00»).
/// الاختبارات دي بتقفل الباب من ناحية الـformatter، و<see cref="Source_has_no_culture_dependent_number_format"/>
/// بيقفله من ناحية الشاشات والتقارير.
/// </summary>
public sealed class NumberFormatCultureTests
{
    /// <summary>النص اللي المستخدم شايفه — من غير حروف العزل (U+202A…U+202C).</summary>
    private static string Shown(string text) => ArFormat.Strip(text);

    [Theory]
    [InlineData(250000, "250,000.00")]
    [InlineData(6983.40, "6,983.40")]
    [InlineData(473150, "473,150.00")]
    [InlineData(1234567.891, "1,234,567.89")]
    [InlineData(999.994, "999.99")]
    [InlineData(1000, "1,000.00")]
    [InlineData(0, "0.00")]
    public void Amount_uses_comma_thousands_dot_decimals_and_two_places(decimal value, string expected)
    {
        Shown(MoneyFormat.Amount(value)).Should().Be(expected);
    }

    [Theory]
    [InlineData(-6983.40, "(6,983.40)")]
    [InlineData(-250000, "(250,000.00)")]
    [InlineData(-0.001, "0.00")]
    public void Negative_amounts_are_wrapped_in_parentheses_and_tiny_negatives_round_to_zero(decimal value, string expected)
    {
        Shown(MoneyFormat.Amount(value)).Should().Be(expected);
    }

    [Fact]
    public void OrDash_shows_the_placeholder_for_zero_and_the_amount_otherwise()
    {
        Shown(MoneyFormat.OrDash(0m)).Should().Be(MoneyFormat.Placeholder);
        Shown(MoneyFormat.OrDash(0.0001m)).Should().Be(MoneyFormat.Placeholder);
        Shown(MoneyFormat.OrDash(336500m)).Should().Be("336,500.00");
    }

    [Fact]
    public void ArFormat_number_and_money_use_the_same_separators()
    {
        Shown(ArFormat.Number(1234567m, "N0")).Should().Be("1,234,567");
        Shown(ArFormat.Money(6983.4m)).Should().Be("6,983.40");
        Shown(ArFormat.Money(-6983.4m)).Should().Be("-6,983.40");
    }

    [Theory]
    [InlineData(820, "820")]
    [InlineData(2.5, "2.5")]
    [InlineData(12240, "12,240")]
    [InlineData(0, "0")]
    public void Quantity_drops_the_trailing_zeros_and_keeps_the_thousands_comma(decimal value, string expected)
    {
        Shown(QtyFormat.Value(value)).Should().Be(expected);
    }

    /// <summary>
    /// جوهر العيب: نفس الرقم لازم يطلع بنفس النص مهما كانت لغة الجهاز أو ثريد التشغيل.
    /// ar-EG فواصلها «٬/٫» وde-DE بتبدّل الفاصلة والنقطة — الاتنين كانوا بيغيّروا الشكل.
    /// </summary>
    [Theory]
    [InlineData("ar-EG")]
    [InlineData("de-DE")]
    [InlineData("en-US")]
    [InlineData("fr-FR")]
    public void Amount_is_identical_under_every_machine_culture(string culture)
    {
        var previousCulture = CultureInfo.CurrentCulture;
        var previousThreadCulture = CultureInfo.DefaultThreadCurrentCulture;
        var previousUiCulture = CultureInfo.DefaultThreadCurrentUICulture;

        try
        {
            var target = new CultureInfo(culture);
            CultureInfo.CurrentCulture = target;
            CultureInfo.DefaultThreadCurrentCulture = target;
            CultureInfo.DefaultThreadCurrentUICulture = target;

            Shown(MoneyFormat.Amount(6983.40m)).Should().Be("6,983.40");
            Shown(MoneyFormat.Amount(-6983.40m)).Should().Be("(6,983.40)");
            Shown(MoneyFormat.Amount(250000m)).Should().Be("250,000.00");
            Shown(MoneyFormat.OrDash(336500m)).Should().Be("336,500.00");
            Shown(ArFormat.Number(1234567m, "N0")).Should().Be("1,234,567");
            Shown(QtyFormat.Value(12240m)).Should().Be("12,240");
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
            CultureInfo.DefaultThreadCurrentCulture = previousThreadCulture;
            CultureInfo.DefaultThreadCurrentUICulture = previousUiCulture;
        }
    }

    /// <summary>
    /// بوابة المصدر: أي <c>ToString("N2")</c> من غير ثقافة صريحة بيرجع لعيب «شكل حسب الجهاز».
    /// الاختبار بيمسح ملفات <c>src</c> ويفشل لو لقى واحد، وبيتأكد إن سكربت
    /// <c>scripts/arabic-format-audit.py</c> (اللي بيشتغل في CI) لسه بيمسك نفس الحالة —
    /// كان فيه فلتر سريع <c>if ":N" not in text</c> بيعدّي أي ملف مافيهوش interpolation،
    /// فـ٣٠ موضع في ١٢ ملف كانوا بيفلتوا منه.
    /// </summary>
    [Fact]
    public void Source_has_no_culture_dependent_number_format()
    {
        var repo = FindRepositoryRoot();
        var offenders = new List<string>();

        // src = البرنامج، وtools = الأدوات اللي بتبتبني مع الحل (AllamErp.sln) وبتطبع تقارير
        // للمستخدم — رقم فيها بيتنسّق بلغة الجهاز هو نفس العيب.
        foreach (var folder in new[] { "src", "tools", "installer" })
        {
            var root = Path.Combine(repo, folder);
            if (!Directory.Exists(root)) continue;

            foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                var path = file.Replace('\\', '/');
                if (path.Contains("/obj/") || path.Contains("/bin/") || path.Contains("/Migrations/")) continue;

                var text = File.ReadAllText(file);
                var lines = text.Split('\n');
                for (var i = 0; i < lines.Length; i++)
                {
                    var line = lines[i];
                    if (line.TrimStart().StartsWith("//", StringComparison.Ordinal)) continue;

                    if (CultureLessNumberFormat.IsMatch(line))
                    {
                        offenders.Add($"{path}:{i + 1}: {line.Trim()}");
                    }
                }
            }
        }

        offenders.Should().BeEmpty(
            "أي رقم بيتنسّق من غير CultureInfo.InvariantCulture بياخد فواصل الجهاز — استخدم MoneyFormat/ArFormat/QtyFormat");
    }

    /// <summary>.ToString("N2") أو .ToString("0.00") من غير وسيط تاني.</summary>
    private static readonly System.Text.RegularExpressions.Regex CultureLessNumberFormat =
        new(@"\.ToString\(""(?:N\d|F\d|0\.0+|#,##0[^""]*)""\)",
            System.Text.RegularExpressions.RegexOptions.Compiled);

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "src")))
                return directory.FullName;
            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("مش لاقي جذر الريبو (مجلد src) من مجلد تشغيل الاختبارات");
    }
}
