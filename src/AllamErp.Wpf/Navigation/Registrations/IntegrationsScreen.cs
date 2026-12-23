using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة التكامل مع الأنظمة الخارجية.</summary>
public sealed class IntegrationsScreen : IScreenRegistration
{
    public string Key => "Integrations";

    public Type ViewType => typeof(IntegrationsView);
}
