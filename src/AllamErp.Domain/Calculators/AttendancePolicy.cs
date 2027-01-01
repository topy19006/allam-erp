using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;

namespace AllamErp.Domain.Calculators;

/// <summary>حالات يوم الحضور المسجلة في <see cref="Attendance.Status"/> — قيم واحدة في كل الشاشات والاستيراد.</summary>
public static class AttendanceStatus
{
    public const string Present = "present";
    public const string Absent = "absent";
    public const string Leave = "leave";
    public const string Mission = "mission";
    public const string Holiday = "holiday";
    public const string Off = "off";

    /// <summary>
    /// مفيش سجل لليوم خالص. **مش حالة بتتسجل** — دي غياب السجل نفسه، وعشان كده مش في <see cref="All"/>
    /// ومش بتتحفظ في قاعدة البيانات. أي شاشة بتعرض يوم الموظف لازم تفرّق بينها وبين «غايب»:
    /// «غايب» يعني حد سجّل غياب، و«بلا سجل» يعني محدش سجّل حاجة — والتانية مش بتتخصم من المرتب،
    /// لأن الخصم على سجل ناقص معناه إن العامل بيخسر فلوس بسبب نسيان حد في الإدارة.
    /// </summary>
    public const string NoRecord = "no_record";

    /// <summary>الحالات اللي بتتسجّل فعلًا في <c>Attendance.Status</c>.</summary>
    public static readonly string[] All = { Present, Absent, Leave, Mission, Holiday, Off };

    public static string Label(string? status) => status switch
    {
        Absent => "غايب",
        NoRecord => "بلا سجل",
        Leave => "إجازة",
        Mission => "مهمة خارجية",
        Holiday => "عطلة",
        Off => "راحة",
        _ => "حاضر"
    };

    /// <summary>الغياب اللي بيتخصم في المسير: غياب بدون إذن بس. الإجازة والعطلة والراحة مش غياب.</summary>
    public static bool CountsAsAbsence(string? status) => status == Absent;

    /// <summary>يوم بيتحسب شغل فعلي — بيتقاس عليه الإضافي والانصراف المبكر.</summary>
    public static bool CountsAsWorked(string? status) => status is Present or Mission;
}

/// <summary>
/// قواعد الحضور اليومية: التأخير والانصراف المبكر والإضافي وأساس أيام الشهر.
/// كل الشاشات والاستيراد والمسير بيقروا من هنا، فمفيش حسابين لنفس الرقم.
/// </summary>
public static class AttendancePolicy
{
    /// <summary>
    /// دقايق التأخير: سماح الوردية بيلغي الخصم جوه أول دقايق، وبعد السماح التأخير بيتحسب
    /// من ميعاد بداية الوردية (مش من آخر السماح) — نفس اللي بيحسبه تسجيل الكارت.
    /// </summary>
    public static int LateMinutes(Shift? shift, TimeOnly? checkIn) =>
        shift is null ? 0 : LateMinutes(shift.StartTime, shift.GraceMinutes, checkIn);

    public static int LateMinutes(TimeOnly shiftStart, int graceMinutes, TimeOnly? checkIn)
    {
        if (checkIn is null) return 0;

        var graceEnd = shiftStart.ToTimeSpan().Add(TimeSpan.FromMinutes(Math.Max(0, graceMinutes)));
        if (checkIn.Value.ToTimeSpan() <= graceEnd) return 0;

        var late = (checkIn.Value.ToTimeSpan() - shiftStart.ToTimeSpan()).TotalMinutes;
        var rounded = (int)Math.Round(late);
        return rounded <= 0 ? 0 : rounded;
    }

    /// <summary>دقايق الانصراف المبكر قبل نهاية الوردية. الانصراف بعد الميعاد = صفر (وده إضافي).</summary>
    public static int EarlyLeaveMinutes(Shift? shift, TimeOnly? checkOut) =>
        shift is null ? 0 : EarlyLeaveMinutes(shift.StartTime, shift.EndTime, checkOut);

    public static int EarlyLeaveMinutes(TimeOnly shiftStart, TimeOnly shiftEnd, TimeOnly? checkOut)
    {
        if (checkOut is null) return 0;

        var start = shiftStart.ToTimeSpan();
        var end = shiftEnd.ToTimeSpan();
        if (end <= start) end = end.Add(TimeSpan.FromDays(1)); // وردية ليلية بتخلص بعد نص الليل

        var at = checkOut.Value.ToTimeSpan();
        if (at < start) at = at.Add(TimeSpan.FromDays(1)); // انصراف بعد نص الليل

        var early = (end - at).TotalMinutes;
        return early <= 0 ? 0 : (int)Math.Round(early);
    }

    /// <summary>ساعات الإضافي بعد نهاية الوردية، مقرّبة لنفس خطوة الإعدادات اللي المسير بيستخدمها.</summary>
    public static decimal OvertimeHours(Shift? shift, TimeOnly? checkIn, TimeOnly? checkOut, int roundingMinutes)
    {
        if (shift is null || checkIn is null || checkOut is null) return 0m;

        var start = shift.StartTime.ToTimeSpan();
        var end = shift.EndTime.ToTimeSpan();
        if (end <= start) end = end.Add(TimeSpan.FromDays(1));

        var at = checkOut.Value.ToTimeSpan();
        if (at < start) at = at.Add(TimeSpan.FromDays(1));

        var extra = at - end;
        if (extra <= TimeSpan.Zero) return 0m;

        return PayrollTaxCalculator.RoundOvertimeHours((decimal)extra.TotalHours, roundingMinutes);
    }

    /// <summary>خصم التأخير بالدقيقة حسب الوردية (٠ لو الوردية مش بتخصم بالدقيقة).</summary>
    public static decimal LateDeduction(Shift? shift, int lateMinutes)
    {
        if (shift is null || lateMinutes <= 0 || shift.LateDeductionPerMin <= 0m) return 0m;
        return RoundingPolicy.Money(lateMinutes * shift.LateDeductionPerMin);
    }

    /// <summary>دقايق الشغل الفعلية بين الحضور والانصراف (بتتخطى نص الليل).</summary>
    public static int WorkedMinutes(TimeOnly? checkIn, TimeOnly? checkOut)
    {
        if (checkIn is null || checkOut is null) return 0;
        var span = checkOut.Value.ToTimeSpan() - checkIn.Value.ToTimeSpan();
        if (span < TimeSpan.Zero) span = span.Add(TimeSpan.FromDays(1));
        return (int)Math.Round(span.TotalMinutes);
    }

    /// <summary>
    /// أيام العمل الفعلية في الشهر = أيام الشهر ناقص يوم الراحة الأسبوعي من الإعدادات.
    /// weekendDay: ٠ = الأحد … ٥ = الجمعة … ٦ = السبت، وأي رقم برّه المدى معناه مفيش راحة أسبوعية.
    /// </summary>
    public static int WorkingDaysInMonth(int year, int month, int weekendDay)
    {
        if (month is < 1 or > 12) throw new ArgumentOutOfRangeException(nameof(month));
        var days = DateTime.DaysInMonth(year, month);
        if (weekendDay is < 0 or > 6) return days;

        var working = 0;
        for (var day = 1; day <= days; day++)
        {
            if ((int)new DateTime(year, month, day).DayOfWeek != weekendDay) working++;
        }

        return working;
    }
}
