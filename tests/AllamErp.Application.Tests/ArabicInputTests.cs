using AllamErp.Shared;
using FluentAssertions;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// إدخال محمد بالعربي: «٥٠٠» و«١٢٥٠٫٥» وتواريخ بأرقام عربية لازم تتقري صح،
/// وأي نص مش رقم لازم يفشل (false) بدل ما يتحول صفر بهدوء.
/// </summary>
public sealed class ArabicInputTests
{
    [Theory]
    [InlineData("٥٠٠", 500)]
    [InlineData("۱۲۵۰", 1250)]
    [InlineData("١٢٥٠٫٥", 1250.5)]
    [InlineData("1,250.5", 1250.5)]
    [InlineData("١٬٢٥٠٫٧٥", 1250.75)]
    [InlineData("-٢٥٠", -250)]
    public void Numbers_in_arabic_are_read_correctly(string typed, decimal expected)
    {
        ArabicInput.TryNumber(typed, out var value).Should().BeTrue();
        value.Should().Be(expected);
    }

    [Fact]
    public void Empty_field_is_zero_not_an_error()
    {
        ArabicInput.TryNumber("", out var value).Should().BeTrue();
        value.Should().Be(0m);
        ArabicInput.TryNumber(null, out var nullValue, emptyValue: 7m).Should().BeTrue();
        nullValue.Should().Be(7m);
    }

    [Theory]
    [InlineData("خمسماية")]
    [InlineData("12abc")]
    [InlineData("١٢٫٣٫٤")]
    public void Garbage_fails_instead_of_becoming_zero(string typed)
    {
        ArabicInput.TryNumber(typed, out var value).Should().BeFalse();
        value.Should().Be(0m);
    }

    [Theory]
    [InlineData("2026-12-31", 2026, 12, 31)]
    [InlineData("٣١/١٢/٢٠٢٦", 2026, 12, 31)]
    [InlineData("31-12-2026", 2026, 12, 31)]
    public void Dates_in_arabic_are_read_correctly(string typed, int year, int month, int day)
    {
        ArabicInput.TryDate(typed, out var date).Should().BeTrue();
        date.Should().Be(new DateOnly(year, month, day));
    }

    [Fact]
    public void Bad_date_fails()
    {
        ArabicInput.TryDate("٣٢/١٣/٢٠٢٦", out _).Should().BeFalse();
        ArabicInput.TryDate("مش تاريخ", out _).Should().BeFalse();
    }

    [Fact]
    public void ArabicNumbers_wrapper_still_works_for_old_callers()
    {
        ArabicNumbers.ParseDecimal("٤٥٠").Should().Be(450m);
        ArabicNumbers.TryParseInt("١٢", out var value).Should().BeTrue();
        value.Should().Be(12);
        ArabicNumbers.Normalize("١٢").Should().Be("12");
    }
}
