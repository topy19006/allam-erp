using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

public sealed record ShiftOption(int Id, string Label);

/// <summary>سطر حضور عامل في شاشة اليوم.</summary>
public sealed partial class AttendanceRow : ObservableObject
{
    public AttendanceRow(int employeeId, string name, string shiftName, string status)
    {
        EmployeeId = employeeId;
        Name = name;
        ShiftName = shiftName;
        Status = status;
    }

    public int EmployeeId { get; }
    public string Name { get; }
    public string ShiftName { get; }

    [ObservableProperty] private string status;
    [ObservableProperty] private string checkIn = string.Empty;
    [ObservableProperty] private string checkOut = string.Empty;
    [ObservableProperty] private string lateMinutes = "0";
    [ObservableProperty] private string deduction = "0.00";
    [ObservableProperty] private string note = string.Empty;
}

public sealed record ShiftRow(int Id, string Name, string Start, string End, string Grace, string PerMinute);

/// <summary>
/// الحضور والانصراف بالوردية والسماح والتأخير، وتعريف الورديات وربط الموظف بورديته.
/// المسير بياخد خصم الغياب والتأخير من السجلات دي لوحده.
/// </summary>
public sealed partial class AttendanceViewModel : ObservableObject
{
    private readonly IAppDbContext _db;
    private readonly IClock _clock;

    public AttendanceViewModel(IAppDbContext db, IClock clock)
    {
        _db = db;
        _clock = clock;
    }

    public ObservableCollection<AttendanceRow> Rows { get; } = new();
    public ObservableCollection<ShiftRow> Shifts { get; } = new();
    public ObservableCollection<ShiftOption> ShiftOptions { get; } = new();
    public ObservableCollection<ShiftOption> Employees { get; } = new();
    public ObservableCollection<string> StatusOptions { get; } = new()
    {
        "present", "absent", "late", "leave", "off"
    };

    [ObservableProperty] private string workDateText = string.Empty;
    [ObservableProperty] private string presentCountLabel = "0";
    [ObservableProperty] private string absentCountLabel = "0";
    [ObservableProperty] private string lateCountLabel = "0";
    [ObservableProperty] private string deductionTotalLabel = "0.00";

    [ObservableProperty] private string newShiftName = string.Empty;
    [ObservableProperty] private string newShiftStart = "09:00";
    [ObservableProperty] private string newShiftEnd = "17:00";
    [ObservableProperty] private string newShiftGrace = "10";
    [ObservableProperty] private string newShiftPerMinute = "0";

    [ObservableProperty] private ShiftOption? assignEmployee;
    [ObservableProperty] private ShiftOption? assignShift;
    [ObservableProperty] private string? message;
    [ObservableProperty] private bool hasMessage;

    public async Task LoadAsync()
    {
        WorkDateText = _clock.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        await LoadShiftsAsync();
        await LoadDayAsync();
    }

    private async Task LoadShiftsAsync()
    {
        Shifts.Clear();
        ShiftOptions.Clear();
        var shifts = await _db.Shifts.AsNoTracking().OrderBy(s => s.Id).ToListAsync();
        foreach (var shift in shifts)
        {
            Shifts.Add(new ShiftRow(shift.Id, shift.Name, shift.StartTime.ToString("HH:mm", CultureInfo.InvariantCulture),
                shift.EndTime.ToString("HH:mm", CultureInfo.InvariantCulture),
                shift.GraceMinutes.ToString("N0", CultureInfo.InvariantCulture),
                shift.LateDeductionPerMin.ToString("N2", CultureInfo.InvariantCulture)));
            ShiftOptions.Add(new ShiftOption(shift.Id, shift.Name));
        }

        AssignShift ??= ShiftOptions.FirstOrDefault();
    }

    private async Task LoadDayAsync()
    {
        Rows.Clear();
        if (!DateOnly.TryParseExact(WorkDateText.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var workDate))
        {
            workDate = _clock.Today;
        }

        var employees = await _db.Employees.AsNoTracking()
            .Where(e => !e.IsDeleted && e.Status == "active").OrderBy(e => e.FullName).Take(120).ToListAsync();
        var shifts = await _db.Shifts.AsNoTracking().ToDictionaryAsync(s => s.Id);
        var attendance = await _db.Attendance.AsNoTracking().Where(a => a.WorkDate == workDate).ToListAsync();

        Employees.Clear();
        foreach (var employee in employees)
        {
            var shiftName = employee.ShiftId is not null && shifts.TryGetValue(employee.ShiftId.Value, out var shift)
                ? shift.Name
                : "بدون وردية";
            Employees.Add(new ShiftOption(employee.Id, employee.FullName));

            var record = attendance.FirstOrDefault(a => a.EmployeeId == employee.Id);
            var row = new AttendanceRow(employee.Id, employee.FullName, shiftName, record?.Status ?? "present")
            {
                CheckIn = record?.CheckIn?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? string.Empty,
                CheckOut = record?.CheckOut?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? string.Empty,
                LateMinutes = (record?.LateMinutes ?? 0).ToString("N0", CultureInfo.InvariantCulture),
                Deduction = (record?.DeductionAmount ?? 0m).ToString("N2", CultureInfo.InvariantCulture),
                Note = record?.Note ?? string.Empty
            };
            row.PropertyChanged += (_, _) => Recalculate();
            Rows.Add(row);
        }

        Recalculate();
    }

