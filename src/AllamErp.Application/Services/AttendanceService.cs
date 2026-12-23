using AllamErp.Application.Abstractions;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>نتيجة تسجيل حضور/انصراف بمسح الكارت.</summary>
public sealed record AttendanceClockResult(int EmployeeId, string EmployeeName, DateOnly Date, string Kind,
    TimeOnly At, int LateMinutes, decimal OvertimeHours, string Shift, string Device);

/// <summary>سطر حضور يوم.</summary>
public sealed record AttendanceDayRow(int EmployeeId, string Code, string Name, string Department, string Status,
    TimeOnly? CheckIn, TimeOnly? CheckOut, int LateMinutes, decimal OvertimeHours, string Source, string? Device);

public sealed record DailyAttendanceSummary(DateOnly Date, int Present, int Absent, int Late, int MissingCheckout,
    decimal OvertimeHours, IReadOnlyList<AttendanceDayRow> Rows);

/// <summary>
/// القسم ٨ — بند ١٤١ و١٤٢: الحضور بمسح كارت (باركود/QR) أو جهاز بصمة مصرّح،
/// مع منع التسجيل المكرر ومنع جهاز غير مصرّح، والورديات ونسب الإضافي والتقريب.
/// </summary>
public sealed class AttendanceService
{
    private readonly IAppDbContext _db;
    private readonly ICurrentUser _currentUser;
    private readonly IAuditWriter _audit;
    private readonly IClock _clock;
    private readonly SettingsService _settings;

    public AttendanceService(IAppDbContext db, ICurrentUser currentUser, IAuditWriter audit, IClock clock,
        SettingsService settings)
    {
        _db = db;
        _currentUser = currentUser;
        _audit = audit;
        _clock = clock;
        _settings = settings;
    }

