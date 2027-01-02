using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>أنواع الإجازات — نفس القيم اللي بتتخزن في LeaveRequest.LeaveType.</summary>
public static class LeaveTypes
{
    public const string Annual = "annual";
    public const string Sick = "sick";
    public const string Unpaid = "unpaid";
    public const string Casual = "casual";

    public static readonly string[] All = { Annual, Sick, Unpaid, Casual };

    public static string Label(string? type) => type switch
    {
        Sick => "مرضية",
        Unpaid => "بدون أجر",
        Casual => "عارضة",
        _ => "سنوية"
    };

    /// <summary>النوع اللي بياخد من رصيد مكتوب في جدول الأرصدة (السنوية بس حاليًا).</summary>
    public static bool UsesStoredBalance(string? type) => type == Annual;

    /// <summary>النوع اللي ليه سقف من الإعدادات (المرضية).</summary>
    public static bool UsesSettingEntitlement(string? type) => type == Sick;
}

/// <summary>
/// نتيجة ترحيل الإجازات: اللي اترحّل، واللي اتخطى وليه. رقم واحد («رحّل ٩») بيخفي
/// إن فيه اتنين مالهمش رصيد مسجل — والاتنين لازم يبانوا.
/// </summary>
public sealed record LeaveCarryForwardResult(int Carried, IReadOnlyList<string> SkippedNames)
{
    public int Skipped => SkippedNames.Count;
}

public sealed record LeaveBalanceRow(int EmployeeId, string Code, string Name, int Year, decimal Entitlement,
    decimal Carried, decimal Used, decimal Available);

public sealed record LeaveRequestRow(int Id, int EmployeeId, string Name, string LeaveType, DateOnly FromDate,
    DateOnly ToDate, int Days, string Status);

/// <summary>رصيد كل نوع إجازة لموظف في سنة: السنوية من جدول الأرصدة، والمرضية سقفها من الإعدادات.</summary>
public sealed record LeaveTypeBalanceRow(int EmployeeId, string Code, string Name, int Year,
    decimal AnnualEntitlement, decimal AnnualCarried, decimal AnnualUsed, decimal AnnualAvailable,
    decimal SickEntitlement, decimal SickUsed, decimal? SickAvailable, decimal UnpaidUsed, decimal CasualUsed,
    int PendingDays);

/// <summary>
/// القسم ٨ — بند ١٤٣: أرصدة الإجازات وخصمها عند الموافقة، وترحيل الحد الأقصى للسنة الجديدة.
/// السنوية بتتخصم من جدول الأرصدة، والمرضية بسقف من الإعدادات (٠ = بدون سقف مسجل)،
/// والبدون أجر والعارضة بيتسجلوا أيام مستخدمة بدون رصيد.
/// </summary>
public sealed class LeaveService
{
    private readonly IAppDbContext _db;
    private readonly ICurrentUser _currentUser;
    private readonly IAuditWriter _audit;
    private readonly IClock _clock;
    private readonly SettingsService _settings;

    public LeaveService(IAppDbContext db, ICurrentUser currentUser, IAuditWriter audit, IClock clock,
        SettingsService settings)
    {
        _db = db;
        _currentUser = currentUser;
        _audit = audit;
        _clock = clock;
        _settings = settings;
    }

    /// <summary>رصيد الموظف في سنة — بيتعمل تلقائيًا بالمستحق من الإعدادات أول مرة.</summary>
    public async Task<LeaveBalance> EnsureBalanceAsync(int employeeId, int year,
        CancellationToken cancellationToken = default)
    {
        var (balance, created) = await EnsureBalanceCoreAsync(employeeId, year, cancellationToken);
        if (created) await _db.SaveChangesAsync(cancellationToken);
        return balance;
    }

