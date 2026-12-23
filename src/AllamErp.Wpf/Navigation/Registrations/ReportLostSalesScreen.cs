using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة فقد المبيعات.</summary>
public sealed class ReportLostSalesScreen : IScreenRegistration
{
    public string Key => "ReportLostSales";

    public Type ViewType => typeof(ReportLostSalesView);
}
