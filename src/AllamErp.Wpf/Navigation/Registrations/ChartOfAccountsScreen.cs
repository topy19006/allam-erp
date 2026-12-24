using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة ChartOfAccountsView — قسم الحسابات.</summary>
public sealed class ChartOfAccountsScreen : IScreenRegistration
{
    public string Key => "ChartOfAccounts";

    public Type ViewType => typeof(ChartOfAccountsView);
}