    public async Task<Result<AttendanceDevice>> RegisterDeviceAsync(string code, string name, string? location,
        bool isAuthorized = true, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Employees, PermissionAction.Edit))
            return Result.Failure<AttendanceDevice>(new Error("attendance.permission",
                "لا تملك صلاحية إدارة أجهزة الحضور"));
        if (string.IsNullOrWhiteSpace(code))
            return Result.Failure<AttendanceDevice>(new Error("attendance.device.code", "كود الجهاز مطلوب"));

        var normalized = code.Trim().ToUpperInvariant();
        var device = await _db.AttendanceDevices.FirstOrDefaultAsync(d => d.Code == normalized, cancellationToken);
        if (device is null)
        {
            device = new AttendanceDevice { Code = normalized, CreatedAt = _clock.UtcNow };
            _db.AttendanceDevices.Add(device);
        }

        device.Name = string.IsNullOrWhiteSpace(name) ? normalized : name.Trim();
        device.Location = location;
        device.IsAuthorized = isAuthorized;

        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("attendance.device", nameof(AttendanceDevice), device.Id.ToString(),
            newValueJson: $"code={device.Code};authorized={isAuthorized}", cancellationToken: cancellationToken);

        return Result.Success(device);
    }

    public async Task<IReadOnlyList<AttendanceDevice>> DevicesAsync(CancellationToken cancellationToken = default) =>
        await _db.AttendanceDevices.AsNoTracking().OrderBy(d => d.Code).ToListAsync(cancellationToken);

    /// <summary>
    /// تسجيل حضور أو انصراف: الكارت بيحدد العامل، والجهاز لازم يكون مصرّح،
    /// ونفس العامل مايتسجلش مرتين في نفس اللحظة.
    /// </summary>
    public async Task<Result<AttendanceClockResult>> ClockAsync(string badgeCode, string? deviceCode,
        DateOnly? workDate = null, TimeOnly? at = null, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(badgeCode))
            return Result.Failure<AttendanceClockResult>(new Error("attendance.badge", "امسح كارت الموظف الأول"));

        var code = badgeCode.Trim();
        var employee = await _db.Employees
            .FirstOrDefaultAsync(e => !e.IsDeleted && e.BadgeCode == code, cancellationToken);
        if (employee is null)
            return Result.Failure<AttendanceClockResult>(new Error("attendance.badge.unknown",
                $"الكارت «{code}» مش مسجل لأي موظف — راجع كود الكارت في ملف الموظف"));
        if (employee.Status != "active")
            return Result.Failure<AttendanceClockResult>(new Error("attendance.inactive",
                $"الموظف {employee.FullName} مش على رأس العمل ({employee.Status})"));

        // الجهاز: لو الشركة سجلت أجهزة، التسجيل لازم يجي من جهاز مصرّح.
        var devices = await _db.AttendanceDevices.ToListAsync(cancellationToken);
        AttendanceDevice? device = null;
        if (devices.Count > 0)
        {
            if (string.IsNullOrWhiteSpace(deviceCode))
                return Result.Failure<AttendanceClockResult>(new Error("attendance.device.required",
                    "التسجيل لازم يتم من جهاز حضور مصرّح — امسح من البصمة أو جهاز الورشة"));

            var normalized = deviceCode.Trim().ToUpperInvariant();
            device = devices.FirstOrDefault(d => d.Code == normalized);
            if (device is null || !device.IsAuthorized)
                return Result.Failure<AttendanceClockResult>(new Error("attendance.device.unauthorized",
                    $"الجهاز «{deviceCode}» غير مصرّح بتسجيل الحضور"));

            device.LastSeenAt = _clock.UtcNow;
        }

        var date = workDate ?? _clock.Today;
        var now = at ?? TimeOnly.FromDateTime(_clock.UtcNow);

        var shift = await ResolveShiftAsync(employee, cancellationToken);

        var attendance = await _db.Attendance
            .FirstOrDefaultAsync(a => a.EmployeeId == employee.Id && a.WorkDate == date, cancellationToken);

        var isCheckIn = attendance is null || attendance.CheckIn is null;
        if (attendance is not null && attendance.CheckIn is not null && attendance.CheckOut is not null)
            return Result.Failure<AttendanceClockResult>(new Error("attendance.duplicate",
                $"{employee.FullName} مسجل حضوره وانصرافه بالفعل يوم {date:yyyy-MM-dd}"));

        if (attendance is not null && attendance.CheckIn is not null && attendance.CheckOut is null
            && (now - attendance.CheckIn.Value).Duration() < TimeSpan.FromMinutes(1))
            return Result.Failure<AttendanceClockResult>(new Error("attendance.duplicate",
                "نفس الكارت اتقرأ مرتين — التسجيل المكرر ممنوع"));

        if (attendance is null)
        {
            attendance = new Attendance
            {
                EmployeeId = employee.Id,
                WorkDate = date,
                Status = "present",
                Source = "badge",
                DeviceCode = device?.Code
            };
            _db.Attendance.Add(attendance);
        }

        var lateMinutes = 0;
        var overtimeHours = 0m;

        if (isCheckIn)
        {
            attendance.CheckIn = now;
            attendance.Source = "badge";
            attendance.DeviceCode = device?.Code;
            lateMinutes = LateMinutes(shift, now);
            attendance.LateMinutes = lateMinutes;

            if (shift is not null && shift.LateDeductionPerMin > 0m)
                attendance.DeductionAmount = RoundingPolicy.Money(lateMinutes * shift.LateDeductionPerMin);
        }
        else
        {
            attendance.CheckOut = now;
            overtimeHours = OvertimeHours(shift, attendance.CheckIn, now,
                (int)await _settings.GetDecimalAsync(SettingKeys.OvertimeRoundingMinutes, 15m, cancellationToken));
            attendance.OvertimeHours = overtimeHours;
            attendance.OvertimeKind = shift?.Kind == "night" ? "night" : "normal";
        }

        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync(isCheckIn ? "attendance.in" : "attendance.out", nameof(Attendance),
            attendance.Id.ToString(),
            newValueJson: $"employee={employee.Id};date={date:yyyy-MM-dd};at={now:HH:mm};device={device?.Code}",
            cancellationToken: cancellationToken);

        return Result.Success(new AttendanceClockResult(employee.Id, employee.FullName, date,
            isCheckIn ? "in" : "out", now, lateMinutes, overtimeHours, shift?.Name ?? "بدون وردية",
            device?.Code ?? "يدوي"));
    }

    /// <summary>تسجيل يدوي لحالة يوم (غياب/إجازة/مهمة) — بيسجل المصدر يدوي.</summary>
    public async Task<Result> SetStatusAsync(int employeeId, DateOnly date, string status, string? note,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Employees, PermissionAction.Edit))
            return Result.Failure(new Error("attendance.permission", "لا تملك صلاحية تعديل الحضور"));

        var allowed = new[] { "present", "absent", "leave", "mission", "holiday" };
        if (!allowed.Contains(status))
            return Result.Failure(new Error("attendance.status", "حالة الحضور غير معروفة"));

        var employee = await _db.Employees.FirstOrDefaultAsync(e => e.Id == employeeId && !e.IsDeleted,
            cancellationToken);
        if (employee is null) return Result.Failure(new Error("attendance.employee", "الموظف غير موجود"));

        var attendance = await _db.Attendance
            .FirstOrDefaultAsync(a => a.EmployeeId == employeeId && a.WorkDate == date, cancellationToken);
        if (attendance is null)
        {
            attendance = new Attendance { EmployeeId = employeeId, WorkDate = date };
            _db.Attendance.Add(attendance);
        }

        attendance.Status = status;
        attendance.Note = note;
        attendance.Source = "manual";

        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("attendance.status", nameof(Attendance), attendance.Id.ToString(),
            newValueJson: $"status={status}", reason: note, cancellationToken: cancellationToken);

        return Result.Success();
    }

    /// <summary>حضور اليوم: مين حاضر، مين غايب، مين متأخر، ومين نسي يبصم انصراف.</summary>
    public async Task<DailyAttendanceSummary> DayAsync(DateOnly? date = null,
        CancellationToken cancellationToken = default)
    {
        var day = date ?? _clock.Today;

        var employees = await _db.Employees.AsNoTracking().Where(e => !e.IsDeleted && e.Status == "active")
            .Select(e => new { e.Id, e.Code, e.FullName, e.Department }).ToListAsync(cancellationToken);

        var rows = await _db.Attendance.AsNoTracking().Where(a => a.WorkDate == day)
            .ToListAsync(cancellationToken);

        var built = new List<AttendanceDayRow>();
        foreach (var employee in employees)
        {
            var record = rows.FirstOrDefault(r => r.EmployeeId == employee.Id);
            built.Add(new AttendanceDayRow(employee.Id, employee.Code, employee.FullName, employee.Department,
                record?.Status ?? "absent", record?.CheckIn, record?.CheckOut, record?.LateMinutes ?? 0,
                record?.OvertimeHours ?? 0m, record?.Source ?? "none", record?.DeviceCode));
        }

        return new DailyAttendanceSummary(day,
            built.Count(r => r.Status == "present"),
            built.Count(r => r.Status == "absent"),
            built.Count(r => r.LateMinutes > 0),
            built.Count(r => r.CheckIn is not null && r.CheckOut is null),
            RoundingPolicy.Round(built.Sum(r => r.OvertimeHours), 3),
            built.OrderBy(r => r.Department).ThenBy(r => r.Name).ToList());
    }

    private async Task<Shift?> ResolveShiftAsync(Employee employee, CancellationToken cancellationToken)
    {
        if (employee.ShiftId is int shiftId)
        {
            var shift = await _db.Shifts.AsNoTracking().FirstOrDefaultAsync(s => s.Id == shiftId, cancellationToken);
            if (shift is not null) return shift;
        }

        return await _db.Shifts.AsNoTracking().OrderByDescending(s => s.IsDefault).ThenBy(s => s.Id)
            .FirstOrDefaultAsync(cancellationToken);
    }

    private static int LateMinutes(Shift? shift, TimeOnly checkIn)
    {
        if (shift is null) return 0;
        var grace = shift.StartTime.AddMinutes(shift.GraceMinutes);
        if (checkIn <= grace) return 0;

        var late = checkIn - shift.StartTime;
        return Math.Max(0, (int)Math.Round(late.TotalMinutes));
    }

    private static decimal OvertimeHours(Shift? shift, TimeOnly? checkIn, TimeOnly checkOut, int roundingMinutes)
    {
        if (shift is null || checkIn is null) return 0m;

        var shiftEnd = shift.EndTime > shift.StartTime
            ? shift.EndTime
            : shift.EndTime.Add(TimeSpan.FromDays(1));

        var worked = checkOut >= shiftEnd
            ? checkOut - shiftEnd
            : TimeSpan.Zero;

        return PayrollTaxCalculator.RoundOvertimeHours((decimal)worked.TotalHours, roundingMinutes);
    }
}
