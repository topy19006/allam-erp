using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة الهالك وأسبابه (الإنتاج).</summary>
public sealed class ProductionWasteScreen : IScreenRegistration
{
    public string Key => "ProductionWaste";

    public Type ViewType => typeof(ProductionWasteView);
}
