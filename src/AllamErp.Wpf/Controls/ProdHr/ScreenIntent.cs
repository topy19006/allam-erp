namespace AllamErp.Wpf.Controls.ProdHr;

/// <summary>
/// نية انتقال بين شاشتين: شارة «الغياب النهارده» في هيدر الموظفين بتفتح شاشة الحضور
/// مفلترة على الغايبين. النية بتتقرأ مرة واحدة وتتشال.
/// </summary>
public static class ScreenIntent
{
    private static bool _attendanceAbsentOnly;

    public static void RequestAttendanceAbsent() => _attendanceAbsentOnly = true;

    public static bool TakeAttendanceAbsent()
    {
        if (!_attendanceAbsentOnly) return false;
        _attendanceAbsentOnly = false;
        return true;
    }
}
