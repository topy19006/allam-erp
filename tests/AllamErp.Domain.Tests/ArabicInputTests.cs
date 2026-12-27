using AllamErp.Shared;
using FluentAssertions;
using Xunit;

namespace AllamErp.Domain.Tests;

/// <summary>قراءة الأرقام والتواريخ المكتوبة بالعربي في خانات الإدخال.</summary>
public sealed class ArabicInputTests
{
    [Theory]
    [InlineData("1250", 1250)]
    [InlineData("١٢٥٠", 1250)]
    [InlineData("۱۲۵۰", 1250)]
    [InlineData("١٢٥٠٫٥", 1250.5)]
    [InlineData("1250.5", 1250.5)]
    [InlineData("1,250.5", 1250.5)]
    [InlineData("١٬٢٥٠٫٥", 1250.5)]
    [InlineData(" ٩٥ ", 95)]
    [InlineData("-٥٠", -50)]
    public void Numbers_written_in_arabic_are_read_correctly(string text, decimal expected)
    {
        ArabicInput.TryNumber(text, out var value).Should().BeTrue($"«{text}» رقم مفهوم");
        value.Should().Be(expected);
    }

    [Fact]
    public void Empty_number_takes_the_default_and_garbage_fails()
    {
        ArabicInput.TryNumber("   ", out var empty, 7m).Should().BeTrue();
        empty.Should().Be(7m);

        ArabicInput.TryNumber("خمسة", out _, 0m).Should().BeFalse("أي إدخال مش مفهوم لازم يفشل مش يبقى صفر");
        ArabicInput.TryNumber("١٢٣ريال", out _, 0m).Should().BeFalse();
    }

    [Theory]
    [InlineData("2026-12-31", 2026, 12, 31)]
    [InlineData("31/12/2026", 2026, 12, 31)]
    [InlineData("٣١/١٢/٢٠٢٦", 2026, 12, 31)]
    [InlineData("٢٠٢٦-١٢-٣١", 2026, 12, 31)]
    [InlineData("31-12-2026", 2026, 12, 31)]
    [InlineData("1/2/2026", 2026, 2, 1)]
    public void Dates_written_in_arabic_or_english_are_read_correctly(string text, int y, int m, int d)
    {
        ArabicInput.TryDate(text, out var value).Should().BeTrue($"«{text}» تاريخ مفهوم");
        value.Should().Be(new DateOnly(y, m, d));
    }

    [Fact]
    public void Garbage_date_fails()
    {
        ArabicInput.TryDate("النهاردة", out _).Should().BeFalse();
        ArabicInput.TryDate("32/13/2026", out _).Should().BeFalse();
        ArabicInput.TryDate("", out _).Should().BeFalse();
    }

    [Theory]
    [InlineData("١٢", 12)]
    [InlineData("12", 12)]
    public void Whole_numbers_are_read(string text, int expected)
    {
        ArabicInput.TryInt(text, out var value).Should().BeTrue();
        value.Should().Be(expected);
    }

    [Fact]
    public void Fractions_are_not_whole_numbers()
    {
        ArabicInput.TryInt("١٢٫٥", out _).Should().BeFalse();
    }
}
