using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة مخزن رولات السبليميشن وأمانة قماش العملاء.</summary>
public sealed class SublimationRollsScreen : IScreenRegistration
{
    public string Key => "SublimationRolls";

    public Type ViewType => typeof(SublimationRollsView);
}