    /// <summary>
    /// نفس ضمان الرصيد بس من غير حفظ — للمستدعي اللي بيلف على كل الموظفين وبيحفظ مرة واحدة.
    /// بيرجّع كمان إذا كان الرصيد جديد، عشان اللي بيحسب يعرف إنه اتضاف.
    /// </summary>
    private async Task<(LeaveBalance Balance, bool Created)> EnsureBalanceCoreAsync(int employeeId, int year,
        CancellationToken cancellationToken)
    {
        var balance = await _db.LeaveBalances
            .FirstOrDefaultAsync(b => b.EmployeeId == employeeId && b.Year == year, cancellationToken);
        if (balance is not null) return (balance, false);

        var entitlement = await _settings.GetDecimalAsync(SettingKeys.AnnualLeaveDays, 0m, cancellationToken);
        balance = new LeaveBalance
        {
            EmployeeId = employeeId,
            Year = year,
            EntitlementDays = RoundingPolicy.Round(entitlement, 2),
            CarriedDays = 0m,
            UsedDays = 0m
        };

        _db.LeaveBalances.Add(balance);
        return (balance, true);
    }

    /// <summary>طلب إجازة جديد — بيرجع الطلب بحالة pending لحد الموافقة.</summary>
    public async Task<Result<LeaveRequest>> RequestAsync(int employeeId, string leaveType, DateOnly fromDate,
        DateOnly toDate, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Employees, PermissionAction.Create))
            return Result.Failure<LeaveRequest>(new Error("leave.permission", "لا تملك صلاحية تسجيل إجازة"));
        if (toDate < fromDate)
            return Result.Failure<LeaveRequest>(new Error("leave.dates", "تاريخ النهاية قبل البداية"));

        var type = string.IsNullOrWhiteSpace(leaveType) ? LeaveTypes.Annual : leaveType.Trim();
        if (!LeaveTypes.All.Contains(type))
            return Result.Failure<LeaveRequest>(new Error("leave.type", "نوع الإجازة غير معروف"));

        var employee = await _db.Employees.AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == employeeId && !e.IsDeleted, cancellationToken);
        if (employee is null) return Result.Failure<LeaveRequest>(new Error("leave.employee", "الموظف غير موجود"));

        // طلب متداخل مع طلب تاني لنفس الموظف بيضاعف الأيام — بنمنعه من الأول.
        var overlap = await _db.LeaveRequests.AsNoTracking().AnyAsync(r =>
            r.EmployeeId == employeeId && r.Status != "rejected" && r.Status != "cancelled"
            && r.FromDate <= toDate && r.ToDate >= fromDate, cancellationToken);
        if (overlap)
            return Result.Failure<LeaveRequest>(new Error("leave.overlap",
                $"{employee.FullName} عنده طلب إجازة في نفس الفترة بالفعل"));

        var days = toDate.DayNumber - fromDate.DayNumber + 1;
        var request = new LeaveRequest
        {
            EmployeeId = employeeId,
            LeaveType = type,
            FromDate = fromDate,
            ToDate = toDate,
            Days = days,
            Status = "pending"
        };

        _db.LeaveRequests.Add(request);
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync("leave.request", nameof(LeaveRequest), request.Id.ToString(),
            newValueJson: $"employee={employeeId};type={request.LeaveType};days={days}",
            cancellationToken: cancellationToken);

        return Result.Success(request);
    }

    /// <summary>الموافقة على الإجازة: بتخصم من الرصيد حسب النوع، وممنوعة لو الرصيد مايكفيش.</summary>
    public async Task<Result> ApproveAsync(int requestId, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Employees, PermissionAction.Edit))
            return Result.Failure(new Error("leave.permission", "لا تملك صلاحية اعتماد الإجازات"));

        var request = await _db.LeaveRequests.FirstOrDefaultAsync(r => r.Id == requestId, cancellationToken);
        if (request is null) return Result.Failure(new Error("leave.missing", "طلب الإجازة غير موجود"));
        if (request.Status != "pending")
            return Result.Failure(new Error("leave.done", "الطلب تم اعتماده أو رفضه بالفعل"));

        if (LeaveTypes.UsesStoredBalance(request.LeaveType))
        {
            var balance = await EnsureBalanceAsync(request.EmployeeId, request.FromDate.Year, cancellationToken);

            // «مفيش رصيد متسجل» حاجة، و«الرصيد صفر» حاجة تانية. الأول سببه إعداد ناقص
            // والرسالة لازم تقول يتعمل إيه، مش «الرصيد غير كافٍ» اللي بيلبس المستخدم.
            if (balance.EntitlementDays <= 0m)
                return Result.Failure(new Error("leave.balance.missing",
                    "مفيش رصيد إجازات سنوية متسجل للموظف — سجّله من شاشة الموظف الأول"));

            if (balance.AvailableDays < request.Days)
                return Result.Failure(new Error("leave.balance",
                    $"رصيد الإجازات المتاح {(balance.AvailableDays).ToString("N1", CultureInfo.InvariantCulture)} يوم والمطلوب {request.Days} يوم"));

            balance.UsedDays = RoundingPolicy.Round(balance.UsedDays + request.Days, 2);
        }
        else if (LeaveTypes.UsesSettingEntitlement(request.LeaveType))
        {
            var entitlement = await _settings.GetDecimalAsync(SettingKeys.SickLeaveDays, 0m, cancellationToken);
            if (entitlement > 0m)
            {
                var used = await UsedDaysAsync(request.EmployeeId, request.LeaveType, request.FromDate.Year,
                    cancellationToken);
                if (used + request.Days > entitlement)
                    return Result.Failure(new Error("leave.balance",
                        $"سقف الإجازة المرضية {(entitlement).ToString("N0", CultureInfo.InvariantCulture)} يوم، المستخدم {(used).ToString("N0", CultureInfo.InvariantCulture)}، والمطلوب {request.Days}"));
            }
        }

        request.Status = "approved";
        request.ApprovedByUserId = _currentUser.UserId;

        // أيام الإجازة بتتسجل في الحضور كإجازة مش غياب.
        var marker = LeaveMarker(request.LeaveType);
        for (var day = request.FromDate; day <= request.ToDate; day = day.AddDays(1))
        {
            var attendance = await _db.Attendance
                .FirstOrDefaultAsync(a => a.EmployeeId == request.EmployeeId && a.WorkDate == day, cancellationToken);
            if (attendance is null)
            {
                _db.Attendance.Add(new Attendance
                {
                    EmployeeId = request.EmployeeId,
                    WorkDate = day,
                    Status = "leave",
                    Source = "manual",
                    Note = marker
                });
            }
            else if (attendance.Status == "absent")
            {
                // الغياب اللي بيتحوّل لإجازة بيتكتب على السطر إنه كان غياب، عشان إلغاء الطلب
                // يرجّعه غياب زي ما كان. قبل كده الإلغاء كان بيمسح السطر خالص، فغياب مسجّل
                // بيد الاعتماد كان يختفي والخصم يسقط من المسير من غير ما حد ياخد باله.
                attendance.Status = AttendanceStatus.Leave;
                attendance.Note = PreviousStatusMarker(marker, AttendanceStatus.Absent);
            }
        }

        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("leave.approve", nameof(LeaveRequest), request.Id.ToString(),
            newValueJson: $"status=approved;type={request.LeaveType};days={request.Days}",
            cancellationToken: cancellationToken);

        return Result.Success();
    }

    public async Task<Result> RejectAsync(int requestId, string reason, CancellationToken cancellationToken = default)
    {
        var request = await _db.LeaveRequests.FirstOrDefaultAsync(r => r.Id == requestId, cancellationToken);
        if (request is null) return Result.Failure(new Error("leave.missing", "طلب الإجازة غير موجود"));
        if (request.Status != "pending")
            return Result.Failure(new Error("leave.done", "الطلب تم اعتماده أو رفضه بالفعل"));

        request.Status = "rejected";
        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("leave.reject", nameof(LeaveRequest), request.Id.ToString(),
            newValueJson: "status=rejected", reason: reason, cancellationToken: cancellationToken);

        return Result.Success();
    }

    /// <summary>
    /// إلغاء طلب معلّق أو معتمد: المعتمد بيرجّع أيامه للرصيد وبينضّف أيام الإجازة من الحضور
    /// (الأيام اللي اتكتبت بنفس علامة الطلب بس — أي تسجيل يدوي تاني مابيتلمسش).
    /// </summary>
    public async Task<Result> CancelAsync(int requestId, string reason, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Employees, PermissionAction.Edit))
            return Result.Failure(new Error("leave.permission", "لا تملك صلاحية إلغاء الإجازات"));

        var request = await _db.LeaveRequests.FirstOrDefaultAsync(r => r.Id == requestId, cancellationToken);
        if (request is null) return Result.Failure(new Error("leave.missing", "طلب الإجازة غير موجود"));
        if (request.Status is "rejected" or "cancelled")
            return Result.Failure(new Error("leave.done", "الطلب مرفوض أو ملغي بالفعل"));

        if (request.Status == "approved")
        {
            if (LeaveTypes.UsesStoredBalance(request.LeaveType))
            {
                var balance = await _db.LeaveBalances.FirstOrDefaultAsync(b =>
                    b.EmployeeId == request.EmployeeId && b.Year == request.FromDate.Year, cancellationToken);
                if (balance is not null)
                    balance.UsedDays = RoundingPolicy.Round(Math.Max(0m, balance.UsedDays - request.Days), 2);
            }

            var markers = new[] { LeaveMarker(request.LeaveType), $"إجازة {request.LeaveType}" };
            var rows = await _db.Attendance
                .Where(a => a.EmployeeId == request.EmployeeId && a.WorkDate >= request.FromDate
                            && a.WorkDate <= request.ToDate && a.Status == "leave")
                .ToListAsync(cancellationToken);
            foreach (var row in rows)
            {
                if (row.Note is null) continue;

                var note = row.Note;
                var previous = PreviousStatusOf(ref note);
                if (!markers.Contains(note)) continue;

                // اليوم اللي كان مسجّل غياب قبل الإجازة بيرجع غياب — السطر بيتشال بس لو كان
                // أصله «إجازة» من غير سجل قبله (وقتها مفيش حاجة ترجع).
                if (previous is not null && AttendanceStatus.All.Contains(previous))
                {
                    row.Status = previous;
                    row.Note = null;
                }
                else
                {
                    _db.Attendance.Remove(row);
                }
            }
        }

        request.Status = "cancelled";
        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("leave.cancel", nameof(LeaveRequest), request.Id.ToString(),
            newValueJson: $"status=cancelled;type={request.LeaveType};days={request.Days}", reason: reason,
            cancellationToken: cancellationToken);

        return Result.Success();
    }

    /// <summary>أرصدة الإجازات لكل الموظفين في سنة (السنوية — للتوافق مع شاشة أرصدة الإجازات).</summary>
    public async Task<IReadOnlyList<LeaveBalanceRow>> BalancesAsync(int year,
        CancellationToken cancellationToken = default)
    {
        var employees = await _db.Employees.AsNoTracking().Where(e => !e.IsDeleted && e.Status == "active")
            .Select(e => new { e.Id, e.Code, e.FullName }).ToListAsync(cancellationToken);

        var balances = await _db.LeaveBalances.AsNoTracking().Where(b => b.Year == year)
            .ToListAsync(cancellationToken);

        return employees.Select(e =>
        {
            var balance = balances.FirstOrDefault(b => b.EmployeeId == e.Id);
            return new LeaveBalanceRow(e.Id, e.Code, e.FullName, year,
                balance?.EntitlementDays ?? 0m, balance?.CarriedDays ?? 0m, balance?.UsedDays ?? 0m,
                balance?.AvailableDays ?? 0m);
        }).OrderBy(r => r.Name).ToList();
    }

    /// <summary>رصيد كل نوع إجازة لكل موظف في سنة — شاشة الأرصدة بتقرأ من هنا.</summary>
    public async Task<IReadOnlyList<LeaveTypeBalanceRow>> BalanceSheetAsync(int year,
        CancellationToken cancellationToken = default)
    {
        var employees = await _db.Employees.AsNoTracking().Where(e => !e.IsDeleted && e.Status == "active")
            .OrderBy(e => e.FullName).Select(e => new { e.Id, e.Code, e.FullName }).ToListAsync(cancellationToken);

        var balances = await _db.LeaveBalances.AsNoTracking().Where(b => b.Year == year)
            .ToListAsync(cancellationToken);

        var yearStart = new DateOnly(year, 1, 1);
        var yearEnd = new DateOnly(year, 12, 31);
        var requests = await _db.LeaveRequests.AsNoTracking()
            .Where(r => r.FromDate <= yearEnd && r.ToDate >= yearStart).ToListAsync(cancellationToken);

        var sickEntitlement = await _settings.GetDecimalAsync(SettingKeys.SickLeaveDays, 0m, cancellationToken);

        return employees.Select(employee =>
        {
            var mine = requests.Where(r => r.EmployeeId == employee.Id).ToList();
            var approved = mine.Where(r => r.Status == "approved").ToList();
            var balance = balances.FirstOrDefault(b => b.EmployeeId == employee.Id);

            decimal DaysOf(string type) => approved.Where(r => r.LeaveType == type).Sum(r => r.Days);

            var sickUsed = DaysOf(LeaveTypes.Sick);
            var sickAvailable = sickEntitlement > 0m
                ? RoundingPolicy.Round(Math.Max(0m, sickEntitlement - sickUsed), 2)
                : (decimal?)null;

            return new LeaveTypeBalanceRow(employee.Id, employee.Code, employee.FullName, year,
                balance?.EntitlementDays ?? 0m, balance?.CarriedDays ?? 0m, balance?.UsedDays ?? 0m,
                balance?.AvailableDays ?? 0m,
                sickEntitlement, sickUsed, sickAvailable,
                DaysOf(LeaveTypes.Unpaid), DaysOf(LeaveTypes.Casual),
                mine.Where(r => r.Status == "pending").Sum(r => r.Days));
        }).ToList();
    }

    /// <summary>
    /// حفظ سقف الإجازة من الإعدادات: السنوية بتحرّك أرصدة السنة الحالية اللي لسه مااتعدلتش يدويًا
    /// (اللي ليها ملاحظة تعديل بتسيبها زي ما هي)، والمرضية سقف بيتقارن بيه عند الموافقة.
    /// </summary>
    public async Task<Result> SetEntitlementAsync(string leaveType, decimal days, int year,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Employees, PermissionAction.Edit))
            return Result.Failure(new Error("leave.permission", "لا تملك صلاحية تعديل الأرصدة"));
        if (days < 0m || days > 366m)
            return Result.Failure(new Error("leave.days", "عدد الأيام لازم يكون بين 0 و366"));

        var key = leaveType switch
        {
            LeaveTypes.Annual => SettingKeys.AnnualLeaveDays,
            LeaveTypes.Sick => SettingKeys.SickLeaveDays,
            _ => null
        };
        if (key is null)
            return Result.Failure(new Error("leave.type", "النوع ده ملهوش رصيد محدد"));

        await _settings.SetAsync(key, RoundingPolicy.Round(days, 2)
            .ToString(System.Globalization.CultureInfo.InvariantCulture), cancellationToken);

        var updated = 0;
        if (leaveType == LeaveTypes.Annual)
        {
            var balances = await _db.LeaveBalances.Where(b => b.Year == year).ToListAsync(cancellationToken);
            foreach (var balance in balances.Where(b => string.IsNullOrWhiteSpace(b.Note)))
            {
                balance.EntitlementDays = RoundingPolicy.Round(days, 2);
                updated++;
            }
        }

        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("leave.entitlement", nameof(LeaveBalance), year.ToString(),
            newValueJson: $"type={leaveType};days={days};synced={updated}", cancellationToken: cancellationToken);

        return Result.Success();
    }

    /// <summary>
    /// ترحيل الإجازات للسنة الجديدة: المتبقي بيترحّل بحد أقصى من الإعدادات،
    /// والباقي بيتصفّر — الترحيل بيتشغّل مرة واحدة لكل موظف في السنة.
    /// </summary>
    public async Task<Result<LeaveCarryForwardResult>> CarryForwardAsync(int fromYear, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Employees, PermissionAction.Edit))
            return Result.Failure<LeaveCarryForwardResult>(new Error("leave.permission", "لا تملك صلاحية ترحيل الإجازات"));

        var maxCarry = await _settings.GetDecimalAsync(SettingKeys.MaxCarryForwardDays, 10m, cancellationToken);
        var entitlement = await _settings.GetDecimalAsync(SettingKeys.AnnualLeaveDays, 0m, cancellationToken);

        var employees = await _db.Employees.Where(e => !e.IsDeleted && e.Status == "active")
            .ToListAsync(cancellationToken);
        if (employees.Count == 0)
            {
                return Result.Failure<LeaveCarryForwardResult>(new Error("leave.employees", "لا يوجد موظفون نشطون"));
            }

        var carried = 0;
        var skipped = new List<string>();
        foreach (var employee in employees)
        {
            // الرصيد الجديد بيتضاف من غير حفظ، والحفظ واحد في آخر الترحيل بدل مرة لكل موظف.
            var (current, _) = await EnsureBalanceCoreAsync(employee.Id, fromYear, cancellationToken);

            // رصيد السنة اللي فاتت مش مسجل ⇒ مفيش حاجة تترحّل. بنتخطى الموظف بدل ما نكتبله
            // «رحّل 0 يوم» — الصفر ادعاء بحقيقة، وغياب الرصيد حاجة تانية خالص.
            if (current.EntitlementDays <= 0m)
            {
                skipped.Add(employee.FullName);
                continue;
            }

            var remaining = RoundingPolicy.Round(current.EntitlementDays + current.CarriedDays - current.UsedDays, 2);
            var carry = remaining <= 0m ? 0m : Math.Min(remaining, Math.Max(0m, maxCarry));

            var next = await _db.LeaveBalances
                .FirstOrDefaultAsync(b => b.EmployeeId == employee.Id && b.Year == fromYear + 1, cancellationToken);
            if (next is null)
            {
                next = new LeaveBalance
                {
                    EmployeeId = employee.Id,
                    Year = fromYear + 1,
                    EntitlementDays = RoundingPolicy.Round(entitlement, 2),
                    CarriedDays = RoundingPolicy.Round(carry, 2),
                    UsedDays = 0m,
                    Note = $"مرحّل من {fromYear}"
                };
                _db.LeaveBalances.Add(next);
                carried++;
            }
            else
            {
                next.CarriedDays = RoundingPolicy.Round(carry, 2);
                next.Note = $"مرحّل من {fromYear}";
                carried++;
            }
        }

        // كلهم متخطّيين: مفيش ترحيل حصل فعلًا — رسالة واحدة تقول السبب بدل «رحّل 0».
        if (carried == 0 && skipped.Count > 0)
        {
            return Result.Failure<LeaveCarryForwardResult>(new Error("leave.carryForward.empty",
                "مفيش موظف عنده رصيد سنة مسجل — سجّل الأرصدة من شاشة الموظفين الأول"));
        }

        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("leave.carryForward", nameof(LeaveBalance), fromYear.ToString(),
            newValueJson: $"to={fromYear + 1};employees={carried};skipped={skipped.Count};maxCarry={maxCarry}",
            cancellationToken: cancellationToken);

        return Result.Success(new LeaveCarryForwardResult(carried, skipped));
    }

    /// <summary>تعديل رصيد يدوي بسبب مسجّل (تعيين موظف جديد أو تصحيح).</summary>
    public async Task<Result<LeaveBalance>> AdjustAsync(int employeeId, int year, decimal? entitlement,
        decimal? carried, string reason, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Employees, PermissionAction.Edit))
            return Result.Failure<LeaveBalance>(new Error("leave.permission", "لا تملك صلاحية تعديل الأرصدة"));
        if (string.IsNullOrWhiteSpace(reason))
            return Result.Failure<LeaveBalance>(new Error("leave.reason", "سبب تعديل الرصيد مطلوب"));

        var balance = await EnsureBalanceAsync(employeeId, year, cancellationToken);
        if (entitlement is not null) balance.EntitlementDays = RoundingPolicy.Round(entitlement.Value, 2);
        if (carried is not null) balance.CarriedDays = RoundingPolicy.Round(carried.Value, 2);
        balance.Note = reason.Trim();

        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("leave.adjust", nameof(LeaveBalance), balance.Id.ToString(),
            newValueJson: $"entitlement={balance.EntitlementDays};carried={balance.CarriedDays}", reason: reason,
            cancellationToken: cancellationToken);

        return Result.Success(balance);
    }

    public async Task<IReadOnlyList<LeaveRequestRow>> RequestsAsync(int year,
        CancellationToken cancellationToken = default)
    {
        var yearStart = new DateOnly(year, 1, 1);
        var yearEnd = new DateOnly(year, 12, 31);

        var rows = await (
            from request in _db.LeaveRequests.AsNoTracking()
            join employee in _db.Employees on request.EmployeeId equals employee.Id
            where request.FromDate <= yearEnd && request.ToDate >= yearStart
            orderby request.FromDate descending
            select new { request, employee.FullName }).ToListAsync(cancellationToken);

        return rows.Select(r => new LeaveRequestRow(r.request.Id, r.request.EmployeeId, r.FullName,
            r.request.LeaveType, r.request.FromDate, r.request.ToDate, r.request.Days, r.request.Status)).ToList();
    }

    private async Task<decimal> UsedDaysAsync(int employeeId, string leaveType, int year,
        CancellationToken cancellationToken)
    {
        var yearStart = new DateOnly(year, 1, 1);
        var yearEnd = new DateOnly(year, 12, 31);
        return await _db.LeaveRequests.AsNoTracking()
            .Where(r => r.EmployeeId == employeeId && r.LeaveType == leaveType && r.Status == "approved"
                        && r.FromDate <= yearEnd && r.ToDate >= yearStart)
            .SumAsync(r => (decimal?)r.Days, cancellationToken) ?? 0m;
    }

    private static string LeaveMarker(string leaveType) => $"إجازة {LeaveTypes.Label(leaveType)}";

    /// <summary>علامة الحالة اللي كانت على اليوم قبل الإجازة — بتتكتب في آخر ملاحظة سطر الحضور.</summary>
    private const string PreviousStatusSeparator = " | كان: ";

    private static string PreviousStatusMarker(string marker, string previousStatus) =>
        marker + PreviousStatusSeparator + previousStatus;

    /// <summary>بتشيل جزء «كان: …» من الملاحظة وترجّعه، وتسيب الملاحظة الأصلية في <paramref name="note"/>.</summary>
    private static string? PreviousStatusOf(ref string note)
    {
        var separator = note.IndexOf(PreviousStatusSeparator, StringComparison.Ordinal);
        if (separator < 0) return null;

        var previous = note[(separator + PreviousStatusSeparator.Length)..].Trim();
        note = note[..separator];
        return previous;
    }
}
