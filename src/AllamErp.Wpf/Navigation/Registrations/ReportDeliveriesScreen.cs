using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة التقارير المجدولة.</summary>
public sealed class ReportDeliveriesScreen : IScreenRegistration
{
    public string Key => "ReportDeliveries";

    public Type ViewType => typeof(ReportDeliveriesView);
}
