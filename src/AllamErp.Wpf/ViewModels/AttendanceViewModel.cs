using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using AllamErp.Wpf.Formatting;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

public sealed record ShiftOption(int Id, string Label) { public override string ToString() => Label; }

public sealed record BasisOption(string Key, string Label) { public override string ToString() => Label; }

public sealed record StatusOption(string Key, string Label) { public override string ToString() => Label; }

public sealed record DeviceOption(string Code, string Label) { public override string ToString() => Label; }

/// <summary>سطر حضور في شاشة اليوم — الوقتين بيتعدلوا وهو بيحسب التأخير والانصراف المبكر لوحده.</summary>
public sealed partial class AttendanceDayRowVm : ObservableObject
{
    private readonly Shift? _shift;
    private readonly int _roundingMinutes;

    public AttendanceDayRowVm(AttendanceDayRow row, Shift? shift, int roundingMinutes)
    {
        _shift = shift;
        _roundingMinutes = roundingMinutes;
        EmployeeId = row.EmployeeId;
        Code = row.Code;
        Name = row.Name;
        Department = row.Department;
        Source = row.Source;
        Device = row.Device ?? "—";
        checkIn = row.CheckIn?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? string.Empty;
        checkOut = row.CheckOut?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? string.Empty;
        status = row.Status;
        lateMinutes = row.LateMinutes;
        earlyMinutes = row.EarlyLeaveMinutes;
        overtimeHours = row.OvertimeHours;
        lateDeduction = row.LateDeduction;
    }

    public int EmployeeId { get; }
    public string Code { get; }
    public string Name { get; }
    public string Department { get; }
    public string ShiftName => _shift?.Name ?? "بدون وردية";
    public string Source { get; }
    public string Device { get; }

    public static IReadOnlyList<StatusOption> StatusOptions { get; } = AttendanceStatus.All
        .Select(key => new StatusOption(key, AttendanceStatus.Label(key)))
        .ToList();

    [ObservableProperty] private string checkIn;
    [ObservableProperty] private string checkOut;
    [ObservableProperty] private string status;
    [ObservableProperty] private string note = string.Empty;
    [ObservableProperty] private int lateMinutes;
    [ObservableProperty] private int earlyMinutes;
    [ObservableProperty] private decimal overtimeHours;
    [ObservableProperty] private decimal lateDeduction;

    public string LateLabel => LateMinutes == 0 ? "—" : $"{LateMinutes} د";
    public string EarlyLabel => EarlyMinutes == 0 ? "—" : $"{EarlyMinutes} د";
    public string OvertimeLabel => OvertimeHours == 0m
        ? "—"
        : OvertimeHours.ToString("0.##", CultureInfo.InvariantCulture);
    public string DeductionLabel => LateDeduction == 0m ? "—" : MoneyFormat.Amount(LateDeduction);
    public string SourceLabel => Source switch
    {
        "badge" => "كارت",
        "import" => "بصمة",
        _ => "يدوي"
    };

    partial void OnCheckInChanged(string value) => Recalculate();
    partial void OnCheckOutChanged(string value) => Recalculate();

    partial void OnLateMinutesChanged(int value) => OnPropertyChanged(nameof(LateLabel));
    partial void OnEarlyMinutesChanged(int value) => OnPropertyChanged(nameof(EarlyLabel));
    partial void OnOvertimeHoursChanged(decimal value) => OnPropertyChanged(nameof(OvertimeLabel));
    partial void OnLateDeductionChanged(decimal value) => OnPropertyChanged(nameof(DeductionLabel));

    public void Recalculate()
    {
        var checkInTime = ParseTime(CheckIn);
        var checkOutTime = ParseTime(CheckOut);

        LateMinutes = AttendancePolicy.LateMinutes(_shift, checkInTime);
        EarlyMinutes = AttendancePolicy.EarlyLeaveMinutes(_shift, checkOutTime);
        OvertimeHours = AttendancePolicy.OvertimeHours(_shift, checkInTime, checkOutTime, _roundingMinutes);
        LateDeduction = AttendancePolicy.LateDeduction(_shift, LateMinutes);
    }

    public AttendanceEntry ToEntry() => new(EmployeeId, Status, ParseTime(CheckIn), ParseTime(CheckOut), Note);

