using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>بصمة واحدة اتقرأت من ملف جهاز البصمة.</summary>
public sealed record AttendancePunch(int LineNumber, string BadgeCode, DateOnly Date, TimeOnly Time,
    string? DeviceCode, string RawLine);

/// <summary>سطر في معاينة الاستيراد: البصمة، صاحبها، نوعها، وهل هتتحسب ولا لأ.</summary>
public sealed record AttendanceImportRow(int LineNumber, string BadgeCode, string EmployeeName, string EmployeeCode,
    string DateLabel, string TimeLabel, string Kind, string State, string Problem)
{
    public bool IsReady => State == "ready";

    public string StateLabel => State switch
    {
        "ready" => "جاهز",
        "skipped" => "اتخطى",
        "unknown" => "كارت غير معروف",
        "blocked" => "الجهاز موقوف",
        _ => State
    };
}

/// <summary>نتيجة معاينة ملف الجهاز قبل الحفظ.</summary>
public sealed record AttendanceImportPreview(string DeviceCode, string? DeviceProblem, int TotalLines, int Ready,
    int Skipped, int Problems, IReadOnlyList<AttendanceImportRow> Rows,
    IReadOnlyList<AttendancePunch> Accepted);

/// <summary>
/// استيراد الحضور من ملف تصدير جهاز البصمة (ZKTeco attlog أو CSV).
/// التصميم: الجهاز بيطلّع بصمات خام (badge + تاريخ + وقت)، والبرنامج بيحوّلها ليوم حضور
/// بنفس قواعد الكارت: أول بصمة حضور، وآخر بصمة انصراف، والباقي بيتجاهل.
/// أي جهاز تاني بيكتب نفس الملفات أو بيبعت نفس الشكل يقدر يستخدم نفس المسار.
/// </summary>
public sealed class AttendanceImportService
{
    private static readonly string[] DateFormats =
        { "yyyy-MM-dd", "dd/MM/yyyy", "d/M/yyyy", "dd-MM-yyyy", "d-M-yyyy", "yyyy/MM/dd" };

    private static readonly string[] TimeFormats = { "HH:mm:ss", "HH:mm", "H:mm", "h:mm tt" };

    private readonly IAppDbContext _db;
    private readonly ICurrentUser _currentUser;
    private readonly IAuditWriter _audit;
    private readonly SettingsService _settings;

    public AttendanceImportService(IAppDbContext db, ICurrentUser currentUser, IAuditWriter audit,
        SettingsService settings)
    {
        _db = db;
        _currentUser = currentUser;
        _audit = audit;
        _settings = settings;
    }

