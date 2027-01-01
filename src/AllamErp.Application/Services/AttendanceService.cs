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

/// <summary>سطر حضور يوم — بيتبني من نفس القواعد اللي المسير بيمشي عليها.</summary>
public sealed record AttendanceDayRow(int EmployeeId, string Code, string Name, string Department, string Status,
    TimeOnly? CheckIn, TimeOnly? CheckOut, int LateMinutes, decimal OvertimeHours, string Source, string? Device,
    int EarlyLeaveMinutes = 0, decimal LateDeduction = 0m, string ShiftName = "");

public sealed record DailyAttendanceSummary(DateOnly Date, int Present, int Absent, int Late, int MissingCheckout,
    decimal OvertimeHours, IReadOnlyList<AttendanceDayRow> Rows, int EarlyLeave = 0, decimal LateDeduction = 0m,
    int NoRecord = 0);

/// <summary>سطر تعديل يدوي ليوم عامل: الحالة والتوقيتات والملاحظة.</summary>
public sealed record AttendanceEntry(int EmployeeId, string Status, TimeOnly? CheckIn, TimeOnly? CheckOut,
    string? Note);

/// <summary>معاينة خصم شهر كامل: غياب وتأخير وانصراف مبكر وأساس اليوم من قواعد المسير.</summary>
public sealed record AttendanceMonthRow(int EmployeeId, string Code, string Name, string PayType,
    decimal MonthlySalary, int AbsentDays, int LateDays, int LateMinutes, int EarlyLeaveMinutes,
    decimal OvertimeHours, int BasisDays, decimal DayRate, decimal AbsenceDeduction, decimal LateDeduction,
    decimal ExpectedDeduction);

