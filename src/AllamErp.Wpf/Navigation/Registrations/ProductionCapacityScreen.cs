using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة الطاقة والجدولة والماكينات والمؤقتات.</summary>
public sealed class ProductionCapacityScreen : IScreenRegistration
{
    public string Key => "ProductionCapacity";

    public Type ViewType => typeof(ProductionCapacityView);
}
