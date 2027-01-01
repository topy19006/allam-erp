using System.Globalization;
using System.IO;
using AllamErp.Domain.Calculators;
using AllamErp.Wpf.Formatting;
using AllamErp.Wpf.ViewModels;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// ميزان المراجعة: كل خانة رقم لازم تطلع بفاصلة آلاف ونقطة عشرية، مهما كانت ثقافة الجهاز.
///
/// ليه الاختبار ده موجود؟ لقطة شاشة قديمة عرضت «336 500.00» و«1 130 000.00» بمسافة
/// بدل الفاصلة. المسافة في مكان الفاصلة بتخلي الرقم يتقري رقمين (٣٣٦ و٥٠٠)، وده أسوأ حاجة
/// ممكن تحصل في شاشة وظيفتها إنها تقفل فروق.
///
/// الاختبار بيثبت الحاجة اللي بتهم: الخانة اللي بتشوفها العين مش ممكن تحتوي مسافة ولا
/// فاصل عربي — لأن الصف بيمر على <see cref="MoneyFormat"/> اللي بيثبّت الثقافة.
/// لو الاختبار ده فشل على أي main، يبقى العيب في المسار ده بالفعل ومش في اللقطة.
/// </summary>
public sealed class TrialBalanceFormatTests
{
    private static TrialBalanceRowItem Row(decimal opening) =>
        new(new TrialBalanceLine("1110", "الخزينة", "أصول", opening, 0m, 0m, opening));

    [Theory]
    [InlineData(336500, "336,500.00")]
    [InlineData(1130000, "1,130,000.00")]
    [InlineData(48720, "48,720.00")]
    [InlineData(0, "0.00")]
    public void Cells_use_comma_thousands_and_dot_decimals(decimal opening, string expected)
    {
        var row = Row(opening);

        // الصفر بيرجع «—» من OrDash — فبنتحقق من الشكل من Amount نفسه في الحالة دي.
        if (opening == 0m)
        {
            ArFormat.Strip(MoneyFormat.Amount(opening)).Should().Be(expected);
            ArFormat.Strip(row.OpeningDebit).Should().Be(MoneyFormat.Placeholder);
            return;
        }

        ArFormat.Strip(row.OpeningDebit).Should().Be(expected);
        ArFormat.Strip(row.ClosingDebit).Should().Be(expected);
    }

    [Fact]
    public void Cells_never_contain_a_space_or_an_arabic_separator()
    {
        var row = Row(1130000m);

        foreach (var cell in new[] { row.OpeningDebit, row.ClosingDebit, row.OpeningCredit, row.ClosingCredit })
        {
            cell.Should().NotContain("\u00A0", "المسافة غير الفاصلة هي اللي بتقرا «1 130 000» رقمين");
            cell.Should().NotContain("\u066C", "الفاصل العربي بيتقري نقطة");
            cell.Should().NotContain("\u066B");
            cell.Should().NotContain(" ");
        }
    }

    [Theory]
    [InlineData("ar-EG")]
    [InlineData("de-DE")]
    [InlineData("fr-FR")]
    public void Cells_are_identical_under_any_machine_culture(string culture)
    {
        var previousCulture = CultureInfo.CurrentCulture;
        var previousThreadCulture = CultureInfo.DefaultThreadCurrentCulture;

        try
        {
            var target = new CultureInfo(culture);
            CultureInfo.CurrentCulture = target;
            CultureInfo.DefaultThreadCurrentCulture = target;

            ArFormat.Strip(Row(1130000m).OpeningDebit).Should().Be("1,130,000.00");
            ArFormat.Strip(Row(336500m).ClosingDebit).Should().Be("336,500.00");
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
            CultureInfo.DefaultThreadCurrentCulture = previousThreadCulture;
        }
    }

    /// <summary>
    /// الشاشة بتربط أعمدة الميزان على نفس الخصائص اللي الاختبارات فوق بتنسّقها.
    /// من غير الفحص ده، الاختبار ممكن يبقى بيثبت شكل خلية مش موجودة على الشاشة —
    /// وتست بيختبر مسار تاني مش بيحمي حاجة.
    /// </summary>
    [Fact]
    public void The_screen_binds_the_same_properties_this_test_formats()
    {
        var xaml = File.ReadAllText(Path.Combine(
            RepositoryRoot(), "src", "AllamErp.Wpf", "Views", "Screens", "AccountingStatementsView.xaml"));

        xaml.Should().Contain("ItemsSource=\"{Binding TrialRows}\"",
            "جدول الميزان بيربط TrialRows — نفس الصفوف اللي بتتبني بـTrialBalanceRowItem");

        foreach (var property in new[]
                 { "OpeningDebit", "OpeningCredit", "Debit", "Credit", "ClosingDebit", "ClosingCredit" })
        {
            xaml.Should().Contain($"{{Binding {property}}}",
                $"عمود الميزان لازم يربط {property} — الخاصية اللي الاختبار بيثبت شكلها");
        }
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "src"))) return directory.FullName;
            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("مش لاقي جذر الريبو من مجلد تشغيل الاختبارات");
    }
}