    public bool HasTimeError => ParseTime(CheckIn) is { } start && ParseTime(CheckOut) is { } end && end <= start;

    private static TimeOnly? ParseTime(string? text)
    {
        var value = (text ?? string.Empty).Trim();
        if (value.Length == 0) return null;
        if (TimeOnly.TryParseExact(value, new[] { "HH:mm", "H:mm", "HH:mm:ss" }, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var parsed)) return parsed;
        return null;
    }
}

public sealed record ShiftRow(int Id, string Name, string Start, string End, string Grace, string PerMinute);

/// <summary>
/// الحضور والانصراف: تسجيل يدوي ليوم كامل، استيراد من ملف جهاز البصمة، وتعريف الورديات.
/// حساب التأخير والانصراف المبكر والإضافي كله من <see cref="AttendancePolicy"/>،
/// ومعاينة خصم الشهر من نفس قواعد المسير (٢٦ / ٣٠ / أيام الشهر / أيام العمل).
/// </summary>
public sealed partial class AttendanceViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "SaveDayCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private readonly IAppDbContext _db;
    private readonly IClock _clock;
    private readonly AttendanceService _attendance;
    private readonly AttendanceImportService _import;
    private AttendanceImportPreview? _preview;
    private readonly List<AttendanceDayRowVm> _allRows = new();
    private Dictionary<int, Shift> _shifts = new();
    private Dictionary<int, int?> _employeeShift = new();

    public AttendanceViewModel(IAppDbContext db, IClock clock, AttendanceService attendance,
        AttendanceImportService import)
    {
        _db = db;
        _clock = clock;
        _attendance = attendance;
        _import = import;
    }

    public ObservableCollection<AttendanceDayRowVm> Rows { get; } = new();
    public ObservableCollection<ShiftRow> Shifts { get; } = new();
    public ObservableCollection<ShiftOption> ShiftOptions { get; } = new();
    public ObservableCollection<ShiftOption> Employees { get; } = new();
    public ObservableCollection<DeviceOption> Devices { get; } = new();
    public ObservableCollection<AttendanceImportRow> PreviewRows { get; } = new();

    public IReadOnlyList<BasisOption> BasisOptions { get; } = PayrollPolicy.All
        .Select(key => new BasisOption(key, PayrollPolicy.Label(key)))
        .ToList();

    [ObservableProperty] private string searchText = string.Empty;
    [ObservableProperty] private bool absentOnly;
    [ObservableProperty] private string filterInfoLabel = string.Empty;
    [ObservableProperty] private string workDateText = string.Empty;
    [ObservableProperty] private BasisOption? selectedBasis;

    [ObservableProperty] private string presentCountLabel = "0";
    [ObservableProperty] private string absentCountLabel = "0";
    [ObservableProperty] private string lateCountLabel = "0";
    [ObservableProperty] private string earlyCountLabel = "0";
    /// <summary>سطر شرح تحت كارت «غايب»: بيقول كام يوم بلا سجل، عشان الرقم ما يبانش غياب.</summary>
    [ObservableProperty] private string noRecordHintLabel = "بيتخصم في المسير";
    [ObservableProperty] private string monthDeductionLabel = "0.00";
    [ObservableProperty] private string monthHintLabel = string.Empty;

    [ObservableProperty] private bool isDayTab = true;
    [ObservableProperty] private bool isImportTab;
    [ObservableProperty] private bool isShiftTab;

    [ObservableProperty] private DeviceOption? selectedDevice;
    [ObservableProperty] private string importPath = string.Empty;
    [ObservableProperty] private string importText = string.Empty;
    [ObservableProperty] private string importSummaryLabel = string.Empty;
    [ObservableProperty] private bool hasPreview;

    [ObservableProperty] private string newShiftName = string.Empty;
    [ObservableProperty] private string newShiftStart = "09:00";
    [ObservableProperty] private string newShiftEnd = "17:00";
    [ObservableProperty] private string newShiftGrace = "10";
    [ObservableProperty] private string newShiftPerMinute = "0";

    [ObservableProperty] private ShiftOption? assignEmployee;
    [ObservableProperty] private ShiftOption? assignShift;

    [ObservableProperty] private string? message;
    [ObservableProperty] private bool hasMessage;

    /// <summary>شاشة بتحمّل دلوقتي — التغييرات اللي بتيجي من الكود مش بتفتح تحميل تاني في نفس اللحظة.</summary>
    private bool _loading;

    // ---------------- حالة التحميل (علامة متأخرة ١٨٠ مللي: مفيش وميض على الشاشات السريعة) ----------------

    private const int VisualDelayMs = 180;

    private int _loadDepth;
    private int _visualToken;
    private bool _hasLoadedOnce;
    private bool _showLoadingVisual;

    /// <summary>لسه مفيش بيانات على الشاشة: الهيكل الرمادي بيغطيها (أول تحميل بس).</summary>
    public bool ShowSkeleton => _showLoadingVisual && !_hasLoadedOnce;

    /// <summary>تحديث فوق بيانات موجودة: علامة بس — مش بيغطي الشاشة ومش بيمنع الاستخدام.</summary>
    public bool ShowRefreshing => _showLoadingVisual && _hasLoadedOnce;

    private void BeginLoadVisual()
    {
        if (++_loadDepth != 1) return;
        var token = ++_visualToken;
        _ = ShowLoadingVisualAfterDelayAsync(token);
    }

    private async System.Threading.Tasks.Task ShowLoadingVisualAfterDelayAsync(int token)
    {
        await System.Threading.Tasks.Task.Delay(VisualDelayMs);
        if (token == _visualToken && _loadDepth > 0) SetLoadingVisual(true);
    }

    private void EndLoadVisual(bool success)
    {
        if (--_loadDepth > 0) return;
        if (success) _hasLoadedOnce = true;
        _visualToken++;
        SetLoadingVisual(false);
    }

    private void SetLoadingVisual(bool value)
    {
        if (_showLoadingVisual == value) return;
        _showLoadingVisual = value;
        OnPropertyChanged(nameof(ShowSkeleton));
        OnPropertyChanged(nameof(ShowRefreshing));
    }

    public async Task LoadAsync()
    {
        var completed = false;
        BeginLoadVisual();
    try
    {
        _loading = true;
        try
        {
            await LoadCoreAsync();
        }
        finally
        {
            _loading = false;
        }

        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    private async Task LoadCoreAsync()
    {
        WorkDateText = _clock.Today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        SelectedBasis ??= BasisOptions.FirstOrDefault(b => b.Key == PayrollPolicy.Default) ?? BasisOptions[0];
        AbsentOnly = Controls.ProdHr.ScreenIntent.TakeAttendanceAbsent();

        // كل خطوة لوحدها: لو واحدة وقعت، الباقي بيفضل يشتغل والشاشة بتعرض اللي اتقرا.
        // الرسالة عربية مختصرة والتفاصيل بتتسجل في سجل الأخطاء برقم مرجعي — نفس نمط UiTask
        // اللي بيلف معالجات الأحداث، مش نسخة تانية منه.
        await LoadStepAsync(LoadShiftsAsync);
        await LoadStepAsync(LoadDevicesAsync);
        await LoadStepAsync(LoadDayAsync);
    }

    /// <summary>خطوة تحميل واحدة: الفشل بيتسجل برقم مرجعي والشاشة بتكمل — مش بانر استثناء إنجليزي.</summary>
    private async Task LoadStepAsync(Func<Task> step)
    {
        try
        {
            await step();
        }
        catch (Exception exception)
        {
            Services.UiTask.Report(exception, "Attendance");
            Message = "مش قادر أقرأ حضور اليوم — باقي الشاشة شغالة، والتفاصيل في سجل الأخطاء بالرقم المرجعي.";
            HasMessage = true;
        }
    }

    private async Task LoadShiftsAsync()
    {
        Shifts.Clear();
        ShiftOptions.Clear();
        _shifts = await _db.Shifts.AsNoTracking().ToDictionaryAsync(s => s.Id);

        foreach (var shift in _shifts.Values.OrderBy(s => s.Id))
        {
            Shifts.Add(new ShiftRow(shift.Id, shift.Name,
                shift.StartTime.ToString("HH:mm", CultureInfo.InvariantCulture),
                shift.EndTime.ToString("HH:mm", CultureInfo.InvariantCulture),
                shift.GraceMinutes.ToString("N0", CultureInfo.InvariantCulture),
                shift.LateDeductionPerMin.ToString("N2", CultureInfo.InvariantCulture)));
            ShiftOptions.Add(new ShiftOption(shift.Id, shift.Name));
        }

        AssignShift ??= ShiftOptions.FirstOrDefault();
    }

    private async Task LoadDevicesAsync()
    {
        Devices.Clear();
        foreach (var device in await _attendance.DevicesAsync())
            Devices.Add(new DeviceOption(device.Code, $"{device.Name} ({device.Code})"));

        SelectedDevice ??= Devices.FirstOrDefault();
    }

    private async Task LoadDayAsync()
    {
        _allRows.Clear();
        Rows.Clear();

        if (!DateOnly.TryParseExact(WorkDateText.Trim(), AppDate.AcceptedFormats, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var workDate))
        {
            workDate = _clock.Today;
            WorkDateText = workDate.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        }

        var rounding = (int)await GetSettingAsync(SettingKeys.OvertimeRoundingMinutes, 15m);
        var summary = await _attendance.DayAsync(workDate);
        var employees = await _db.Employees.AsNoTracking().Where(e => !e.IsDeleted)
            .Select(e => new { e.Id, e.FullName, e.ShiftId }).ToListAsync();

        _employeeShift = employees.ToDictionary(e => e.Id, e => e.ShiftId);
        Employees.Clear();
        foreach (var employee in employees.OrderBy(e => e.FullName))
            Employees.Add(new ShiftOption(employee.Id, employee.FullName));

        foreach (var row in summary.Rows)
        {
            var shift = ResolveShift(_employeeShift.GetValueOrDefault(row.EmployeeId));
            var vm = new AttendanceDayRowVm(row, shift, rounding);
            _allRows.Add(vm);
        }

        ApplyFilter();
        await RefreshMonthPreviewAsync(workDate);
    }

    /// <summary>معاينة خصم الشهر: نفس أرقام المسير بس على الشاشة قبل ما تشغله.</summary>
    private async Task RefreshMonthPreviewAsync(DateOnly workDate)
    {
        var month = workDate.ToString("yyyy-MM", CultureInfo.InvariantCulture);
        var basis = SelectedBasis?.Key ?? PayrollPolicy.Default;
        var preview = await _attendance.MonthPreviewAsync(month, basis);

        MonthDeductionLabel = MoneyFormat.Amount(preview.Rows.Sum(r => r.ExpectedDeduction));
        var absences = preview.Rows.Sum(r => r.AbsentDays);
        MonthHintLabel = $"{preview.BasisLabel} · {absences.ToString("N0", CultureInfo.InvariantCulture)} يوم غياب · " +
                         $"معاينة قبل المسير";
    }

    private Shift? ResolveShift(int? shiftId)
    {
        if (shiftId is int id && _shifts.TryGetValue(id, out var assigned)) return assigned;
        return _shifts.Values.OrderByDescending(s => s.IsDefault).ThenBy(s => s.Id).FirstOrDefault();
    }

    private void ApplyFilter()
    {
        var term = (SearchText ?? string.Empty).Trim();
        Rows.Clear();
        foreach (var row in _allRows)
        {
            if (AbsentOnly && row.Status != AttendanceStatus.Absent) continue;
            if (term.Length > 0
                && !row.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
                && !row.Code.Contains(term, StringComparison.OrdinalIgnoreCase)) continue;
            Rows.Add(row);
        }

        FilterInfoLabel = $"{Rows.Count.ToString("N0", CultureInfo.InvariantCulture)} من " +
                          $"{_allRows.Count.ToString("N0", CultureInfo.InvariantCulture)} موظف";
        Recalculate();
    }

    partial void OnSearchTextChanged(string value)
    {
        OnPropertyChanged(nameof(HasSearchFilter));
        ApplyFilter();
    }

    /// <summary>في فلتر بحث شغال؟ الـEmptyState بيفرّق بين «مفيش نتائج للفلتر» و«مفيش داتا».</summary>
    public bool HasSearchFilter => !string.IsNullOrWhiteSpace(SearchText);

    /// <summary>زر «امسح البحث» جوه الـEmptyState — بيرجّع كل موظفين اليوم.</summary>
    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    partial void OnAbsentOnlyChanged(bool value) => ApplyFilter();

    partial void OnSelectedBasisChanged(BasisOption? value)
    {
        // أثناء التحميل الاختيار بيتظبط من الكود — تشغيل استعلام تاني في نفس اللحظة
        // بيكسر الـDbContext («عملية تانية ابدأت على نفس الـcontext»).
        if (value is null || _loading) return;
        // بره التحميل: معاينة الشهر بتقرا من نفس الـDbContext، فبتصطف في الطابور
        // بدل ما تتصادم مع تحميل شغّال.
        var workDate = ParseWorkDate();
        _ = AllamErp.Wpf.Services.ScreenLoadGate.EnqueueAsync(this, () => RefreshMonthPreviewAsync(workDate));
    }

    [RelayCommand]
    private void MarkAllPresent()
    {
        foreach (var row in Rows) row.Status = AttendanceStatus.Present;
        Recalculate();
    }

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
        PresentCountLabel = Rows.Count(r => r.Status is AttendanceStatus.Present or AttendanceStatus.Mission)
            .ToString("N0", CultureInfo.InvariantCulture);
        AbsentCountLabel = Rows.Count(r => r.Status == AttendanceStatus.Absent)
            .ToString("N0", CultureInfo.InvariantCulture);
        LateCountLabel = Rows.Count(r => r.LateMinutes > 0).ToString("N0", CultureInfo.InvariantCulture);
        EarlyCountLabel = Rows.Count(r => r.EarlyMinutes > 0).ToString("N0", CultureInfo.InvariantCulture);

        // «غايب» مسجّل بس. الأيام اللي ملهاش سجل بتتقال في سطر تحت الكارت — مش بتتحسب غياب.
        var noRecord = Rows.Count(r => r.Status == AttendanceStatus.NoRecord);
        NoRecordHintLabel = noRecord == 0
            ? "بيتخصم في المسير"
            : $"مسجّل — و{noRecord.ToString("N0", CultureInfo.InvariantCulture)} بلا سجل (مش بيتخصم)";
    }

    [RelayCommand]
    private async Task ChangeDateAsync()
    {
        await LoadDayAsync();
    }

    [RelayCommand]
    private async Task SaveDayAsync()
    {
        HasMessage = false;
        var workDate = ParseWorkDate();

        var broken = Rows.FirstOrDefault(r => r.HasTimeError);
        if (broken is not null)
        {
            Message = $"الانصراف لازم يكون بعد الحضور — راجع {broken.Name}.";
            HasMessage = true;
            return;
        }

        var result = await _attendance.SaveDayAsync(workDate, Rows.Select(r => r.ToEntry()).ToList());
        Message = result.IsFailure
            ? result.Error.Message
            : $"اتحفظ حضور {result.Value} موظف يوم {workDate:dd/MM/yyyy}.";
        HasMessage = true;

        if (result.IsSuccess)
        {
            await LoadDayAsync();
            AllamErp.Wpf.Navigation.ShellNavigation.Toast(Message);
        }
    }

    [RelayCommand]
    private void SelectTab(string? key)
    {
        IsDayTab = key is null or "day";
        IsImportTab = key == "import";
        IsShiftTab = key == "shift";
    }

    /// <summary>قراءة ملف تصدير الجهاز (نص) في مربع الاستيراد.</summary>
    [RelayCommand]
    private void ReadFile()
    {
        HasMessage = false;
        try
        {
            var path = ImportPath.Trim();
            if (path.Length == 0)
            {
                Message = "اكتب مسار ملف التصدير الأول.";
                HasMessage = true;
                return;
            }

            ImportText = System.IO.File.ReadAllText(path);
            Message = $"اتقرأ الملف ({(ImportText.Length).ToString("N0", CultureInfo.InvariantCulture)} حرف). اضغط معاينة.";
            HasMessage = true;
        }
        catch (Exception exception)
        {
            Message = $"مش عارف أقرأ الملف: {exception.Message}";
            HasMessage = true;
        }
    }

    /// <summary>معاينة البصمات: مين هيتحسب ومين هيتخطى — قبل أي حفظ.</summary>
    [RelayCommand]
    private async Task PreviewImportAsync()
    {
        HasMessage = false;
        if (string.IsNullOrWhiteSpace(ImportText))
        {
            Message = "الصق محتوى ملف الجهاز أو اقرأ الملف الأول.";
            HasMessage = true;
            return;
        }

        _preview = await _import.PreviewAsync(ImportText, SelectedDevice?.Code);
        PreviewRows.Clear();
        foreach (var row in _preview.Rows) PreviewRows.Add(row);

        HasPreview = PreviewRows.Count > 0;
        ImportSummaryLabel = _preview.DeviceProblem is not null
            ? _preview.DeviceProblem
            : $"{(_preview.TotalLines).ToString("N0", CultureInfo.InvariantCulture)} بصمة · {(_preview.Ready).ToString("N0", CultureInfo.InvariantCulture)} جاهزة · " +
              $"{(_preview.Skipped).ToString("N0", CultureInfo.InvariantCulture)} متخطية · {(_preview.Problems).ToString("N0", CultureInfo.InvariantCulture)} مشكلة";
    }

    [RelayCommand]
    private async Task ApplyImportAsync()
    {
        HasMessage = false;
        if (_preview is null)
        {
            Message = "اعمل معاينة الأول.";
            HasMessage = true;
            return;
        }

        var result = await _import.ApplyAsync(_preview);
        if (result.IsFailure)
        {
            Message = result.Error.Message;
            HasMessage = true;
            return;
        }

        Message = $"اتسجل {result.Value} يوم حضور من ملف الجهاز.";
        HasMessage = true;
        AllamErp.Wpf.Navigation.ShellNavigation.Toast(Message);
        _preview = null;
        PreviewRows.Clear();
        HasPreview = false;
        ImportText = string.Empty;
        ImportSummaryLabel = string.Empty;
        await LoadDayAsync();
    }

    [RelayCommand]
    private void ClearPreview()
    {
        _preview = null;
        PreviewRows.Clear();
        HasPreview = false;
        ImportSummaryLabel = string.Empty;
        ImportText = string.Empty;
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

        if (!TimeOnly.TryParseExact(NewShiftStart.Trim(), new[] { "HH:mm", "H:mm" },
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var start)
            || !TimeOnly.TryParseExact(NewShiftEnd.Trim(), new[] { "HH:mm", "H:mm" },
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var end))
        {
            Message = "وقت الوردية لازم يكون بالشكل 09:00.";
            HasMessage = true;
            return;
        }

        if (!AllamErp.Shared.ArabicInput.TryInt(NewShiftGrace, out var grace) || grace < 0)
        {
            Message = "دقايق السماح لازم تكون رقم صحيح من غير سالب.";
            HasMessage = true;
            return;
        }

        if (!AllamErp.Shared.ArabicInput.TryNumber(NewShiftPerMinute, out var perMinute) || perMinute < 0m)
        {
            Message = "خصم الدقيقة لازم يكون رقم من غير سالب.";
            HasMessage = true;
            return;
        }

        _db.Shifts.Add(new Shift
        {
            Name = NewShiftName.Trim(),
            StartTime = start,
            EndTime = end,
            GraceMinutes = grace,
            LateDeductionPerMin = perMinute,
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
            Message = "اختار الموظف والوردية.";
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

    private DateOnly ParseWorkDate() =>
        DateOnly.TryParseExact(WorkDateText.Trim(), AppDate.AcceptedFormats, CultureInfo.InvariantCulture, DateTimeStyles.None,
            out var value)
            ? value
            : _clock.Today;

    private async Task<decimal> GetSettingAsync(string key, decimal fallback)
    {
        var setting = await _db.AppSettings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == key);
        return decimal.TryParse(setting?.Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var value)
            ? value
            : fallback;
    }

    private static int ParseInt(string? text) =>
        AllamErp.Shared.ArabicInput.TryInt(text, out var parsedInt) ? parsedInt : 0;

    private static decimal ParseDecimal(string? text) =>
        AllamErp.Shared.ArabicInput.TryNumber(text, out var parsedNumber) ? parsedNumber : 0m;
}
