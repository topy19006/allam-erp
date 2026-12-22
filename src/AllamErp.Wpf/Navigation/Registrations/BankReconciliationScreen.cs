using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة التسوية البنكية.</summary>
public sealed class BankReconciliationScreen : IScreenRegistration
{
    public string Key => "BankReconciliation";

    public Type ViewType => typeof(BankReconciliationView);
}
