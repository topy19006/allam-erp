using AllamErp.Shared;
using FluentAssertions;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// محلّل الرقم: مكان واحد بيفهم كل الأشكال اللي الشاشة والملفات بتطلعها.
///
/// «(8,352.50)» كانت بتتحوّل نص في إكسل ورقم في الـCSV — نفس الرقم وحكمين، لأن كل مسار
/// كان عنده نسخته من المحلّل. الحالات دي هي اللي كانت بتفرّق بينهم.
/// </summary>
public sealed class ArabicInputNumberTests
{
    [Theory]
    [InlineData("(8,352.50)", "-8352.50")]
    [InlineData("8,352.50", "8352.50")]
    [InlineData("-500", "-500")]
    [InlineData("١٢٣٤", "1234")]
    [InlineData("\u200F1234", "1234")]
    [InlineData("\u202A1,234\u202C", "1234")]
    [InlineData("\u2066-500\u2069", "-500")]
    [InlineData("(٨٬٣٥٢٫٥٠)", "-8352.50")]
    [InlineData("1 234.50", "1234.50")]
    public void Parses_every_shape_the_screens_and_files_produce(string text, string expected)
    {
        ArabicInput.TryNumber(text, out var value).Should().BeTrue();
        value.Should().Be(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("SO-2087")]
    [InlineData("—")]
    public void Rejects_text_that_is_not_a_number(string text) =>
        ArabicInput.TryNumber(text, out _).Should().BeFalse();

    [Fact]
    public void Empty_is_still_zero_not_an_error()
    {
        ArabicInput.TryNumber("", out var value).Should().BeTrue();
        value.Should().Be(0m);
    }
}
