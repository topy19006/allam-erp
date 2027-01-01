using AllamErp.Infrastructure.Reporting;
using AllamErp.Wpf.Controls;
using AllamErp.Infrastructure.Reporting.Paper;
using AllamErp.Shared;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// عزل اتجاه الأرقام والتواريخ قبل ما تدخل جملة عربية.
///
/// الفحص سلوك مش نص: بيستدعي مساعد التنسيق نفسه ويشوف اللي راجع منه. من غير العزل
/// العلامات المحايدة بتتقفّل في مكان غلط جوه سطر عربي — «-55.8%» تظهر «%55.8-»،
/// و«12/03/2027» تنقلب، والنسبة تلزق في ناحية تانية.
///
/// المساعدات دي بتغذّي مئات السطور في التقارير والورق، فأي واحدة تفقد العزل
/// الاختبار ده بيفشل قبل ما العيب يوصل لورقة مطبوعة.
/// </summary>
public sealed class NumberDirectionTests
{
    private const char Lre = '\u202A';
    private const char Pdf = '\u202C';

    private static string Bare(string text) => text.Trim(Lre, Pdf);

    [Fact]
    public void Money_is_isolated_and_keeps_its_value()
    {
        var text = ReportBuilder.Money(-8352.5m);

        text[0].Should().Be(Lre);
        text[^1].Should().Be(Pdf);
        Bare(text).Should().Be("-8,352.50");
    }

    [Fact]
    public void Count_is_isolated_and_keeps_thousands_separator()
    {
        var text = ReportBuilder.Count(12_240);

        Bare(text).Should().Be("12,240");
        text[0].Should().Be(Lre);
    }

    [Fact]
    public void Date_is_isolated_so_day_and_year_cannot_swap()
    {
        var text = ReportBuilder.Date(new DateOnly(2027, 3, 12));

        Bare(text).Should().Be("12/03/2027");
        text[0].Should().Be(Lre);
        text[^1].Should().Be(Pdf);
    }

    [Fact]
    public void Percent_sign_sits_inside_the_isolate_with_the_number()
    {
        var text = ReportBuilder.Pct(19.5m);

        Bare(text).Should().Be("19.5٪");
        text[0].Should().Be(Lre);
        text[^1].Should().Be(Pdf);
    }

    [Fact]
    public void Impossible_percent_stays_a_plain_dash_without_isolation()
    {
        // فوق ٩٩٩٪ رقم مستحيل (قسمة على تكلفة ≈ صفر) — بيتكتب «—» ومش محتاج عزل.
        ReportBuilder.Pct(1500m).Should().Be("—");
    }

    [Theory]
    [InlineData("amount")]
    [InlineData("date")]
    [InlineData("qty")]
    [InlineData("percent")]
    public void Paper_helpers_are_isolated_too(string which)
    {
        var text = which switch
        {
            "amount" => PaperDataService.M(1234.5m),
            "date" => PaperDataService.D(new DateOnly(2027, 3, 12)),
            "qty" => PaperDataService.Q(820m),
            _ => PaperDataService.P(19.5m)
        };

        text[0].Should().Be(Lre, $"{which} على الورق لازم يكون معزول");
        text[^1].Should().Be(Pdf, $"{which} على الورق لازم يكون معزول");
    }

    [Fact]
    public void Print_header_footer_isolates_the_stamp_so_date_stays_before_time()
    {
        // من غير العزل الـbidi بيرتّب «05:25 28/12/2026» — الوقت قبل التاريخ — في هيدر الطباعة.
        ReportPrintHeader.Footer(2, 7, new DateTime(2027, 3, 12, 14, 5, 0))
            .Should().Contain("\u202A12/03/2027 14:05\u202C");
    }

    [Fact]
    public void Isolated_number_still_reads_as_a_number_on_the_export_path()
    {
        // التصدير (Excel) بيحوّل النص لرقم حقيقي. لو العزل كسر التحويل، العمود بيرجع نص
        // والمحاسب ما يقدرش يجمعه — فالاختبار ده بيحرس الحد الفاصل بين العرض والتصدير.
        ArabicNumbers.TryParseDecimal("\u202A-8,352.50\u202C", out var value).Should().BeTrue();
        value.Should().Be(-8352.50m);

        ArabicNumbers.TryParseDecimal("\u202A12/03/2027\u202C", out _).Should().BeFalse();
    }
}
