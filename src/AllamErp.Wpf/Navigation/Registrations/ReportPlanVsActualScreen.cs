using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة الخطط مقابل التنفيذ.</summary>
public sealed class ReportPlanVsActualScreen : IScreenRegistration
{
    public string Key => "ReportPlanVsActual";

    public Type ViewType => typeof(ReportPlanVsActualView);
}
