using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة أعمار المخزون والتغطية.</summary>
public sealed class ReportStockAgingScreen : IScreenRegistration
{
    public string Key => "ReportStockAging";

    public Type ViewType => typeof(ReportStockAgingView);
}
