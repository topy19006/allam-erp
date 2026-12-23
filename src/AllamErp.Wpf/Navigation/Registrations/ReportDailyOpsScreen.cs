using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة مؤشرات الورشة اليومية.</summary>
public sealed class ReportDailyOpsScreen : IScreenRegistration
{
    public string Key => "ReportDailyOps";

    public Type ViewType => typeof(ReportDailyOpsView);
}
