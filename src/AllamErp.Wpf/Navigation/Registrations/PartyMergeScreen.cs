using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة دمج المكررين.</summary>
public sealed class PartyMergeScreen : IScreenRegistration
{
    public string Key => "PartyMerge";

    public Type ViewType => typeof(PartyMergeView);
}
