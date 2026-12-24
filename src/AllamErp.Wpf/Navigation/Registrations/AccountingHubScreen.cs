using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة AccountingHubView — قسم الحسابات.</summary>
public sealed class AccountingHubScreen : IScreenRegistration
{
    public string Key => "AccountingHub";

    public Type ViewType => typeof(AccountingHubView);
}
