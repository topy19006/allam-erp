using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة فصل تصميمات السلك سكرين.</summary>
public sealed class DesignSeparationScreen : IScreenRegistration
{
    public string Key => "DesignSeparation";

    public Type ViewType => typeof(DesignSeparationView);
}
