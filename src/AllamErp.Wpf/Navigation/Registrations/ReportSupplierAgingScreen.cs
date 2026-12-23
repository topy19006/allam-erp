using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة أعمار ديون الموردين.</summary>
public sealed class ReportSupplierAgingScreen : IScreenRegistration
{
    public string Key => "ReportSupplierAging";

    public Type ViewType => typeof(ReportSupplierAgingView);
}
