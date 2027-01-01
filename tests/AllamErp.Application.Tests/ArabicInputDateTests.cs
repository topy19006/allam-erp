using AllamErp.Shared;
using FluentAssertions;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// محمد بيكتب عربي، فخانة التاريخ لازم تفهم «٠١/٠١/٢٠٢٧» زي «01/01/2027».
/// اللي بيحرسه الاختبار: الأرقام الهندية والفارسية، الفواصل الثلاثة، والصيغتين
/// يوم/شهر/سنة وسنة-شهر-يوم — وإن اليوم والشهر مايتقلبوش.
/// </summary>
public sealed class ArabicInputDateTests
{
    [Theory]
    [InlineData("٠١/٠١/٢٠٢٧", 2027, 1, 1)]   // أرقام عربية-هندية
    [InlineData("1/1/2027", 2027, 1, 1)]      // بدون أصفار بادئة
    [InlineData("2027-01-01", 2027, 1, 1)]    // ISO
    [InlineData("٢٥/١٢/٢٠٢٦", 2026, 12, 25)]  // يوم وشهر أكبر من ٩
    [InlineData("۰۱/۰۱/۲۰۲۷", 2027, 1, 1)]   // أرقام فارسية
    [InlineData("01.01.2027", 2027, 1, 1)]    // نقطة
    [InlineData("01-01-2027", 2027, 1, 1)]    // شرطة
    public void Date_is_understood_in_every_shape_the_user_types(string text, int year, int month, int day)
    {
        ArabicInput.TryDate(text, out var value).Should().BeTrue($"«{text}» تاريخ مفهوم");

        value.Year.Should().Be(year);
        value.Month.Should().Be(month);
        value.Day.Should().Be(day);
    }

    /// <summary>اليوم والشهر مايتقلبوش: ٣ أبريل مش ٤ مارس.</summary>
    [Theory]
    [InlineData("03/04/2027")]
    [InlineData("٠٣/٠٤/٢٠٢٧")]
    public void Day_and_month_never_swap(string text)
    {
        ArabicInput.TryDate(text, out var value).Should().BeTrue();

        value.Month.Should().Be(4);
        value.Day.Should().Be(3);
    }

    /// <summary>النص اللي مش تاريخ بيفشل — مش يتحول لتاريخ افتراضي بهدوء.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("مش تاريخ")]
    [InlineData("32/13/2027")]
    public void Garbage_is_rejected_not_defaulted(string text)
    {
        ArabicInput.TryDate(text, out _).Should().BeFalse();
    }
}
