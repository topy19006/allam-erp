using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة ManualJournalsView.</summary>
public sealed class ManualJournalsScreen : IScreenRegistration
{
    public string Key => "ManualJournals";

    public Type ViewType => typeof(ManualJournalsView);
}
