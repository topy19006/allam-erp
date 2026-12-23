using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة الحضور بالكارت والبصمة.</summary>
public sealed class HrBadgeAttendanceScreen : IScreenRegistration
{
    public string Key => "HrBadgeAttendance";

    public Type ViewType => typeof(HrBadgeAttendanceView);
}
