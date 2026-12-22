using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

public sealed record LeaveEmployeeOption(int Id, string Label);

public sealed record LeaveRow(int Id, string Employee, string Type, string From, string To, string Days,
    string StatusLabel, bool IsPending);

public sealed record LeaveBalanceRow(string Employee, string Entitled, string Taken, string Remaining);

/// <summary>يوم في تقويم الأجازات: مين غايب فيه وكام واحد.</summary>
public sealed class LeaveCalendarDay
{
    public LeaveCalendarDay(DateOnly date, bool inMonth, IReadOnlyList<string> names)
    {
        Date = date;
        InMonth = inMonth;
        Names = names;
        DayLabel = date.Day.ToString("N0", CultureInfo.InvariantCulture);
        Count = names.Count;
        HasLeave = names.Count > 0;
        Tooltip = names.Count == 0 ? "مفيش أجازات" : string.Join(" · ", names);
        IsToday = date == DateOnly.FromDateTime(DateTime.Today);
    }

    public DateOnly Date { get; }
    public bool InMonth { get; }
    public IReadOnlyList<string> Names { get; }
    public string DayLabel { get; }
    public int Count { get; }
    public bool HasLeave { get; }
    public string Tooltip { get; }
    public bool IsToday { get; }
    public string CountLabel => Count == 0 ? string.Empty : Count.ToString("N0", CultureInfo.InvariantCulture);
}

/// <summary>اسم يوم في رأس التقويم.</summary>
public sealed record LeaveCalendarHeader(string Name);

/// <summary>
/// الإجازات والرصيد: طلب إجازة وموافقة، ورصيد لكل موظف يقل بالطلب المعتمد.
/// </summary>
public sealed partial class LeavesViewModel : ObservableObject
{
    private const string EntitlementKey = "hr.leave.annual.days";

    private readonly IAppDbContext _db;
    private readonly IClock _clock;

    public LeavesViewModel(IAppDbContext db, IClock clock)
    {
        _db = db;
        _clock = clock;
    }

    public ObservableCollection<LeaveEmployeeOption> Employees { get; } = new();
    public ObservableCollection<LeaveRow> Rows { get; } = new();
    public ObservableCollection<LeaveBalanceRow> Balances { get; } = new();
    public ObservableCollection<string> Types { get; } = new() { "annual", "sick", "unpaid", "casual" };

    public ObservableCollection<LeaveCalendarDay> CalendarDays { get; } = new();
    public ObservableCollection<string> SelectedDayNames { get; } = new();
    public ObservableCollection<LeaveCalendarHeader> CalendarHeaders { get; } = new()
    {
        new("سبت"), new("حد"), new("اثنين"), new("ثلاثاء"), new("أربعاء"), new("خميس"), new("جمعة")
    };

    [ObservableProperty] private string calendarMonthLabel = string.Empty;
    [ObservableProperty] private string selectedDayLabel = "اختار يوم من التقويم تشوف مين غايب";
    [ObservableProperty] private bool isCalendarTab;
    [ObservableProperty] private bool isRequestsTab = true;
    private DateOnly _calendarMonth = new(DateTime.Today.Year, DateTime.Today.Month, 1);

    [ObservableProperty] private LeaveEmployeeOption? selectedEmployee;
    [ObservableProperty] private string selectedType = "annual";
    [ObservableProperty] private string fromText = string.Empty;
    [ObservableProperty] private string toText = string.Empty;
    [ObservableProperty] private string entitlementText = "21";
    [ObservableProperty] private string pendingCountLabel = "0";
    [ObservableProperty] private string approvedDaysLabel = "0";
    [ObservableProperty] private string? message;
    [ObservableProperty] private bool hasMessage;

