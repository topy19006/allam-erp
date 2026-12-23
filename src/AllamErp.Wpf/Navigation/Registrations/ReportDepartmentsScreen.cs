using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة أداء الأقسام.</summary>
public sealed class ReportDepartmentsScreen : IScreenRegistration
{
    public string Key => "ReportDepartments";

    public Type ViewType => typeof(ReportDepartmentsView);
}
