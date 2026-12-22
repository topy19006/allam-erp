using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة PurchaseOrderEditor — إنشاء أمر شراء وآخر سعر مقترح.</summary>
public sealed class PurchaseOrderEditorScreen : IScreenRegistration
{
    public string Key => "PurchaseOrderEditor";

    public Type ViewType => typeof(PurchaseOrderEditorView);
}
