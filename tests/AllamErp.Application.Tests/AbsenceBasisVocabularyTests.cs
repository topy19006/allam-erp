using AllamErp.Domain.Calculators;
using FluentAssertions;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// مفردات أساس خصم الغياب: شاشة الإعدادات كانت بتحفظ daily / hourly / none
/// والمحرك بيفهم fixed_26_days / fixed_30_days / calendar_days / working_days —
/// يعني الرقم اللي المستخدم بيحفظه ماكانش يوصل للمسير خالص.
/// </summary>
public class AbsenceBasisVocabularyTests
{
    [Theory]
    [InlineData(PayrollPolicy.Fixed26Days)]
    [InlineData(PayrollPolicy.Fixed30Days)]
    [InlineData(PayrollPolicy.CalendarDays)]
    [InlineData(PayrollPolicy.WorkingDays)]
    public void Engine_values_survive_normalization_unchanged(string basis)
    {
        PayrollPolicy.IsKnown(basis).Should().BeTrue();
        PayrollPolicy.Normalize(basis).Should().Be(basis);
    }

    [Theory]
    [InlineData("daily")]
    [InlineData("hourly")]
    [InlineData("none")]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("باليوم")]
    public void Legacy_and_unknown_values_fall_back_to_calendar_days(string? basis)
    {
        PayrollPolicy.IsKnown(basis).Should().BeFalse();
        PayrollPolicy.Normalize(basis).Should().Be(PayrollPolicy.CalendarDays);
    }

    [Fact]
    public void Every_engine_value_has_an_arabic_label()
    {
        foreach (var basis in PayrollPolicy.All)
            PayrollPolicy.Label(basis).Should().NotBeNullOrWhiteSpace();
    }

    /// <summary>
    /// الأساس المطبّع هو اللي بيتحسب عليه: ٣٠ يوم على راتب ٦٠٠٠ وغياب يومين = ٤٠٠.
    /// </summary>
    [Fact]
    public void Normalized_basis_is_what_the_deduction_uses()
    {
        var normalized = PayrollPolicy.Normalize("daily");
        var days = PayrollPolicy.BasisDays(normalized, daysInMonth: 31, workingDaysInMonth: 26);
        days.Should().Be(31);

        var result = PayrollPolicy.CalculateNet("monthly", 6000m, 2, 31, 26, normalized, 0m, 0m, 0m, 0m);
        // ٦٠٠٠ ÷ ٣١ × ٢ — الفلوس بتتخزن بـ٤ خانات عشرية (١/١٠٠٠٠).
        result.AbsenceDeduction.Should().Be(387.0968m);
    }
}
