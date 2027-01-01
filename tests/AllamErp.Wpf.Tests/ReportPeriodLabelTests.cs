using AllamErp.Wpf.ViewModels.Insights;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// الفترة على الشاشة: التقرير الإداري بيجمع **شهر** واحد، وشاشة الهالك بتجمع **آخر ٩٠ يوم**.
/// الرقمين مختلفين بحق، واللي بيخلي الفرق يبان كأنه «رقم ضايع» هو إن واحد منهم أو الاتنين
/// ما بيقولوش فترتهم. الاختبار ده بيقفل نص الشاشة اللي بيتحسب (اسم الشهر)، والباقي بيتشاف بالعين.
/// </summary>
public sealed class ReportPeriodLabelTests
{
    [Fact]
    public void Management_report_names_the_month_it_reads()
    {
        ReportManagementViewModel.MonthLabel(2026, 12).Should().Be("ديسمبر 2026");
        ReportManagementViewModel.MonthLabel(2027, 1).Should().Be("يناير 2027");
    }

    [Fact]
    public void A_month_number_outside_1_to_12_does_not_throw_or_shift_the_year()
    {
        ReportManagementViewModel.MonthLabel(2026, 13).Should().Be("ديسمبر 2026");
        ReportManagementViewModel.MonthLabel(2026, 0).Should().Be("يناير 2026");
    }

    [Fact]
    public void A_broken_year_falls_back_to_the_current_one_instead_of_throwing()
    {
        var label = ReportManagementViewModel.MonthLabel(0, 5);

        label.Should().Contain("مايو");
        label.Should().EndWith(DateTime.Today.Year.ToString());
    }
}
