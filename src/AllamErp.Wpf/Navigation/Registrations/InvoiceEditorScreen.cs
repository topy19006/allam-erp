using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة فاتورة جديدة (ربط بالسغل + خصم بموافقة + إيصال حراري).</summary>
public sealed class InvoiceEditorScreen : IScreenRegistration
{
    public string Key => "InvoiceEditor";

    public Type ViewType => typeof(InvoiceEditorView);
}
