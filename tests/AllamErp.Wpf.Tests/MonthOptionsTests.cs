using AllamErp.Shared;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// الكومبو العربي للشهر: العرض عربي، والقيمة اللي بتوصل للكود تفضل ISO «yyyy-MM» بالحرف —
/// عشان <c>ComputeAsync</c> والمقارنات وأسماء الملفات ماتتغيّرش.
/// </summary>
public sealed class MonthOptionsTests
{
    [Theory]
    [InlineData(2027, 1, "2027-01")]
    [InlineData(2027, 12, "2027-12")]
    [InlineData(2026, 9, "2026-09")]
    public void Value_is_the_same_iso_the_code_always_used(int year, int month, string expected) =>
        MonthOptions.Iso(year, month).Should().Be(expected);

    [Fact]
    public void Display_is_arabic_month_with_western_year()
    {
        MonthOptions.Display(2027, 1).Should().Be("يناير 2027");
        MonthOptions.Display(2026, 12).Should().Be("ديسمبر 2026");
    }

    [Fact]
    public void From_iso_round_trips_to_the_same_value()
    {
        var option = MonthOptions.FromIso("2027-01");
        option.Should().NotBeNull();
        option!.Value.Should().Be("2027-01", "القيمة اللي بترجع للكود هي الـISO نفسها");
        option.Display.Should().Be("يناير 2027");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("2027")]
    [InlineData("2027-13")]
    [InlineData("2027-00")]
    [InlineData("abc-def")]
    public void From_iso_refuses_anything_that_is_not_a_month(string? iso) =>
        MonthOptions.FromIso(iso).Should().BeNull();

    [Fact]
    public void Around_covers_the_previous_and_next_year_and_keeps_iso_values()
    {
        var options = MonthOptions.Around(2027, 1);

        options.Should().HaveCount(25);
        options[0].Value.Should().Be("2026-01");
        options[12].Value.Should().Be("2027-01", "الشهر الحالي في النص");
        options[^1].Value.Should().Be("2028-01");
        options.Should().OnlyContain(o => o.Value.Length == 7 && o.Value[4] == '-');
    }
}
