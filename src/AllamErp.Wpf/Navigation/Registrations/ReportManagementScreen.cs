using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة التقرير الإداري الشهري.</summary>
public sealed class ReportManagementScreen : IScreenRegistration
{
    public string Key => "ReportManagement";

    public Type ViewType => typeof(ReportManagementView);
}
