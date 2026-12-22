using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة StockCount — الجرد الفعلي.</summary>
public sealed class StockCountScreen : IScreenRegistration
{
    public string Key => "StockCount";

    public Type ViewType => typeof(StockCountView);
}
