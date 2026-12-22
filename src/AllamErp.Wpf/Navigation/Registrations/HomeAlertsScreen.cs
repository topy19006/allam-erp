using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة مركز التنبيهات.</summary>
public sealed class HomeAlertsScreen : IScreenRegistration
{
    public string Key => "HomeAlerts";

    public Type ViewType => typeof(HomeAlertsView);
}
