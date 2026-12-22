using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة EmployeeFile.</summary>
public sealed class EmployeeFileScreen : IScreenRegistration
{
    public string Key => "EmployeeFile";

    public Type ViewType => typeof(EmployeeFileView);
}
