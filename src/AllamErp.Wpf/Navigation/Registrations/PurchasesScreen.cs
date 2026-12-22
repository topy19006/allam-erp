using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة Purchases.</summary>
public sealed class PurchasesScreen : IScreenRegistration
{
    public string Key => "Purchases";

    public Type ViewType => typeof(PurchasesView);
}
