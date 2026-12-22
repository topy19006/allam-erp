using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة Dashboard.</summary>
public sealed class DashboardScreen : IScreenRegistration
{
    public string Key => "Dashboard";

    public Type ViewType => typeof(DashboardView);
}
