using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة تايم لاين ملف الموظف.</summary>
public sealed class HrTimelineScreen : IScreenRegistration
{
    public string Key => "HrTimeline";

    public Type ViewType => typeof(HrTimelineView);
}
