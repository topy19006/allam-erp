using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة كشف حساب عميل.</summary>
public sealed class CustomerStatementScreen : IScreenRegistration
{
    public string Key => "CustomerStatement";

    public Type ViewType => typeof(CustomerStatementView);
}
