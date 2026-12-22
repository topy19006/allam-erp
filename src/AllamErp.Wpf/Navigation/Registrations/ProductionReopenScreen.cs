using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة ProductionReopen.</summary>
public sealed class ProductionReopenScreen : IScreenRegistration
{
    public string Key => "ProductionReopen";

    public Type ViewType => typeof(ProductionReopenView);
}
