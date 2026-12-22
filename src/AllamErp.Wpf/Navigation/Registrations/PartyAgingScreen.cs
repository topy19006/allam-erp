using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة أعمار الديون لكل طرف.</summary>
public sealed class PartyAgingScreen : IScreenRegistration
{
    public string Key => "PartyAging";

    public Type ViewType => typeof(PartyAgingView);
}
