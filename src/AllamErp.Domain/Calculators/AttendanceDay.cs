namespace AllamErp.Domain.Calculators;

/// <summary>
/// قاعدة حضور اليوم الواحدة — قبل كده كانت في مكانين بقاعدتين:
/// <list type="bullet">
/// <item><c>AttendanceService.DayAsync</c>: الموظف اللي **مالوش صف** حضور بيتحسب **غايب**
/// (والإجمالي = الموظفين النشطين).</item>
/// <item><c>ReportsInsightsService</c> (مؤشرات الورشة): كان بيعدّ **الصفوف المكتوبة** بس،
/// فسيدر فيه ١١ صف غياب ومفيش صف حضور طلّع «حاضرين 0 / 11» وشاشة الموظفين طلّعت «١ حاضر من ١٢».</item>
/// </list>
/// القاعدة هنا: **الغياب هو الأصل**، والحضور لازم يتكتب.
/// </summary>
public static class AttendanceDay
{
    /// <summary>حالات بتتحسب حضور. «متأخر» حضور، و«مأمورية» حضور.</summary>
    public static bool CountsAsPresent(string? status) =>
        status is "present" or "late" or "mission";

    /// <summary>الحاضرون: عدد الحالات المسجّلة اللي بتتحسب حضور.</summary>
    public static int Present(IEnumerable<string?> recordedStatuses) =>
        recordedStatuses.Count(CountsAsPresent);

    /// <summary>الغائبون: الموظف النشط اللي مالوش صف حضور = غايب.</summary>
    public static int Absent(int activeEmployees, IEnumerable<string?> recordedStatuses) =>
        Math.Max(0, activeEmployees - Present(recordedStatuses));
}
