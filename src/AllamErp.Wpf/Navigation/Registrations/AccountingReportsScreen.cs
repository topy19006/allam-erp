using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة AccountingReportsView.</summary>
public sealed class AccountingReportsScreen : IScreenRegistration
{
    public string Key => "AccountingReports";

    public Type ViewType => typeof(AccountingReportsView);
}
