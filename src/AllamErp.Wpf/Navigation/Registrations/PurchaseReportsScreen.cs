using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة PurchaseReports — تقارير المشتريات: الأسعار والمواعيد والحساب.</summary>
public sealed class PurchaseReportsScreen : IScreenRegistration
{
    public string Key => "PurchaseReports";

    public Type ViewType => typeof(PurchaseReportsView);
}
