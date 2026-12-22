using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة ربحية الطباعة والإنتاجية.</summary>
public sealed class SilkProfitScreen : IScreenRegistration
{
    public string Key => "SilkProfit";

    public Type ViewType => typeof(SilkProfitView);
}
