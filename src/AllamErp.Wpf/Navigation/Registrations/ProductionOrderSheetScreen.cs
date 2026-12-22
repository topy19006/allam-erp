using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة صفحة الأمر الكاملة (الإنتاج).</summary>
public sealed class ProductionOrderSheetScreen : IScreenRegistration
{
    public string Key => "ProductionOrderSheet";

    public Type ViewType => typeof(ProductionOrderSheetView);
}
