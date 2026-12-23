using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة سجل الشبلونات.</summary>
public sealed class SilkScreensScreen : IScreenRegistration
{
    public string Key => "SilkScreens";

    public Type ViewType => typeof(SilkScreensView);
}
