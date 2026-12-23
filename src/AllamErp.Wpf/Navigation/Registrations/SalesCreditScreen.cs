using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة الائتمان والتحصيل (حد الائتمان، التذكيرات، كشوف الحساب).</summary>
public sealed class SalesCreditScreen : IScreenRegistration
{
    public string Key => "SalesCredit";

    public Type ViewType => typeof(SalesCreditView);
}
