using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة مخالصة نهاية الخدمة.</summary>
public sealed class HrSettlementCalcScreen : IScreenRegistration
{
    public string Key => "HrSettlementCalc";

    public Type ViewType => typeof(HrSettlementCalcView);
}
