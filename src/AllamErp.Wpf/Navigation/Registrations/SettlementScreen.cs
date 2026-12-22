using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة Settlement.</summary>
public sealed class SettlementScreen : IScreenRegistration
{
    public string Key => "Settlement";

    public Type ViewType => typeof(SettlementView);
}
