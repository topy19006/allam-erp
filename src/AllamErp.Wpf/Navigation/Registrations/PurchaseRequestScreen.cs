using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة PurchaseRequest — طلب الشراء الداخلي.</summary>
public sealed class PurchaseRequestScreen : IScreenRegistration
{
    public string Key => "PurchaseRequest";

    public Type ViewType => typeof(PurchaseRequestView);
}
