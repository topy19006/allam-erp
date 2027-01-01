using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

public sealed record LeaveEmployeeOption(int Id, string Label) { public override string ToString() => Label; }

public sealed record LeaveTypeOption(string Key, string Label) { public override string ToString() => Label; }

/// <summary>سطر طلب إجازة في الشاشة.</summary>
public sealed record LeaveRequestVm(int Id, string Employee, string TypeLabel, string From, string To, string Days,
    string StatusLabel, bool IsPending, bool IsApproved);

/// <summary>رصيد موظف: السنوية من جدول الأرصدة، والمرضية بسقف من الإعدادات.</summary>
public sealed record LeaveBalanceVm(string Employee, string AnnualEntitled, string AnnualCarried, string AnnualUsed,
    string AnnualAvailable, string SickEntitlement, string SickUsed, string SickAvailable, string UnpaidUsed,
    string CasualUsed, string PendingDays);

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
/// الإجازات: طلب بأنواعه (سنوية/مرضية/بدون أجر/عارضة)، اعتماد بخصم الرصيد،
/// أرصدة كل نوع على حدة، ترحيل السنة الجديدة، وإلغاء طلب معتمد بيرجّع الرصيد.
/// كل الحساب في <see cref="LeaveService"/> — الشاشة بتعرض وبتنفذ بس.
/// </summary>
public sealed partial class LeavesViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "SaveEntitlementCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private readonly IAppDbContext _db;
    private readonly IClock _clock;
    private readonly LeaveService _leaves;
    private DateOnly _calendarMonth = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    private List<LeaveRequestRow> _requests = new();

    public LeavesViewModel(IAppDbContext db, IClock clock, LeaveService leaves)
    {
        _db = db;
        _clock = clock;
        _leaves = leaves;
    }

    public ObservableCollection<LeaveEmployeeOption> Employees { get; } = new();
    public ObservableCollection<LeaveRequestVm> Requests { get; } = new();
    public ObservableCollection<LeaveBalanceVm> Balances { get; } = new();

    /// <summary>كل الطلبات والأرصدة زي ما نزلت — البحث بيفلتر منها من غير رجوع للداتابيز.</summary>
    private readonly List<LeaveRequestVm> _allRequests = new();
    private readonly List<LeaveBalanceVm> _allBalances = new();

    /// <summary>فلتر بحث باسم الموظف أو نوع الإجازة أو حالتها.</summary>
    /// <summary>مفيش إعداد رصيد سنوي ⇒ بانر على الشاشة، مش أصفار صامتة.</summary>
    [ObservableProperty] private bool hasEntitlementWarning;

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
        Requests.Clear();
        foreach (var request in _allRequests)
        {
            if (term.Length == 0
                || request.Employee.Contains(term, StringComparison.OrdinalIgnoreCase)
                || request.TypeLabel.Contains(term, StringComparison.OrdinalIgnoreCase)
                || request.StatusLabel.Contains(term, StringComparison.OrdinalIgnoreCase))
                Requests.Add(request);
        }

        Balances.Clear();
        foreach (var balance in _allBalances)
        {
            if (term.Length == 0 || balance.Employee.Contains(term, StringComparison.OrdinalIgnoreCase))
                Balances.Add(balance);
        }
    }
    public ObservableCollection<LeaveCalendarDay> CalendarDays { get; } = new();
    public ObservableCollection<string> SelectedDayNames { get; } = new();
    public ObservableCollection<LeaveCalendarHeader> CalendarHeaders { get; } = new()
    {
        new("سبت"), new("حد"), new("اثنين"), new("ثلاثاء"), new("أربعاء"), new("خميس"), new("جمعة")
    };

    public IReadOnlyList<LeaveTypeOption> Types { get; } = LeaveTypes.All
        .Select(key => new LeaveTypeOption(key, LeaveTypes.Label(key)))
        .ToList();

    [ObservableProperty] private LeaveEmployeeOption? selectedEmployee;
    [ObservableProperty] private LeaveTypeOption? selectedType;
    [ObservableProperty] private string fromText = string.Empty;
    [ObservableProperty] private string toText = string.Empty;
    [ObservableProperty] private string daysPreviewLabel = string.Empty;
    [ObservableProperty] private string reasonText = "رفض من شاشة الإجازات";
    [ObservableProperty] private string annualEntitlementText = "21";
    [ObservableProperty] private string sickEntitlementText = "0";

    [ObservableProperty] private string pendingCountLabel = "0";
    [ObservableProperty] private string approvedDaysLabel = "0";
    [ObservableProperty] private string totalAvailableLabel = "0";
    [ObservableProperty] private string yearLabel = string.Empty;

    [ObservableProperty] private bool isRequestsTab = true;
    [ObservableProperty] private bool isBalancesTab;
    [ObservableProperty] private bool isCalendarTab;

    [ObservableProperty] private string calendarMonthLabel = string.Empty;
    [ObservableProperty] private string selectedDayLabel = "اختار يوم من التقويم تشوف مين غايب";
    [ObservableProperty] private string? message;
    [ObservableProperty] private bool hasMessage;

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
        Employees.Clear();
        foreach (var employee in await _db.Employees.AsNoTracking()
                     .Where(e => !e.IsDeleted && e.Status == "active").OrderBy(e => e.FullName).ToListAsync())
            Employees.Add(new LeaveEmployeeOption(employee.Id, employee.FullName));

        SelectedEmployee ??= Employees.FirstOrDefault();
        SelectedType ??= Types.FirstOrDefault();

        var today = _clock.Today;
        if (FromText.Length == 0) FromText = today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        if (ToText.Length == 0) ToText = today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);

        var annual = await _db.AppSettings.AsNoTracking()
            .FirstOrDefaultAsync(s => s.Key == SettingKeys.AnnualLeaveDays);
        if (annual is not null) AnnualEntitlementText = annual.Value;

        // مفيش إعداد سنوي ⇒ كل الأرصدة بتتسجل صفر وكل طلب «سنوية» بيترفض. البانر بيقول
        // السبب على الشاشة اللي بيحصل فيها الرفض، مش في رسالة لوحدها وقت الاعتماد.
        HasEntitlementWarning = annual is null
            || !decimal.TryParse(annual.Value, NumberStyles.Any, CultureInfo.InvariantCulture, out var parsedAnnual)
            || parsedAnnual <= 0m;

        var sick = await _db.AppSettings.AsNoTracking()
            .FirstOrDefaultAsync(s => s.Key == SettingKeys.SickLeaveDays);
        if (sick is not null) SickEntitlementText = sick.Value;

        await RefreshAsync();

        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        var completed = false;
        BeginLoadVisual();
    try
    {
        var year = _clock.Today.Year;
        YearLabel = year.ToString(CultureInfo.InvariantCulture);

        _requests = (await _leaves.RequestsAsync(year)).ToList();

        _allRequests.Clear();
        foreach (var request in _requests)
        {
            _allRequests.Add(new LeaveRequestVm(request.Id, request.Name, LeaveTypes.Label(request.LeaveType),
                request.FromDate.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture),
                request.ToDate.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture),
                request.Days.ToString("N0", CultureInfo.InvariantCulture), StatusLabel(request.Status),
                request.Status == "pending", request.Status == "approved"));
        }

        _allBalances.Clear();
        var sheet = await _leaves.BalanceSheetAsync(year);
        foreach (var row in sheet)
        {
            // «صفر» مش بديل عن «مش متسجل»: رصيد سنوي مش متسجل بيظهر «مفيش رصيد متسجل»
            // بدل «0.00»، وسقف مرضية مش متسجل بيظهر «مفيش سقف متسجل» بدل «بدون سقف».
            var annualAvailable = AnnualAvailableLabel(row.AnnualEntitlement, row.AnnualAvailable);
            var sickAvailable = SickAvailableLabel(row.SickEntitlement, row.SickAvailable);

            _allBalances.Add(new LeaveBalanceVm(row.Name, N(row.AnnualEntitlement), N(row.AnnualCarried),
                N(row.AnnualUsed), annualAvailable, N(row.SickEntitlement), N(row.SickUsed),
                sickAvailable, N(row.UnpaidUsed),
                N(row.CasualUsed), N(row.PendingDays)));
        }

        ApplySearchFilter();

        // العدادات دي لكل الطلبات؛ البحث بيضيّق الجدول بس — فلما يكون فيه بحث بنكتب الاتنين،
        // وإلا «٣ معلق» فوق جدول فيه صف واحد بيقرا كأنه عدّ الصفوف.
        var pendingAll = _requests.Count(r => r.Status == "pending");
        var approvedAll = _requests.Where(r => r.Status == "approved").Sum(r => r.Days);
        var filtered = !string.IsNullOrWhiteSpace(SearchText);
        PendingCountLabel = filtered
            ? $"{pendingAll.ToString("N0", CultureInfo.InvariantCulture)} (كل الطلبات) · المعروض: "
              + Requests.Count(r => r.IsPending).ToString("N0", CultureInfo.InvariantCulture)
            : pendingAll.ToString("N0", CultureInfo.InvariantCulture);
        ApprovedDaysLabel = filtered
            ? $"{approvedAll.ToString("N0", CultureInfo.InvariantCulture)} (كل الطلبات) · المعروض: "
              + Requests.Count(r => r.IsApproved).ToString("N0", CultureInfo.InvariantCulture) + " طلب"
            : approvedAll.ToString("N0", CultureInfo.InvariantCulture);
        TotalAvailableLabel = N(sheet.Sum(r => r.AnnualAvailable));

        BuildCalendar();
        UpdateDaysPreview();

        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    /// <summary>عدد أيام الطلب من التاريخين — نفس اللي الخدمة بتحسبه (كل يوم في المدى).</summary>
    private void UpdateDaysPreview()
    {
        if (!TryParse(FromText, out var from) || !TryParse(ToText, out var to) || to < from)
        {
            DaysPreviewLabel = "التواريخ مش مظبوطة";
            return;
        }

        var days = to.DayNumber - from.DayNumber + 1;
        DaysPreviewLabel = $"{days.ToString("N0", CultureInfo.InvariantCulture)} يوم";
    }

    partial void OnFromTextChanged(string value) => UpdateDaysPreview();
    partial void OnToTextChanged(string value) => UpdateDaysPreview();

    [RelayCommand]
    private void SelectTab(string? key)
    {
        IsRequestsTab = key is null or "requests";
        IsBalancesTab = key == "balances";
        IsCalendarTab = key == "calendar";
    }

    [RelayCommand]
    private async Task AddAsync()
    {
        HasMessage = false;
        if (SelectedEmployee is null || SelectedType is null)
        {
            Show("اختار الموظف ونوع الإجازة.");
            return;
        }

        if (!TryParse(FromText, out var from) || !TryParse(ToText, out var to))
        {
            Show("التواريخ لازم تكون بالشكل 2026-12-22.");
            return;
        }

        var result = await _leaves.RequestAsync(SelectedEmployee.Id, SelectedType.Key, from, to);
        if (result.IsFailure)
        {
            Show(result.Error.Message);
            return;
        }

        Show($"اتسجل طلب {LeaveTypes.Label(SelectedType.Key)} {result.Value.Days} يوم لـ {SelectedEmployee.Label} — مستني الاعتماد.");
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task ApproveAsync(LeaveRequestVm? row)
    {
        HasMessage = false;
        if (row is null) return;

        var result = await _leaves.ApproveAsync(row.Id);
        Show(result.IsFailure ? result.Error.Message : $"اتعمدت إجازة {row.Employee} ({row.Days} يوم).");
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task RejectAsync(LeaveRequestVm? row)
    {
        HasMessage = false;
        if (row is null) return;

        var result = await _leaves.RejectAsync(row.Id, ReasonText);
        Show(result.IsFailure ? result.Error.Message : $"اترفض طلب {row.Employee}.");
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task CancelAsync(LeaveRequestVm? row)
    {
        HasMessage = false;
        if (row is null) return;

        var result = await _leaves.CancelAsync(row.Id, ReasonText);
        Show(result.IsFailure
            ? result.Error.Message
            : $"اتلغى طلب {row.Employee} ورجع رصيده.");
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task SaveEntitlementAsync()
    {
        HasMessage = false;
        if ((string.IsNullOrWhiteSpace(AnnualEntitlementText) || !AllamErp.Shared.ArabicInput.TryNumber(AnnualEntitlementText, out var annual))
            || annual < 0m)
        {
            Show("رصيد الإجازة السنوية لازم يكون رقم.");
            return;
        }

        if ((string.IsNullOrWhiteSpace(SickEntitlementText) || !AllamErp.Shared.ArabicInput.TryNumber(SickEntitlementText, out var sick))
            || sick < 0m)
        {
            Show("سقف الإجازة المرضية لازم يكون رقم (0 = بدون سقف).");
            return;
        }

        var year = _clock.Today.Year;
        var first = await _leaves.SetEntitlementAsync(LeaveTypes.Annual, annual, year);
        if (first.IsFailure)
        {
            Show(first.Error.Message);
            return;
        }

        var second = await _leaves.SetEntitlementAsync(LeaveTypes.Sick, sick, year);
        Show(second.IsFailure ? second.Error.Message : "اتحفظ رصيد السنة وسقف المرضية.");
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task CarryForwardAsync()
    {
        HasMessage = false;
        var result = await _leaves.CarryForwardAsync(_clock.Today.Year);
        Show(result.IsFailure ? result.Error.Message : CarryForwardSummary(result.Value.Carried, result.Value.SkippedNames));
        await RefreshAsync();
    }

    /// <summary>
    /// رصيد السنة: صفر مش بديل عن «مش متسجل». الرقم المخزّن ممكن يكون 0 لأن الإعداد ناقص،
    /// والشاشة لازم تقول السبب — وإلا المستخدم يفتكر إن الموظف رصيده صفر فعلًا.
    /// </summary>
    internal static string AnnualAvailableLabel(decimal entitlement, decimal available) =>
        entitlement <= 0m ? "مفيش رصيد متسجل" : available.ToString("N2", CultureInfo.InvariantCulture);

    /// <summary>سقف المرضية: صفر = مفيش سقف متسجل (مش «بدون سقف» — دي حالة تانية).</summary>
    internal static string SickAvailableLabel(decimal entitlement, decimal? available) =>
        available is null
            ? (entitlement <= 0m ? "مفيش سقف متسجل" : "بدون سقف")
            : available.Value.ToString("N2", CultureInfo.InvariantCulture);

    /// <summary>
    /// «رحّل 9» لوحدها بتخفي إن فيه ناس اتخطّوا — والاتنين لازم يبانوا مع أسماء المتخطّين.
    /// </summary>
    private static string CarryForwardSummary(int carried, IReadOnlyList<string> skipped) =>
        skipped.Count == 0
            ? $"اترحّل رصيد {carried} موظف للسنة الجديدة."
            : $"اترحّل رصيد {carried} موظف · اتخطى {skipped.Count} ({string.Join("، ", skipped)}) — رصيد السنة مش مسجل.";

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
            ? $"{day.Date:dd/MM/yyyy} — مفيش أجازات"
            : $"{day.Date:dd/MM/yyyy} — غايب {day.Count}";
    }

    private void BuildCalendar()
    {
        CalendarDays.Clear();
        CalendarMonthLabel = _calendarMonth.ToString("yyyy-MM", CultureInfo.InvariantCulture);

        var approved = _requests.Where(r => r.Status == "approved").ToList();
        var first = _calendarMonth;
        // أسبوع مصري: السبت أول الأسبوع.
        var offset = ((int)first.DayOfWeek + 1) % 7;
        var start = first.AddDays(-offset);

        for (var i = 0; i < 42; i++)
        {
            var date = start.AddDays(i);
            var names = approved
                .Where(r => r.FromDate <= date && r.ToDate >= date)
                .Select(r => r.Name)
                .Distinct()
                .ToList();
            CalendarDays.Add(new LeaveCalendarDay(date, date.Month == first.Month, names));
        }

        SelectedDayNames.Clear();
        SelectedDayLabel = "اختار يوم من التقويم تشوف مين غايب";
    }

    private static bool TryParse(string? text, out DateOnly value) =>
        DateOnly.TryParseExact((text ?? string.Empty).Trim(), AppDate.AcceptedFormats, CultureInfo.InvariantCulture,
            DateTimeStyles.None, out value);

    private static string N(decimal value) => value.ToString("0.#", CultureInfo.InvariantCulture);

    private static string StatusLabel(string status) => status switch
    {
        "approved" => "معتمدة",
        "rejected" => "مرفوضة",
        "cancelled" => "ملغية",
        _ => "معلّقة"
    };

    private void Show(string text)
    {
        Message = text;
        HasMessage = !string.IsNullOrWhiteSpace(text);
    }
}