    private void Recalculate()
    {
        PresentCountLabel = Rows.Count(r => r.Status is "present" or "late")
            .ToString("N0", CultureInfo.InvariantCulture);
        AbsentCountLabel = Rows.Count(r => r.Status == "absent").ToString("N0", CultureInfo.InvariantCulture);
        LateCountLabel = Rows.Count(r => r.Status == "late").ToString("N0", CultureInfo.InvariantCulture);
        var total = Rows.Sum(r =>
            decimal.TryParse(r.Deduction, NumberStyles.Any, CultureInfo.InvariantCulture, out var value) ? value : 0m);
        DeductionTotalLabel = total.ToString("N2", CultureInfo.InvariantCulture);
    }

    [RelayCommand]
    private Task ChangeDateAsync() => LoadDayAsync();

    [RelayCommand]
    private async Task SaveDayAsync()
    {
        HasMessage = false;
        if (!DateOnly.TryParseExact(WorkDateText.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var workDate))
        {
            Message = "التاريخ لازم يكون بالشكل 2026-12-22.";
            HasMessage = true;
            return;
        }

        var existing = await _db.Attendance.Where(a => a.WorkDate == workDate).ToListAsync();
        var shifts = await _db.Shifts.AsNoTracking().ToDictionaryAsync(s => s.Id);
        var employees = await _db.Employees.AsNoTracking().ToDictionaryAsync(e => e.Id);

        foreach (var row in Rows)
        {
            var record = existing.FirstOrDefault(a => a.EmployeeId == row.EmployeeId);
            if (record is null)
            {
                record = new Attendance { EmployeeId = row.EmployeeId, WorkDate = workDate };
                _db.Attendance.Add(record);
            }

            record.Status = row.Status;
            record.CheckIn = ParseTime(row.CheckIn);
            record.CheckOut = ParseTime(row.CheckOut);
            record.Note = string.IsNullOrWhiteSpace(row.Note) ? null : row.Note;

            var shift = employees.TryGetValue(row.EmployeeId, out var employee)
                        && employee.ShiftId is not null
                        && shifts.TryGetValue(employee.ShiftId.Value, out var found)
                ? found
                : null;

            var late = LateMinutes(record.CheckIn, shift);
            record.LateMinutes = late;
            record.DeductionAmount = shift is null ? 0m : Math.Round(late * shift.LateDeductionPerMin, 2);
        }

        await _db.SaveChangesAsync();
        Message = $"اتحفظ حضور {Rows.Count} موظف يوم {workDate:yyyy-MM-dd}.";
        HasMessage = true;
        await LoadDayAsync();
    }

    [RelayCommand]
    private async Task AddShiftAsync()
    {
        HasMessage = false;
        if (string.IsNullOrWhiteSpace(NewShiftName))
        {
            Message = "اكتب اسم الوردية.";
            HasMessage = true;
            return;
        }

        if (!TimeOnly.TryParseExact(NewShiftStart.Trim(), "HH:mm", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var start)
            || !TimeOnly.TryParseExact(NewShiftEnd.Trim(), "HH:mm", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var end))
        {
            Message = "وقت الوردية لازم يكون بالشكل 09:00.";
            HasMessage = true;
            return;
        }

        _db.Shifts.Add(new Shift
        {
            Name = NewShiftName.Trim(),
            StartTime = start,
            EndTime = end,
            GraceMinutes = ParseInt(NewShiftGrace),
            LateDeductionPerMin = ParseDecimal(NewShiftPerMinute),
            IsDefault = false
        });
        await _db.SaveChangesAsync();

        Message = $"اتضافت وردية {NewShiftName.Trim()}.";
        HasMessage = true;
        NewShiftName = string.Empty;
        await LoadShiftsAsync();
    }

    [RelayCommand]
    private async Task AssignAsync()
    {
        HasMessage = false;
        if (AssignEmployee is null || AssignShift is null)
        {
            Message = "اختر الموظف والوردية.";
            HasMessage = true;
            return;
        }

        var employee = await _db.Employees.FirstOrDefaultAsync(e => e.Id == AssignEmployee.Id);
        if (employee is null)
        {
            Message = "الموظف غير موجود.";
            HasMessage = true;
            return;
        }

        employee.ShiftId = AssignShift.Id;
        await _db.SaveChangesAsync();
        Message = $"اتربط {employee.FullName} بوردية {AssignShift.Label}.";
        HasMessage = true;
        await LoadDayAsync();
    }

    private static int LateMinutes(TimeOnly? checkIn, Shift? shift)
    {
        if (checkIn is null || shift is null) return 0;
        var allowed = shift.StartTime.AddMinutes(shift.GraceMinutes);
        if (checkIn.Value <= allowed) return 0;
        var minutes = (int)Math.Ceiling((checkIn.Value - allowed).TotalMinutes);
        return minutes < 0 ? 0 : minutes;
    }

    private static TimeOnly? ParseTime(string? text) =>
        TimeOnly.TryParseExact(text?.Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None,
            out var value)
            ? value
            : null;

    private static int ParseInt(string? text) =>
        int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : 0;

    private static decimal ParseDecimal(string? text) =>
        decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var value) ? value : 0m;
}