    /// <summary>قراءة الملف وعرضه قبل الحفظ — مفيش أي كتابة في قاعدة البيانات في الخطوة دي.</summary>
    public async Task<AttendanceImportPreview> PreviewAsync(string text, string? deviceCode,
        CancellationToken cancellationToken = default)
    {
        var normalizedDevice = string.IsNullOrWhiteSpace(deviceCode) ? null : deviceCode.Trim().ToUpperInvariant();
        string? deviceProblem = null;

        var devices = await _db.AttendanceDevices.AsNoTracking().ToListAsync(cancellationToken);
        if (devices.Count > 0)
        {
            var device = normalizedDevice is null
                ? null
                : devices.FirstOrDefault(d => d.Code == normalizedDevice);
            if (device is null)
                deviceProblem = "اختار جهاز مصرّح من القائمة الأول";
            else if (!device.IsAuthorized)
                deviceProblem = $"الجهاز «{device.Code}» موقوف — مش مسموح يسجل حضور";
        }

        var parsed = Parse(text, normalizedDevice);
        var rows = new List<AttendanceImportRow>(parsed.Count);
        var accepted = new List<AttendancePunch>();

        var employees = await _db.Employees.AsNoTracking().Where(e => !e.IsDeleted)
            .Select(e => new { e.Id, e.Code, e.FullName, e.BadgeCode })
            .ToListAsync(cancellationToken);
        var byBadge = employees
            .Where(e => !string.IsNullOrWhiteSpace(e.BadgeCode))
            .GroupBy(e => e.BadgeCode!.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var dates = parsed.Select(p => p.Date).Distinct().ToList();
        var existing = dates.Count == 0
            ? new List<Attendance>()
            : await _db.Attendance.AsNoTracking().Where(a => dates.Contains(a.WorkDate))
                .ToListAsync(cancellationToken);

        // أول وآخر بصمة لكل عامل في اليوم — دول اللي بيتحولوا حضور وانصراف.
        var groups = parsed
            .Where(p => byBadge.ContainsKey(p.BadgeCode))
            .GroupBy(p => (Employee: byBadge[p.BadgeCode].Id, p.Date))
            .ToDictionary(g => g.Key, g => g.OrderBy(p => p.Time).ToList());

        var ready = 0;
        var skipped = 0;
        var problems = 0;

        foreach (var punch in parsed)
        {
            if (deviceProblem is not null)
            {
                rows.Add(new AttendanceImportRow(punch.LineNumber, punch.BadgeCode, "—", "—",
                    punch.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    punch.Time.ToString("HH:mm", CultureInfo.InvariantCulture), "—", "blocked", deviceProblem));
                problems++;
                continue;
            }

            if (!byBadge.TryGetValue(punch.BadgeCode, out var employee))
            {
                rows.Add(new AttendanceImportRow(punch.LineNumber, punch.BadgeCode, "—", "—",
                    punch.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    punch.Time.ToString("HH:mm", CultureInfo.InvariantCulture), "—", "unknown",
                    "الكارت مش مسجل لأي موظف"));
                problems++;
                continue;
            }

            var day = groups[(employee.Id, punch.Date)];
            var first = day[0];
            var last = day[^1];
            var isFirst = ReferenceEquals(first, punch) || first.LineNumber == punch.LineNumber;
            var isLast = ReferenceEquals(last, punch) || last.LineNumber == punch.LineNumber;

            var record = existing.FirstOrDefault(a => a.EmployeeId == employee.Id && a.WorkDate == punch.Date);

            if (!isFirst && !isLast)
            {
                rows.Add(new AttendanceImportRow(punch.LineNumber, punch.BadgeCode, employee.FullName, employee.Code,
                    punch.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    punch.Time.ToString("HH:mm", CultureInfo.InvariantCulture), "وسط اليوم", "skipped",
                    "بصمة زيادة في نص اليوم — مش هتتحسب"));
                skipped++;
                continue;
            }

            var kind = isFirst ? "حضور" : "انصراف";
            var slotBusy = isFirst ? record?.CheckIn is not null : record?.CheckOut is not null;
            if (slotBusy)
            {
                rows.Add(new AttendanceImportRow(punch.LineNumber, punch.BadgeCode, employee.FullName, employee.Code,
                    punch.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    punch.Time.ToString("HH:mm", CultureInfo.InvariantCulture), kind, "skipped",
                    "اليوم مسجل بالفعل — الاستيراد مش بيغيّر تسجيل موجود"));
                skipped++;
                continue;
            }

            rows.Add(new AttendanceImportRow(punch.LineNumber, punch.BadgeCode, employee.FullName, employee.Code,
                punch.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                punch.Time.ToString("HH:mm", CultureInfo.InvariantCulture), kind, "ready", string.Empty));
            accepted.Add(punch);
            ready++;
        }

        return new AttendanceImportPreview(normalizedDevice ?? string.Empty, deviceProblem, parsed.Count, ready,
            skipped, problems, rows, accepted);
    }

    /// <summary>حفظ البصمات المقبولة: بتتحول ليوم حضور لكل عامل بنفس قواعد الكارت.</summary>
    public async Task<Result<int>> ApplyAsync(AttendanceImportPreview preview,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Employees, PermissionAction.Edit))
            return Result.Failure<int>(new Error("attendance.permission", "لا تملك صلاحية تعديل الحضور"));
        if (preview.DeviceProblem is not null)
            return Result.Failure<int>(new Error("attendance.import.device", preview.DeviceProblem));
        if (preview.Accepted.Count == 0)
            return Result.Failure<int>(new Error("attendance.import.empty", "مفيش بصمات جاهزة للحفظ"));

