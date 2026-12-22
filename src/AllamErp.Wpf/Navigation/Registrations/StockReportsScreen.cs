using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة StockReports — تقارير المخزون: التقييم والراكد والصلاحية وإعادة الطلب.</summary>
public sealed class StockReportsScreen : IScreenRegistration
{
    public string Key => "StockReports";

    public Type ViewType => typeof(StockReportsView);
}
