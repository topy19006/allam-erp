using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة Payroll.</summary>
public sealed class PayrollScreen : IScreenRegistration
{
    public string Key => "Payroll";

    public Type ViewType => typeof(PayrollView);
}
