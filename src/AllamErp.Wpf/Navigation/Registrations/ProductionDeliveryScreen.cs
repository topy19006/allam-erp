using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة ProductionDelivery.</summary>
public sealed class ProductionDeliveryScreen : IScreenRegistration
{
    public string Key => "ProductionDelivery";

    public Type ViewType => typeof(ProductionDeliveryView);
}
