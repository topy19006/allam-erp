using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة SupplierInvoice — فاتورة المورد ومطابقتها.</summary>
public sealed class SupplierInvoiceScreen : IScreenRegistration
{
    public string Key => "SupplierInvoice";

    public Type ViewType => typeof(SupplierInvoiceView);
}
