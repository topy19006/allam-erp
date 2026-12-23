using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة تنبيه الصباح.</summary>
public sealed class HrDailyAlertsScreen : IScreenRegistration
{
    public string Key => "HrDailyAlerts";

    public Type ViewType => typeof(HrDailyAlertsView);
}
