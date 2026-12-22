using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة Employees.</summary>
public sealed class EmployeesScreen : IScreenRegistration
{
    public string Key => "Employees";

    public Type ViewType => typeof(EmployeesView);
}