        var employees = await _db.Employees.AsNoTracking().Where(e => !e.IsDeleted)
            .Select(e => new { e.Id, e.FullName, e.ShiftId, e.BadgeCode })
            .ToListAsync(cancellationToken);
        var byBadge = employees
            .Where(e => !string.IsNullOrWhiteSpace(e.BadgeCode))
            .GroupBy(e => e.BadgeCode!.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var shifts = await _db.Shifts.AsNoTracking().ToDictionaryAsync(s => s.Id, cancellationToken);
        var rounding = (int)await _settings.GetDecimalAsync(SettingKeys.OvertimeRoundingMinutes, 15m,
            cancellationToken);

        var dates = preview.Accepted.Select(p => p.Date).Distinct().ToList();
        var existing = await _db.Attendance.Where(a => dates.Contains(a.WorkDate))
            .ToListAsync(cancellationToken);

        var saved = 0;
        var groups = preview.Accepted
            .Where(p => byBadge.ContainsKey(p.BadgeCode))
            .GroupBy(p => (EmployeeId: byBadge[p.BadgeCode].Id, p.Date));

        foreach (var group in groups)
        {
            var employee = employees.First(e => e.Id == group.Key.EmployeeId);
            var ordered = group.OrderBy(p => p.Time).ToList();
            var checkIn = ordered[0].Time;
            var checkOut = ordered.Count > 1 ? ordered[^1].Time : (TimeOnly?)null;

            var record = existing.FirstOrDefault(a => a.EmployeeId == employee.Id && a.WorkDate == group.Key.Date);
            if (record is null)
            {
                record = new Attendance
                {
                    EmployeeId = employee.Id,
                    WorkDate = group.Key.Date,
                    Status = AttendanceStatus.Present
                };
                _db.Attendance.Add(record);
            }

            if (record.CheckIn is null) record.CheckIn = checkIn;
            if (record.CheckOut is null && checkOut is not null) record.CheckOut = checkOut;
            if (record.Status is null or AttendanceStatus.Absent) record.Status = AttendanceStatus.Present;

            record.Source = "import";
            record.DeviceCode = preview.DeviceCode.Length == 0 ? null : preview.DeviceCode;

            var shift = employee.ShiftId is int shiftId && shifts.TryGetValue(shiftId, out var assigned)
                ? assigned
                : shifts.Values.OrderByDescending(s => s.IsDefault).ThenBy(s => s.Id).FirstOrDefault();

            record.LateMinutes = AttendancePolicy.LateMinutes(shift, record.CheckIn);
            record.DeductionAmount = AttendancePolicy.LateDeduction(shift, record.LateMinutes);
            record.OvertimeHours = AttendancePolicy.OvertimeHours(shift, record.CheckIn, record.CheckOut, rounding);
            record.OvertimeKind = shift?.Kind == "night" ? "night" : "normal";
            saved++;
        }

        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("attendance.import", nameof(Attendance), null,
            newValueJson: $"device={preview.DeviceCode};days={saved};punches={preview.Accepted.Count}",
            cancellationToken: cancellationToken);

        return Result.Success(saved);
    }

    /// <summary>
    /// قراءة نص ملف الجهاز. الشكل المدعوم (attlog): كود الكارت، التاريخ، الوقت، وأي أعمدة زيادة بتتجاهل.
    /// الفاصل ممكن تاب أو فاصلة أو فاصلة منقوطة، وسطر العناوين بيتخطى.
    /// </summary>
    public static IReadOnlyList<AttendancePunch> Parse(string text, string? deviceCode)
    {
        var punches = new List<AttendancePunch>();
        if (string.IsNullOrWhiteSpace(text)) return punches;

        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        for (var index = 0; index < lines.Length; index++)
        {
            var raw = lines[index];
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var trimmed = raw.Trim();
            if (trimmed.StartsWith('#')) continue;

            var cells = trimmed.Split(new[] { '\t', ',', ';' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(c => c.Trim().Trim('"'))
                .Where(c => c.Length > 0)
                .ToArray();
            if (cells.Length < 2) continue;

            // سطر عناوين من ملف CSV: مش بصمة.
            if (cells[0].Equals("badge", StringComparison.OrdinalIgnoreCase)
                || cells[0].Equals("user", StringComparison.OrdinalIgnoreCase)
                || cells[0].Equals("userid", StringComparison.OrdinalIgnoreCase)
                || cells[0].Equals("id", StringComparison.OrdinalIgnoreCase)
                || cells[0].StartsWith("كود", StringComparison.Ordinal))
                continue;

            var badge = cells[0];
            string datePart;
            string? timePart = null;

            if (cells[1].Contains(' '))
            {
                var parts = cells[1].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                datePart = parts[0];
                if (parts.Length > 1) timePart = parts[1];
            }
            else
            {
                datePart = cells[1];
                if (cells.Length > 2 && TimeOnly.TryParseExact(cells[2], TimeFormats,
                        CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                    timePart = cells[2];
            }

            if (!DateOnly.TryParseExact(datePart, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None,
                    out var date)) continue;

            if (timePart is null || !TimeOnly.TryParseExact(timePart, TimeFormats, CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var time)) continue;

            punches.Add(new AttendancePunch(index + 1, badge, date, time, deviceCode, raw));
        }

        return punches;
    }
}
