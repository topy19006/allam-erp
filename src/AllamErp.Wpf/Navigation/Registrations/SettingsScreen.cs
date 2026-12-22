using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة Settings.</summary>
public sealed class SettingsScreen : IScreenRegistration
{
    public string Key => "Settings";

    public Type ViewType => typeof(SettingsView);
}
