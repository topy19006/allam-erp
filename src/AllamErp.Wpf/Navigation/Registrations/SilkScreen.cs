using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة Silk.</summary>
public sealed class SilkScreen : IScreenRegistration
{
    public string Key => "Silk";

    public Type ViewType => typeof(SilkScreenView);
}
