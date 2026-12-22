using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة ProductionDistribution.</summary>
public sealed class ProductionDistributionScreen : IScreenRegistration
{
    public string Key => "ProductionDistribution";

    public Type ViewType => typeof(ProductionDistributionView);
}
