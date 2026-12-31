using AllamErp.Wpf.Formatting;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// بوابة الاتجاه: أي رقم فيه إشارة سالبة أو نسبة مئوية لازم يطلع من الـformatter
/// بالشكل الصح — السالب قبل الأرقام، والنسبة بعدهم. شاشة «أرباح الأقسام» كانت
/// بتعرض «%67.9-» لأن العزل بـU+2066 مش بينفّذ في WPF، والاختبارات دي بتقفل الباب.
/// </summary>
public sealed class ArFormatTests
{
    private static string Shown(string text) => ArFormat.Strip(text);

    [Theory]
    [InlineData(-67.9, "-67.9%")]
    [InlineData(-0.5, "-0.5%")]
    [InlineData(-100, "-100.0%")]
    [InlineData(67.9, "67.9%")]
    [InlineData(0, "0.0%")]
    public void Percent_puts_the_sign_before_the_digits_and_the_percent_after_them(decimal value, string expected)
    {
        var shown = Shown(MoneyFormat.Percent(value));

        shown.Should().Be(expected);
        shown.Should().NotStartWith("%");
        shown.Should().EndWith("%");
    }

    [Fact]
    public void Percent_glues_the_sign_to_the_number_so_RTL_cannot_flip_it()
    {
        // من غير LRM بعد العلامة، WPF بيرسم النسبة على شمال الرقم («%100.0») في كروت
        // الأرقام في الرئيسية ولوحة المالك — العلامة لازم تبقى جزء من الرقم نفسه.
        var raw = ArFormat.Percent(100m, "0.0");

        raw.Should().Contain("%\u200E");
        Shown(raw).Should().Be("100.0%");
    }

    [Fact]
    public void Negative_percent_never_reads_with_the_sign_after_the_digits()
    {
        foreach (var value in new[] { -0.1m, -5m, -67.9m, -99.99m, -100m })
        {
            var shown = Shown(MoneyFormat.Percent(value));

            shown[0].Should().Be('-');
            shown.Should().NotContain("%-");
        }
    }

    [Fact]
    public void Negative_money_keeps_its_parentheses_in_one_run()
    {
        Shown(MoneyFormat.Amount(-8352.5m)).Should().Be("(8,352.50)");
        Shown(MoneyFormat.Amount(8352.5m)).Should().Be("8,352.50");
    }

    [Fact]
    public void Numbers_are_wrapped_in_an_embedding_that_WPF_honours()
    {
        var raw = ArFormat.Percent(-67.9m, "0.0");

        raw.Should().StartWith("\u202A").And.EndWith("\u202C");
        // حروف العزل (Unicode 6.3) مش مدعومة في WPF — لو رجعت تاني العيب هيرجع.
        raw.Should().NotContain("\u2066").And.NotContain("\u2069");
    }

    [Fact]
    public void Strip_removes_every_direction_character()
    {
        ArFormat.Strip(ArFormat.Isolate("-67.9%")).Should().Be("-67.9%");
        ArFormat.Strip("\u2066-67.9%\u2069").Should().Be("-67.9%");
        ArFormat.Strip("\u200E-1\u200F").Should().Be("-1");
        ArFormat.Strip(null).Should().BeEmpty();
    }
}
