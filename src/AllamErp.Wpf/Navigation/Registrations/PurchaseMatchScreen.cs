using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة المطابقة الثلاثية.</summary>
public sealed class PurchaseMatchScreen : IScreenRegistration
{
    public string Key => "PurchaseMatch";

    public Type ViewType => typeof(PurchaseMatchView);
}
