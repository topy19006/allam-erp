using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة قواعد الجزاء والمكافأة.</summary>
public sealed class HrAdjustmentRulesScreen : IScreenRegistration
{
    public string Key => "HrAdjustmentRules";

    public Type ViewType => typeof(HrAdjustmentRulesView);
}
