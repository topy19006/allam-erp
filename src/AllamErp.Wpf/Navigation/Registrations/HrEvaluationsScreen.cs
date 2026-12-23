using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة تقييم الأداء.</summary>
public sealed class HrEvaluationsScreen : IScreenRegistration
{
    public string Key => "HrEvaluations";

    public Type ViewType => typeof(HrEvaluationsView);
}
