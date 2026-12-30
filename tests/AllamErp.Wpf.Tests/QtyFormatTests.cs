using AllamErp.Wpf.Formatting;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// الكميات مش فلوس: مفيش «.00» على قطعة صحيحة، والكسر الحقيقي (متر قماش) بيفضل ظاهر.
/// </summary>
public class QtyFormatTests
{
    private static string Plain(string text) => ArFormat.Strip(text);

    [Fact]
    public void Whole_quantity_drops_the_decimal_part()
    {
        Plain(QtyFormat.Value(820m)).Should().Be("820");
        Plain(QtyFormat.Value(0m)).Should().Be("0");
    }

    [Fact]
    public void Thousands_are_grouped()
    {
        Plain(QtyFormat.Value(12240m)).Should().Be("12,240");
    }

    [Fact]
    public void Real_fraction_is_kept_without_trailing_zeros()
    {
        Plain(QtyFormat.Value(2.5m)).Should().Be("2.5");
        Plain(QtyFormat.Value(12.25m)).Should().Be("12.25");
        Plain(QtyFormat.Value(0.125m)).Should().Be("0.125");
    }

    [Fact]
    public void Rounds_to_three_decimals()
    {
        Plain(QtyFormat.Value(1.23456m)).Should().Be("1.235");
    }

    [Fact]
    public void Unit_is_appended_after_the_number()
    {
        Plain(QtyFormat.WithUnit(820m, "قطعة")).Should().Be("820 قطعة");
    }
}
