using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

public sealed record DeviceUiRow(int Id, string Code, string Name, string Location, string State);

public sealed record ShiftFactorUiRow(string Name, string Kind, string Window, string Grace, string Normal,
    string Holiday, string Night, string Rounding);

public sealed record AttendanceTodayUiRow(string Name, string Status, string CheckIn, string CheckOut, string Late,
    string Overtime, string Source);

/// <summary>
/// بند ١٤١ + ١٤٢: تسجيل الحضور بمسح كارت الموظف (باركود/QR) أو جهاز بصمة مصرّح،
/// مع منع التسجيل المكرر، وعرض الورديات ونسب الإضافي والتقريب.
/// </summary>
public sealed partial class HrBadgeAttendanceViewModel : ObservableObject
{
    private readonly AttendanceService _attendance;
    private readonly IAppDbContext _db;
    private readonly IClock _clock;

    public HrBadgeAttendanceViewModel(AttendanceService attendance, IAppDbContext db, IClock clock)
    {
        _attendance = attendance;
        _db = db;
        _clock = clock;
    }

    public ObservableCollection<DeviceUiRow> Devices { get; } = new();
    public ObservableCollection<ShiftFactorUiRow> Shifts { get; } = new();
    public ObservableCollection<AttendanceTodayUiRow> Today { get; } = new();

    /// <summary>حضور اليوم زي ما نزل — البحث بيفلتر منه من غير رجوع للداتابيز.</summary>
    private readonly List<AttendanceTodayUiRow> _allToday = new();

    /// <summary>فلتر بحث باسم الموظف أو حالته.</summary>
    [ObservableProperty] private string searchText = string.Empty;

    public bool HasSearchFilter => !string.IsNullOrWhiteSpace(SearchText);

    partial void OnSearchTextChanged(string value)
    {
        OnPropertyChanged(nameof(HasSearchFilter));
        ApplySearchFilter();
    }

    /// <summary>زر «امسح البحث» في الحالة الفاضية.</summary>
    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    private void ApplySearchFilter()
    {
        var term = (SearchText ?? string.Empty).Trim();
        Today.Clear();
        foreach (var row in _allToday)
        {
            if (term.Length == 0
                || row.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Status.Contains(term, StringComparison.OrdinalIgnoreCase))
                Today.Add(row);
        }
    }
    public ObservableCollection<KeyValuePair<string, string>> DeviceChoices { get; } = new();

    [ObservableProperty] private string badgeCode = string.Empty;
    [ObservableProperty] private KeyValuePair<string, string> selectedDevice;
    [ObservableProperty] private string newDeviceCode = string.Empty;
    [ObservableProperty] private string newDeviceName = string.Empty;
    [ObservableProperty] private string message = string.Empty;
    [ObservableProperty] private bool hasMessage;
    [ObservableProperty] private string todayLabel = string.Empty;
    [ObservableProperty] private string presentLabel = "0";
    [ObservableProperty] private string lateLabel = "0";
    [ObservableProperty] private string overtimeLabel = "0";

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

    [RelayCommand]
    public async Task LoadAsync()
    {
        var completed = false;
        BeginLoadVisual();
    try
    {
        TodayLabel = _clock.Today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);

        var devices = await _attendance.DevicesAsync();
        Devices.Clear();
        DeviceChoices.Clear();
        foreach (var device in devices)
        {
            Devices.Add(new DeviceUiRow(device.Id, device.Code, device.Name, device.Location ?? "—",
                device.IsAuthorized ? "مصرّح" : "موقوف"));
            if (device.IsAuthorized)
                DeviceChoices.Add(new KeyValuePair<string, string>(device.Code, $"{device.Name} ({device.Code})"));
        }

        if (SelectedDevice.Key is null && DeviceChoices.Count > 0) SelectedDevice = DeviceChoices[0];

        var shifts = await _db.Shifts.AsNoTracking().OrderBy(s => s.Id).ToListAsync();
        Shifts.Clear();
        foreach (var shift in shifts)
        {
            Shifts.Add(new ShiftFactorUiRow(shift.Name, KindLabel(shift.Kind),
                $"{shift.StartTime:HH\\:mm}-{shift.EndTime:HH\\:mm}",
                $"{shift.GraceMinutes} د", shift.OvertimeFactorNormal.ToString("0.##", CultureInfo.InvariantCulture),
                shift.OvertimeFactorHoliday.ToString("0.##", CultureInfo.InvariantCulture),
                shift.OvertimeFactorNight.ToString("0.##", CultureInfo.InvariantCulture),
                $"{shift.OvertimeRoundingMinutes} د"));
        }

        var day = await _attendance.DayAsync();
        _allToday.Clear();
        foreach (var row in day.Rows)
        {
            _allToday.Add(new AttendanceTodayUiRow(row.Name, StatusLabel(row.Status),
                row.CheckIn?.ToString("HH\\:mm") ?? "—", row.CheckOut?.ToString("HH\\:mm") ?? "—",
                row.LateMinutes == 0 ? "—" : $"{row.LateMinutes} د",
                row.OvertimeHours == 0m ? "—" : row.OvertimeHours.ToString("0.##", CultureInfo.InvariantCulture),
                row.Source == "badge" ? $"كارت ({row.Device})" : "يدوي"));
        }

        ApplySearchFilter();

        PresentLabel = day.Present.ToString(CultureInfo.InvariantCulture);
        LateLabel = day.Late.ToString(CultureInfo.InvariantCulture);
        OvertimeLabel = day.OvertimeHours.ToString("0.##", CultureInfo.InvariantCulture);

        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    [RelayCommand]
    private async Task ClockAsync()
    {
        if (string.IsNullOrWhiteSpace(BadgeCode))
        {
            Show("امسح كارت الموظف الأول");
            return;
        }

        var result = await _attendance.ClockAsync(BadgeCode, SelectedDevice.Key);
        if (result.IsFailure)
        {
            Show(result.Error.Message);
            return;
        }

        var value = result.Value;
        var label = value.Kind == "in" ? "حضور" : "انصراف";
        var extra = value.Kind == "in"
            ? (value.LateMinutes > 0 ? $" — تأخير {value.LateMinutes} دقيقة" : " — في الميعاد")
            : (value.OvertimeHours > 0m ? $" — إضافي {value.OvertimeHours:0.##} ساعة" : string.Empty);

        Show($"{value.EmployeeName}: {label} {value.At:HH\\:mm}{extra}");
        BadgeCode = string.Empty;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task RegisterDeviceAsync()
    {
        var result = await _attendance.RegisterDeviceAsync(NewDeviceCode, NewDeviceName, null);
        Show(result.IsFailure ? result.Error.Message : $"اتسجل الجهاز {result.Value.Code}");
        if (result.IsSuccess)
        {
            NewDeviceCode = string.Empty;
            NewDeviceName = string.Empty;
            await LoadAsync();
        }
    }

    private static string KindLabel(string kind) => kind switch
    {
        "evening" => "مسائي",
        "night" => "ليلي",
        _ => "صباحي"
    };

    private static string StatusLabel(string status) => status switch
    {
        "absent" => "غايب",
        "leave" => "إجازة",
        "mission" => "مهمة",
        "holiday" => "راحة",
        "present" => "حاضر",
        _ => status
    };

    private void Show(string text)
    {
        Message = text;
        HasMessage = !string.IsNullOrWhiteSpace(text);
    }
}
