using System.Globalization;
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

    // خانة الرقم الضريبي: المستخدم بيكتب عربي، والخانة بتعرض لاتيني.
    [Fact]
    public void Threshold_typed_in_arabic_reads_as_5000_and_displays_as_5000()
    {
        ArabicInput.TryNumber("٥٠٠٠", out var typed).Should().BeTrue();
        typed.Should().Be(5000m);
        ArabicInput.NumberText(typed).Should().Be("5000");

        ArabicInput.TryNumber("٥٠٠٠٫٥", out var fraction).Should().BeTrue();
        fraction.Should().Be(5000.5m);
        ArabicInput.NumberText(fraction).Should().Be("5000.5");
    }

    [Fact]
    public void Number_text_does_not_change_with_the_device_culture()
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("ar-EG");
            ArabicInput.NumberText(5000m).Should().Be("5000");
            ArabicInput.NumberText(5000.5m).Should().Be("5000.5");
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }
}
