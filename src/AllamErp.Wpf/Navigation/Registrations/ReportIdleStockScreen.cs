using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة المخزون الراكد.</summary>
public sealed class ReportIdleStockScreen : IScreenRegistration
{
    public string Key => "ReportIdleStock";

    public Type ViewType => typeof(ReportIdleStockView);
}
