using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

using AllamErp.Wpf.Formatting;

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

    // WPF مابيطبّقش StringFormat على CommandParameter لأنه object، فالبارامتر كان بيوصل int
    // والأمر مستني string. الحل: توكن جاهز لكل حالة.
    public string PresentToken => $"{EmployeeId}:present";
    public string LateToken => $"{EmployeeId}:late";
    public string AbsentToken => $"{EmployeeId}:absent";
    public string Name { get; }
    public string ShiftName { get; }

    public string Initials => Controls.ProdHr.AvatarTile.Initials(Name);

    [ObservableProperty] private string status;

    public string StatusKey => Status;
    public string StatusArabic => Status switch
    {
        "absent" => "غايب",
        "late" => "متأخر",
        "leave" => "إجازة",
        "off" => "راحة",
        _ => "حاضر"
    };

    partial void OnStatusChanged(string value)
    {
        OnPropertyChanged(nameof(StatusKey));
        OnPropertyChanged(nameof(StatusArabic));
    }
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
    private readonly List<AttendanceRow> _allRows = new();

    [ObservableProperty] private string searchText = string.Empty;
    [ObservableProperty] private bool absentOnly;
    [ObservableProperty] private string filterInfoLabel = string.Empty;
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
        // جاي من شارة الغياب في شاشة الموظفين: نعرض الغايبين بس.
        AbsentOnly = Controls.ProdHr.ScreenIntent.TakeAttendanceAbsent();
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
        _allRows.Clear();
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
            _allRows.Add(row);
        }

        ApplyFilter();
        Recalculate();
    }

    /// <summary>بحث بالاسم + فلتر الغياب — الافتراضي النهارده.</summary>
    private void ApplyFilter()
    {
        var term = (SearchText ?? string.Empty).Trim();
        Rows.Clear();
        foreach (var row in _allRows)
        {
            if (AbsentOnly && row.StatusKey != "absent") continue;
            if (term.Length > 0 && !row.Name.Contains(term, StringComparison.OrdinalIgnoreCase)) continue;
            Rows.Add(row);
        }

        FilterInfoLabel = $"{Rows.Count.ToString("N0", CultureInfo.InvariantCulture)} من " +
                          $"{_allRows.Count.ToString("N0", CultureInfo.InvariantCulture)} موظف";
    }

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    partial void OnAbsentOnlyChanged(bool value) => ApplyFilter();

    /// <summary>حضور الكل بضغطة واحدة — بعدها تعدّل الاستثناءات.</summary>
    [RelayCommand]
    private void MarkAllPresent()
    {
        foreach (var row in Rows) row.Status = "present";
        Recalculate();
    }

    /// <summary>تبديل سريع لحالة العامل من الكارت.</summary>
    [RelayCommand]
    private void SetStatus(string? status)
    {
        if (string.IsNullOrWhiteSpace(status)) return;
        var parts = status.Split(':');
        if (parts.Length != 2 || !int.TryParse(parts[0], out var employeeId)) return;
        var row = _allRows.FirstOrDefault(r => r.EmployeeId == employeeId);
        if (row is null) return;
        row.Status = parts[1];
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
        DeductionTotalLabel = MoneyFormat.Amount(total);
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
