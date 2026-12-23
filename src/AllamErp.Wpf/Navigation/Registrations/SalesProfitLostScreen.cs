using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة ربحية العملاء وفقد المبيعات.</summary>
public sealed class SalesProfitLostScreen : IScreenRegistration
{
    public string Key => "SalesProfitLost";

    public Type ViewType => typeof(SalesProfitLostView);
}
