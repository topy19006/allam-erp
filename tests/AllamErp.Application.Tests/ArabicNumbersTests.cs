using AllamErp.Shared;
using FluentAssertions;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// الأرقام العربية-الهندية: المستخدم بيكتب «٥٠٠» على كيبورد عربي، ولازم تتحول ٥٠٠ مش صفر.
/// </summary>
public class ArabicNumbersTests
{
    [Theory]
    [InlineData("٥٠٠", 500)]
    [InlineData("١٢٣٤", 1234)]
    [InlineData("١٢٣٤٫٥٦", 1234.56)]
    [InlineData("١٬٢٣٤٫٥٦", 1234.56)]
    [InlineData("۱۲۳۴", 1234)]          // فارسية
    [InlineData("٥٠٠.٢٥", 500.25)]
    [InlineData("-٢٥٠", -250)]
    [InlineData("  ٤٢  ", 42)]
    [InlineData("500", 500)]
    [InlineData("1,234.56", 1234.56)]
    public void Arabic_and_latin_numbers_parse_to_the_same_value(string input, decimal expected)
    {
        ArabicNumbers.TryParseDecimal(input, out var value).Should().BeTrue();
        value.Should().Be(expected);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("abc")]
    [InlineData("٥٠٠abc")]
    [InlineData("١٢٫٣٫٤")]
    [InlineData(null)]
    public void Non_numbers_are_rejected_instead_of_silently_becoming_zero(string? input)
    {
        ArabicNumbers.TryParseDecimal(input, out _).Should().BeFalse();
    }

    [Fact]
    public void Normalize_leaves_latin_text_untouched_and_converts_arabic()
    {
        ArabicNumbers.Normalize("٥٠٠").Should().Be("500");
        ArabicNumbers.Normalize("١٢٣٤٫٥٦").Should().Be("1234.56");
        ArabicNumbers.Normalize("١٬٢٣٤").Should().Be("1,234");
        ArabicNumbers.Normalize("500.25").Should().Be("500.25");
        ArabicNumbers.Normalize("").Should().BeEmpty();
    }

    [Fact]
    public void Integers_parse_and_fractions_are_refused()
    {
        ArabicNumbers.TryParseInt("٤٢", out var count).Should().BeTrue();
        count.Should().Be(42);
        ArabicNumbers.TryParseInt("٤٢٫٥", out _).Should().BeFalse();
        ArabicNumbers.ParseInt("مش رقم", 7).Should().Be(7);
    }

    [Fact]
    public void The_silent_zero_that_started_this_is_gone()
    {
        // الشكل اللي كان بيحصل: TryParse بـInvariantCulture على «٥٠٠» = false → الحقل صفر.
        decimal.TryParse("٥٠٠", System.Globalization.NumberStyles.Number,
            System.Globalization.CultureInfo.InvariantCulture, out var before).Should().BeFalse();

        ArabicNumbers.ParseDecimal("٥٠٠").Should().Be(500m);
    }
}
