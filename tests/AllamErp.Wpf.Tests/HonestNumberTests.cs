using AllamErp.Wpf.Formatting;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// الصدق في الأرقام: «مش مسجل» مش صفر، والأساس صفر مش ٠٪.
///
/// «تكلفة 0.00» بتتقري «مجانًا» و«هامش 0%» بتتقري «مفيش ربح». الاتنين بيدفعوا صاحب الشغل
/// يسعّر غلط وهو واثق إن الرقم اتقاس.
/// </summary>
public sealed class HonestNumberTests
{
    [Fact]
    public void Missing_money_is_a_dash_not_zero()
    {
        HonestNumber.Money(null).Should().Be(HonestNumber.None);
        HonestNumber.Money(0m).Should().Be("0.00", "الصفر المسجل فعلًا رقم حقيقي");
        HonestNumber.Money(1234.5m).Should().Be("1,234.50");
    }

    [Fact]
    public void Percent_without_a_basis_is_a_dash()
    {
        HonestNumber.Percent(0m, 0m).Should().Be(HonestNumber.None);
        HonestNumber.Percent(0m, (decimal?)null).Should().Be(HonestNumber.None);
        HonestNumber.Percent(12.5m, 100m).Should().Be("12.5%");
    }

    [Fact]
    public void Percent_with_a_logical_basis_flag()
    {
        HonestNumber.Percent(0m, hasBasis: false).Should().Be(HonestNumber.None);
        HonestNumber.Percent(0m, hasBasis: true).Should().Be("0.0%", "الأساس موجود والنسبة صفر فعلًا");
    }

    [Fact]
    public void Missing_count_is_a_dash()
    {
        HonestNumber.Count(null).Should().Be(HonestNumber.None);
        HonestNumber.Count(0).Should().Be("0");
        HonestNumber.Count(1200).Should().Be("1,200");
    }
}
