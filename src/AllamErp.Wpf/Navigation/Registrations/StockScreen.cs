using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة Stock.</summary>
public sealed class StockScreen : IScreenRegistration
{
    public string Key => "Stock";

    public Type ViewType => typeof(StockView);
}