    public async Task LoadAsync()
    {
        Employees.Clear();
        foreach (var employee in await _db.Employees.AsNoTracking()
                     .Where(e => !e.IsDeleted && e.Status == "active").OrderBy(e => e.FullName).ToListAsync())
        {
            Employees.Add(new LeaveEmployeeOption(employee.Id, employee.FullName));
        }

        var setting = await _db.AppSettings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == EntitlementKey);
        if (setting is not null) EntitlementText = setting.Value;

        var today = _clock.Today;
        FromText = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        ToText = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        SelectedEmployee ??= Employees.FirstOrDefault();
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        Rows.Clear();
        Balances.Clear();

        var requests = await _db.LeaveRequests.AsNoTracking().OrderByDescending(r => r.Id).Take(150).ToListAsync();
        var employees = await _db.Employees.AsNoTracking().ToDictionaryAsync(e => e.Id, e => e.FullName);

        foreach (var request in requests)
        {
            Rows.Add(new LeaveRow(request.Id,
                employees.TryGetValue(request.EmployeeId, out var name) ? name : "—",
                TypeArabic(request.LeaveType),
                request.FromDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                request.ToDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                request.Days.ToString("N0", CultureInfo.InvariantCulture),
                StatusArabic(request.Status),
                request.Status == "pending"));
        }

        var year = _clock.Today.Year;
        var entitlement = decimal.TryParse(EntitlementText, NumberStyles.Any, CultureInfo.InvariantCulture,
            out var value) ? value : 21m;
        var approved = requests.Where(r => r.Status == "approved" && r.FromDate.Year == year).ToList();

        foreach (var employee in employees)
        {
            var taken = approved.Where(r => r.EmployeeId == employee.Key).Sum(r => r.Days);
            var remaining = entitlement - taken;
            Balances.Add(new LeaveBalanceRow(employee.Value,
                entitlement.ToString("N0", CultureInfo.InvariantCulture),
                taken.ToString("N0", CultureInfo.InvariantCulture),
                (remaining < 0 ? 0 : remaining).ToString("N0", CultureInfo.InvariantCulture)));
        }

        PendingCountLabel = requests.Count(r => r.Status == "pending").ToString("N0", CultureInfo.InvariantCulture);
        ApprovedDaysLabel = approved.Sum(r => r.Days).ToString("N0", CultureInfo.InvariantCulture);

