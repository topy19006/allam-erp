using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة الفاتورة الإلكترونية المصرية (ETA) — المتابعة والإعدادات وأكواد الأصناف.</summary>
public sealed class EtaInvoicingScreen : IScreenRegistration
{
    public string Key => "EtaInvoicing";

    public Type ViewType => typeof(EtaInvoicingView);
}
