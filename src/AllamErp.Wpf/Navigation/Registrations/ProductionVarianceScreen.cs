using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة ProductionVariance (الإنتاج).</summary>
public sealed class ProductionVarianceScreen : IScreenRegistration
{
    public string Key => "ProductionVariance";

    public Type ViewType => typeof(ProductionVarianceView);
}