        BuildCalendar(requests, employees);
    }

    /// <summary>تقويم الشهر: كل يوم بيتلوّن لو فيه أجازة معتمدة، والدوس عليه يعرض الأسماء.</summary>
    private void BuildCalendar(List<LeaveRequest> requests, IReadOnlyDictionary<int, string> employees)
    {
        CalendarDays.Clear();
        CalendarMonthLabel = _calendarMonth.ToString("yyyy-MM", CultureInfo.InvariantCulture);

        var approved = requests.Where(r => r.Status == "approved").ToList();
        var first = _calendarMonth;
        var daysInMonth = DateTime.DaysInMonth(first.Year, first.Month);
        // أسبوع مصري: السبت أول الأسبوع.
        var offset = ((int)first.DayOfWeek + 1) % 7;
        var start = first.AddDays(-offset);

        for (var i = 0; i < 42; i++)
        {
            var date = start.AddDays(i);
            var names = approved
                .Where(r => r.FromDate <= date && r.ToDate >= date)
                .Select(r => employees.TryGetValue(r.EmployeeId, out var name) ? name : "—")
                .Distinct()
                .ToList();
            CalendarDays.Add(new LeaveCalendarDay(date, date.Month == first.Month, names));
        }

        SelectedDayNames.Clear();
        SelectedDayLabel = "اختار يوم من التقويم تشوف مين غايب";
    }

    [RelayCommand]
    private async Task PreviousMonthAsync()
    {
        _calendarMonth = _calendarMonth.AddMonths(-1);
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task NextMonthAsync()
    {
        _calendarMonth = _calendarMonth.AddMonths(1);
        await RefreshAsync();
    }

    [RelayCommand]
    private void PickDay(LeaveCalendarDay? day)
    {
        if (day is null) return;
        SelectedDayNames.Clear();
        foreach (var name in day.Names) SelectedDayNames.Add(name);
        SelectedDayLabel = day.Count == 0
            ? $"{day.Date:yyyy-MM-dd} — مفيش أجازات"
            : $"{day.Date:yyyy-MM-dd} — غايب {day.Count}";
    }

    [RelayCommand]
    private void SelectTab(string? key)
    {
        IsRequestsTab = key is null or "requests";
        IsCalendarTab = key == "calendar";
    }

    [RelayCommand]
    private async Task AddAsync()
    {
        HasMessage = false;
        if (SelectedEmployee is null)
        {
            Message = "اختر العامل.";
            HasMessage = true;
            return;
        }

        if (!DateOnly.TryParseExact(FromText.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var from)
            || !DateOnly.TryParseExact(ToText.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var to))
        {
            Message = "التواريخ لازم تكون بالشكل 2026-12-22.";
            HasMessage = true;
            return;
        }

        if (to < from)
        {
            Message = "تاريخ النهاية قبل البداية.";
            HasMessage = true;
            return;
        }

        var days = to.DayNumber - from.DayNumber + 1;
        _db.LeaveRequests.Add(new LeaveRequest
        {
            EmployeeId = SelectedEmployee.Id,
            LeaveType = string.IsNullOrWhiteSpace(SelectedType) ? "annual" : SelectedType,
            FromDate = from,
            ToDate = to,
            Days = days,
            Status = "pending"
        });
        await _db.SaveChangesAsync();

        Message = $"اتسجل طلب إجازة {days} يوم لـ {SelectedEmployee.Label} — مستني الموافقة.";
        HasMessage = true;
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task ApproveAsync(LeaveRow? row)
    {
        HasMessage = false;
        if (row is null) return;

        var request = await _db.LeaveRequests.FirstOrDefaultAsync(r => r.Id == row.Id);
        if (request is null || request.Status != "pending")
        {
            Message = "الطلب مش معلّق.";
            HasMessage = true;
            return;
        }

        request.Status = "approved";
        await _db.SaveChangesAsync();
        Message = "اتوافق على الطلب والرصيد اتحصص.";
        HasMessage = true;
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task RejectAsync(LeaveRow? row)
    {
        HasMessage = false;
        if (row is null) return;

        var request = await _db.LeaveRequests.FirstOrDefaultAsync(r => r.Id == row.Id);
        if (request is null) return;

        request.Status = "rejected";
        await _db.SaveChangesAsync();
        Message = "اترفض الطلب.";
        HasMessage = true;
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task SaveEntitlementAsync()
    {
        HasMessage = false;
        if (!decimal.TryParse(EntitlementText, NumberStyles.Any, CultureInfo.InvariantCulture, out var days)
            || days < 0m)
        {
            Message = "رصيد الإجازة السنوي لازم يكون رقم.";
            HasMessage = true;
            return;
        }

        var setting = await _db.AppSettings.FirstOrDefaultAsync(s => s.Key == EntitlementKey);
        if (setting is null)
        {
            _db.AppSettings.Add(new AppSetting { Key = EntitlementKey, Value = EntitlementText.Trim(), DataType = "decimal" });
        }
        else
        {
            setting.Value = EntitlementText.Trim();
        }

        await _db.SaveChangesAsync();
        Message = "اتحفظ رصيد الإجازة السنوي.";
        HasMessage = true;
        await RefreshAsync();
    }

    private static string TypeArabic(string type) => type switch
    {
        "annual" => "سنوية",
        "sick" => "مرضية",
        "unpaid" => "بدون أجر",
        "casual" => "عارضة",
        _ => type
    };

    private static string StatusArabic(string status) => status switch
    {
        "pending" => "معلّق",
        "approved" => "موافق عليه",
        "rejected" => "مرفوض",
        _ => status
    };
}
