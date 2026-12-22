using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة Accounting.</summary>
public sealed class AccountingScreen : IScreenRegistration
{
    public string Key => "Accounting";

    public Type ViewType => typeof(AccountingView);
}
