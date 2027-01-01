using AllamErp.Wpf.ViewModels;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// «صفر» مش بديل عن «مش متسجل» في الإجازات: الرصيد السنوي المخزّن بصفر لأن الإعداد ناقص
/// لازم يظهر «مفيش رصيد متسجل» — وإلا الموظف يفتكر إن رصيده صفر فعلًا، والمستخدم مايعرفش
/// إن المشكلة إعداد مش استحقاق.
/// </summary>
public sealed class LeavesEntitlementLabelTests
{
    [Fact]
    public void Annual_balance_with_no_recorded_entitlement_says_not_recorded()
    {
        LeavesViewModel.AnnualAvailableLabel(0m, 0m).Should().Be("مفيش رصيد متسجل");
        LeavesViewModel.AnnualAvailableLabel(0m, 5m).Should().Be("مفيش رصيد متسجل",
            "الاستحقاق مش متسجل، فالمتاح رقم بلا معنى");
    }

    [Fact]
    public void Annual_balance_with_a_real_entitlement_shows_the_number()
    {
        LeavesViewModel.AnnualAvailableLabel(21m, 14.5m).Should().Be("14.50");
    }

    [Fact]
    public void Sick_cap_of_zero_says_not_recorded_not_without_cap()
    {
        LeavesViewModel.SickAvailableLabel(0m, null).Should().Be("مفيش سقف متسجل");
    }

    [Fact]
    public void Sick_cap_with_a_recorded_value_shows_the_remaining_days()
    {
        LeavesViewModel.SickAvailableLabel(30m, 12m).Should().Be("12.00");
        LeavesViewModel.SickAvailableLabel(30m, null).Should().Be("بدون سقف",
            "سقف متسجل ومفتوح = بدون حد، ودي حالة مختلفة عن «مش متسجل»");
    }
}
