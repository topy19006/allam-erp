using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة تكلفة القطعة الفعلية.</summary>
public sealed class ReportOrderActualCostScreen : IScreenRegistration
{
    public string Key => "ReportOrderActualCost";

    public Type ViewType => typeof(ReportOrderActualCostView);
}
