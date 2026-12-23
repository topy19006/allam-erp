using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة لوحة المالك.</summary>
public sealed class OwnerDashboardScreen : IScreenRegistration
{
    public string Key => "OwnerDashboard";

    public Type ViewType => typeof(OwnerDashboardView);
}