public sealed record AttendanceMonthPreview(string Month, string Basis, string BasisLabel, int DaysInMonth,
    int WorkingDays, IReadOnlyList<AttendanceMonthRow> Rows);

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
    private readonly PayrollService _payroll;

    public AttendanceService(IAppDbContext db, ICurrentUser currentUser, IAuditWriter audit, IClock clock,
        SettingsService settings, PayrollService payroll)
    {
        _db = db;
        _currentUser = currentUser;
        _audit = audit;
        _clock = clock;
        _settings = settings;
        _payroll = payroll;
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
        if (date > _clock.Today)
            return Result.Failure<AttendanceClockResult>(new Error("attendance.future",
                $"مينفعش تسجل حضور بتاريخ مستقبلي ({date:dd/MM/yyyy}) — النهاردة {_clock.Today:dd/MM/yyyy}"));

        var now = at ?? TimeOnly.FromDateTime(_clock.UtcNow);

        var shift = await ResolveShiftAsync(employee, cancellationToken);

        var attendance = await _db.Attendance
            .FirstOrDefaultAsync(a => a.EmployeeId == employee.Id && a.WorkDate == date, cancellationToken);

        var isCheckIn = attendance is null || attendance.CheckIn is null;
        if (attendance is not null && attendance.CheckIn is not null && attendance.CheckOut is not null)
            return Result.Failure<AttendanceClockResult>(new Error("attendance.duplicate",
                $"{employee.FullName} مسجل حضوره وانصرافه بالفعل يوم {date:dd/MM/yyyy}"));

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
                Status = AttendanceStatus.Present,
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
            lateMinutes = AttendancePolicy.LateMinutes(shift, now);
            attendance.LateMinutes = lateMinutes;
            attendance.DeductionAmount = AttendancePolicy.LateDeduction(shift, lateMinutes);
        }
        else
        {
            attendance.CheckOut = now;
            overtimeHours = AttendancePolicy.OvertimeHours(shift, attendance.CheckIn, now,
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

        if (!AttendanceStatus.All.Contains(status))
            return Result.Failure(new Error("attendance.status", "حالة الحضور غير معروفة"));

        // يوم لسه ماجاش: تسجيل حضور بتاريخ مستقبلي بيلخبط خصم الغياب في المسير.
        if (date > _clock.Today)
            return Result.Failure(new Error("attendance.future",
                $"مينفعش تسجل حضور بتاريخ مستقبلي ({date:dd/MM/yyyy}) — النهاردة {_clock.Today:dd/MM/yyyy}"));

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

    /// <summary>
    /// حفظ يوم كامل من الشاشة اليدوية: بيحسب التأخير وخصمه والإضافي بنفس قواعد الكارت،
    /// وبيسجّل ملاحظة في سجل النشاط بكل يوم اتحفظ.
    /// </summary>
    public async Task<Result<int>> SaveDayAsync(DateOnly date, IReadOnlyList<AttendanceEntry> entries,
        CancellationToken cancellationToken = default)
    {
        if (date > _clock.Today)
            return Result.Failure<int>(new Error("attendance.future",
                $"مينفعش تحفظ يوم بتاريخ مستقبلي ({date:dd/MM/yyyy}) — النهاردة {_clock.Today:dd/MM/yyyy}"));

        if (!_currentUser.HasPermission(Modules.Employees, PermissionAction.Edit))
            return Result.Failure<int>(new Error("attendance.permission", "لا تملك صلاحية تعديل الحضور"));
        if (entries.Count == 0)
            return Result.Failure<int>(new Error("attendance.empty", "مفيش صفوف تحفظها"));

        // «بلا سجل» مش حالة بتتحفظ: الصف اللي لسه محدش سجّله بيتساب زي ما هو بدل ما الحفظ كله يفشل.
        entries = entries.Where(e => e.Status != AttendanceStatus.NoRecord).ToList();
        if (entries.Count == 0)
            return Result.Failure<int>(new Error("attendance.empty", "مفيش صفوف تحفظها"));

        foreach (var entry in entries)
        {
            if (!AttendanceStatus.All.Contains(entry.Status))
                return Result.Failure<int>(new Error("attendance.status",
                    $"حالة غير معروفة للعامل رقم {entry.EmployeeId}"));
            if (entry.CheckIn is not null && entry.CheckOut is not null && entry.CheckOut <= entry.CheckIn)
                return Result.Failure<int>(new Error("attendance.times",
                    "الانصراف لازم يكون بعد الحضور في نفس اليوم"));
        }

        var employees = await _db.Employees.AsNoTracking()
            .Where(e => !e.IsDeleted)
            .ToDictionaryAsync(e => e.Id, cancellationToken);
        var shifts = await _db.Shifts.AsNoTracking().ToDictionaryAsync(s => s.Id, cancellationToken);
        var rounding = (int)await _settings.GetDecimalAsync(SettingKeys.OvertimeRoundingMinutes, 15m,
            cancellationToken);

        var existing = await _db.Attendance.Where(a => a.WorkDate == date).ToListAsync(cancellationToken);
        var saved = 0;

        foreach (var entry in entries)
        {
            if (!employees.TryGetValue(entry.EmployeeId, out var employee)) continue;

            var record = existing.FirstOrDefault(a => a.EmployeeId == entry.EmployeeId);
            if (record is null)
            {
                record = new Attendance { EmployeeId = entry.EmployeeId, WorkDate = date };
                _db.Attendance.Add(record);
            }

            var shift = ResolveShift(employee, shifts);

            record.Status = entry.Status;
            record.CheckIn = entry.CheckIn;
            record.CheckOut = entry.CheckOut;
            record.Note = string.IsNullOrWhiteSpace(entry.Note) ? null : entry.Note.Trim();
            record.Source = "manual";

            record.LateMinutes = AttendancePolicy.LateMinutes(shift, record.CheckIn);
            record.DeductionAmount = AttendancePolicy.LateDeduction(shift, record.LateMinutes);
            record.OvertimeHours = AttendancePolicy.OvertimeHours(shift, record.CheckIn, record.CheckOut, rounding);
            record.OvertimeKind = shift?.Kind == "night" ? "night" : "normal";
            saved++;
        }

        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("attendance.save-day", nameof(Attendance), date.ToString("yyyy-MM-dd"),
            newValueJson: $"rows={saved}", cancellationToken: cancellationToken);

        return Result.Success(saved);
    }

    /// <summary>
    /// حضور اليوم: مين حاضر، مين غايب مسجّل، مين متأخر، مين نسي يبصم انصراف، ومين **بلا سجل**.
    /// الأربعة منفصلين: «غايب» = حد سجّل غياب، و«بلا سجل» = مفيش سطر حضور لليوم خالص.
    /// </summary>
    public async Task<DailyAttendanceSummary> DayAsync(DateOnly? date = null,
        CancellationToken cancellationToken = default)
    {
        var day = date ?? _clock.Today;

        var employees = await _db.Employees.AsNoTracking().Where(e => !e.IsDeleted && e.Status == "active")
            .Select(e => new { e.Id, e.Code, e.FullName, e.Department, e.ShiftId }).ToListAsync(cancellationToken);

        var shifts = await _db.Shifts.AsNoTracking().ToDictionaryAsync(s => s.Id, cancellationToken);
        var rows = await _db.Attendance.AsNoTracking().Where(a => a.WorkDate == day)
            .ToListAsync(cancellationToken);

        var built = new List<AttendanceDayRow>();
        foreach (var employee in employees)
        {
            var record = rows.FirstOrDefault(r => r.EmployeeId == employee.Id);
            var shift = employee.ShiftId is int shiftId && shifts.TryGetValue(shiftId, out var assigned)
                ? assigned
                : shifts.Values.FirstOrDefault(s => s.IsDefault);
            // مفيش سجل ≠ غايب: «غايب» يعني حد سجّل غياب، و«بلا سجل» يعني محدش سجّل حاجة.
            // قبل كده السطر ده كان بيحوّل غياب السجل لغياب مسجّل، فالشاشة كانت بتقول «١١ غايب»
            // والمسير بيخصم صفر لنفس اليوم — تعريفين لكلمة واحدة على نفس القاعدة.
            var status = record?.Status ?? AttendanceStatus.NoRecord;

            built.Add(new AttendanceDayRow(employee.Id, employee.Code, employee.FullName, employee.Department,
                status, record?.CheckIn, record?.CheckOut, record?.LateMinutes ?? 0,
                record?.OvertimeHours ?? 0m, record?.Source ?? "none", record?.DeviceCode,
                AttendancePolicy.EarlyLeaveMinutes(shift, record?.CheckOut),
                record?.DeductionAmount ?? 0m, shift?.Name ?? string.Empty));
        }

        return new DailyAttendanceSummary(day,
            built.Count(r => r.Status is AttendanceStatus.Present or AttendanceStatus.Mission),
            built.Count(r => r.Status == AttendanceStatus.Absent),
            built.Count(r => r.LateMinutes > 0),
            built.Count(r => r.CheckIn is not null && r.CheckOut is null),
            RoundingPolicy.Round(built.Sum(r => r.OvertimeHours), 3),
            built.OrderBy(r => r.Department).ThenBy(r => r.Name).ToList(),
            built.Count(r => r.EarlyLeaveMinutes > 0),
            RoundingPolicy.Money(built.Sum(r => r.LateDeduction)),
            built.Count(r => r.Status == AttendanceStatus.NoRecord));
    }

    /// <summary>
    /// عدد الغياب **المسجّل** النهارده بنفس حساب شاشة الحضور بالظبط. اليوم اللي ملهوش سجل مش داخل
    /// في العد ده — بيتعد لوحده في <see cref="DailyAttendanceSummary.NoRecord"/>.
    /// أي شارة أو كارت بيعرض «غياب النهارده» لازم ينادي الدالة دي — مفيش حساب تاني.
    /// </summary>
    public async Task<int> AbsentCountAsync(DateOnly? date = null, CancellationToken cancellationToken = default) =>
        (await DayAsync(date, cancellationToken)).Absent;

    /// <summary>
    /// معاينة خصم الشهر قبل المسير: غياب (بأساس ٢٦/٣٠/أيام الشهر/أيام العمل من قواعد المسير)
    /// + خصم التأخير من الوردية. الأرقام دي معاينة — اللي بيتخصم فعليًا هو المسير.
    /// </summary>
    public async Task<AttendanceMonthPreview> MonthPreviewAsync(string month, string absenceBasis,
        CancellationToken cancellationToken = default)
    {
        var basis = PayrollPolicy.All.Contains(absenceBasis) ? absenceBasis : PayrollPolicy.Default;
        var start = ParseMonth(month);
        var end = start.AddMonths(1).AddDays(-1);

        var weekendDay = (int)await _settings.GetDecimalAsync(SettingKeys.WeekendDay, 5m, cancellationToken);
        var workingDays = AttendancePolicy.WorkingDaysInMonth(start.Year, start.Month, weekendDay);

        var employees = await _db.Employees.AsNoTracking().Where(e => !e.IsDeleted && e.Status == "active")
            .OrderBy(e => e.FullName).ToListAsync(cancellationToken);
        var shifts = await _db.Shifts.AsNoTracking().ToDictionaryAsync(s => s.Id, cancellationToken);
        var attendance = await _db.Attendance.AsNoTracking()
            .Where(a => a.WorkDate >= start && a.WorkDate <= end).ToListAsync(cancellationToken);

        // فهرسة الحضور مرة واحدة: كان كل موظف بيمسح كل سجلات الشهر (٥٠٠٠ × ١٥٠ ألف).
        var attendanceByEmployee = attendance.ToLookup(a => a.EmployeeId);

        // أيام الغياب من نفس مصدر المسير (`PayrollService.DayCountsAsync`): المسجّل + الأيام اللي
        // ملهاش سجل لما يكون اختيار الشهر «تخصمها كغياب». قبل كده المعاينة كانت بتعدّ الغياب المسجّل
        // بس، فكانت بتعرض خصم أقل من اللي المسير بيخصمه فعلاً لنفس الشهر.
        var payrollDays = await _payroll.DayCountsAsync(month, null, cancellationToken);

        var rows = new List<AttendanceMonthRow>(employees.Count);
        foreach (var employee in employees)
        {
            var records = attendanceByEmployee[employee.Id].ToList();
            var shift = ResolveShift(employee, shifts);
            var absentDays = payrollDays.TryGetValue(employee.Id, out var countedDays)
                ? countedDays.Absent
                : records.Count(r => AttendanceStatus.CountsAsAbsence(r.Status));
            var lateMinutes = records.Sum(r => r.LateMinutes);
            var lateDays = records.Count(r => r.LateMinutes > 0);
            var earlyMinutes = records.Sum(r => AttendancePolicy.EarlyLeaveMinutes(shift, r.CheckOut));
            var overtime = RoundingPolicy.Round(records.Sum(r => r.OvertimeHours), 3);

            var basisDays = PayrollPolicy.BasisDays(basis, end.Day, workingDays);
            var salary = employee.PayType == "monthly" ? employee.BaseSalaryOrRate : 0m;
            var dayRate = salary > 0m && basisDays > 0 ? RoundingPolicy.Money(salary / basisDays) : 0m;

            var absence = PayrollPolicy.CalculateNet(employee.PayType == "monthly" ? "monthly" : "piece",
                salary, absentDays, end.Day, workingDays, basis, pieceEarnings: 0m, bonus: 0m,
                otherDeductions: 0m, previousDebt: 0m).AbsenceDeduction;
            var lateDeduction = RoundingPolicy.Money(records.Sum(r => r.DeductionAmount));

            rows.Add(new AttendanceMonthRow(employee.Id, employee.Code, employee.FullName, employee.PayType,
                salary, absentDays, lateDays, lateMinutes, earlyMinutes, overtime, basisDays, dayRate, absence,
                lateDeduction, RoundingPolicy.Money(absence + lateDeduction)));
        }

        return new AttendanceMonthPreview(month, basis, PayrollPolicy.Label(basis), end.Day, workingDays, rows);
    }

    private static DateOnly ParseMonth(string month)
    {
        if (!DateTime.TryParseExact(month + "-01", "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var parsed))
            throw new DomainException("الشهر يجب أن يكون بصيغة YYYY-MM");
        return DateOnly.FromDateTime(parsed);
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

    private static Shift? ResolveShift(Employee employee, IReadOnlyDictionary<int, Shift> shifts)
    {
        if (employee.ShiftId is int shiftId && shifts.TryGetValue(shiftId, out var assigned)) return assigned;
        return shifts.Values.OrderByDescending(s => s.IsDefault).ThenBy(s => s.Id).FirstOrDefault();
    }
}
