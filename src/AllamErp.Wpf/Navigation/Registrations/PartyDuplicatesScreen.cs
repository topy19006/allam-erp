using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة كشف المكررين.</summary>
public sealed class PartyDuplicatesScreen : IScreenRegistration
{
    public string Key => "PartyDuplicates";

    public Type ViewType => typeof(PartyDuplicatesView);
}
