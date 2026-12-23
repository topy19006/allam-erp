using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة OpeningBalancesView.</summary>
public sealed class OpeningBalancesScreen : IScreenRegistration
{
    public string Key => "OpeningBalances";

    public Type ViewType => typeof(OpeningBalancesView);
}
