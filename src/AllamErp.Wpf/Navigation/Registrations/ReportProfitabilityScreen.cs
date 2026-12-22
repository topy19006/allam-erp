using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة ربحية الأمر والقطعة.</summary>
public sealed class ReportProfitabilityScreen : IScreenRegistration
{
    public string Key => "ReportProfitability";

    public Type ViewType => typeof(ReportProfitabilityView);
}
