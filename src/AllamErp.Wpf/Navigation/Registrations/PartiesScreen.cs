using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة Parties.</summary>
public sealed class PartiesScreen : IScreenRegistration
{
    public string Key => "Parties";

    public Type ViewType => typeof(PartiesView);
}
