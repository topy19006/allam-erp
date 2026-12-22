using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة Leaves.</summary>
public sealed class LeavesScreen : IScreenRegistration
{
    public string Key => "Leaves";

    public Type ViewType => typeof(LeavesView);
}
