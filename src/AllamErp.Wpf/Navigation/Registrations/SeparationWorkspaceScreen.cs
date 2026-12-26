using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة فصل التصميمات — قسم السلك سكرين.</summary>
public sealed class SeparationWorkspaceScreen : IScreenRegistration
{
    public string Key => "SeparationWorkspace";

    public Type ViewType => typeof(SeparationWorkspaceView);
}
