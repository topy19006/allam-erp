using AllamErp.Domain.Common;
using AllamErp.Infrastructure.Reporting.Paper;
using FluentAssertions;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// تفقيط المبلغ في الفاتورة الضريبية. المبلغ كتابةً بيتطبع على ورقة قانونية، فلازم يطلع
/// من الرقم نفسه — مش نص ثابت — ويتكتب بالحروف مهما كانت الحالة: صفر، كسور، مليون، وسالب.
/// </summary>
public class TafqeetTests
{
    private static readonly char[] AnyDigit =
        "0123456789٠١٢٣٤٥٦٧٨٩".ToCharArray();

    [Fact]
    public void Amount_in_words_for_the_tax_invoice_sample()
    {
        var text = Tafqeet.Amount(6737.40m);

        text.Should().StartWith("فقط ");
        text.Should().EndWith(" لا غير");
        text.Should().Contain("ستة آلاف");
        text.Should().Contain("جنيهاً");
        text.Should().Contain("أربعين قرشاً");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(0.25)]
    [InlineData(6737.40)]
    [InlineData(1_000_000)]
    [InlineData(123_456_789.99)]
    public void Amount_never_prints_a_digit(double value)
    {
        var text = Tafqeet.Amount((decimal)value);

        text.IndexOfAny(AnyDigit).Should().Be(-1,
            "المبلغ كتابةً لازم يطلع حروف عربية بالكامل، مش أرقام لاتينية ولا عربي-هندية");
    }

    [Fact]
    public void Zero_is_written_as_zero_pounds()
    {
        Tafqeet.Amount(0m).Should().Be("فقط صفر جنيه لا غير");
    }

    [Fact]
    public void One_pound_uses_the_singular_form()
    {
        Tafqeet.Amount(1m).Should().Be("فقط جنيه واحد لا غير");
    }

    [Fact]
    public void Two_pounds_use_the_dual_form()
    {
        Tafqeet.Amount(2m).Should().Be("فقط جنيهان لا غير");
    }

    [Fact]
    public void Piastres_only_are_written_without_pounds()
    {
        var text = Tafqeet.Amount(0.25m);

        text.Should().Contain("قرشاً");
        text.Should().NotContain("جنيه");
    }

    [Fact]
    public void A_million_is_written_with_its_measure()
    {
        var text = Tafqeet.Amount(1_000_000m);

        text.Should().Contain("مليون");
        text.Should().EndWith(" لا غير");
    }

    [Fact]
    public void Ninety_nine_piastres_roll_over_to_the_next_pound()
    {
        // ٤٫٩٩٩ بيتقرّب لـ٥٫٠٠ — القرش مايتكتبش ١٠٠
        var text = Tafqeet.Amount(4.999m);

        text.Should().NotContain("مئة قرش");
        text.Should().Contain("خمسة");
    }

    [Fact]
    public void Negative_amounts_say_so()
    {
        Tafqeet.Amount(-5m).Should().StartWith("فقط سالب ");
    }

    [Fact]
    public void Amounts_beyond_the_supported_limit_are_refused()
    {
        var act = () => Tafqeet.Amount(Tafqeet.MaxSupportedAmount + 1m);

        act.Should().Throw<DomainException>();
    }
}
