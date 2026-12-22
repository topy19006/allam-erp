using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة الحضور والانصراف والورديات (الموظفون).</summary>
public sealed class AttendanceScreen : IScreenRegistration
{
    public string Key => "Attendance";

    public Type ViewType => typeof(AttendanceView);
}
