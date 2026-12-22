using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة Reports.</summary>
public sealed class ReportsScreen : IScreenRegistration
{
    public string Key => "Reports";

    public Type ViewType => typeof(ReportsView);
}
