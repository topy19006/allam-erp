using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة SilkReceipt.</summary>
public sealed class SilkReceiptScreen : IScreenRegistration
{
    public string Key => "SilkReceipt";

    public Type ViewType => typeof(SilkReceiptView);
}
