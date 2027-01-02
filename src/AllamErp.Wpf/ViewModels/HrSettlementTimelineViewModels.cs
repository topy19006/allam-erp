using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

public sealed record SettlementLineUiRow(string Description, string Amount, string Kind);

/// <summary>
/// بند ١٥٢: مخالصة نهاية الخدمة — راتب آخر شهر، إجازات غير مستخدمة، مكافأة نهاية الخدمة،
/// سلف متبقية، وعهدة لم ترجع، وصافي المخالصة قبل التنفيذ.
/// </summary>
public sealed partial class HrSettlementCalcViewModel : ObservableObject
{
    private readonly SettlementService _settlement;
    private readonly IAppDbContext _db;
    private readonly IClock _clock;

    public HrSettlementCalcViewModel(SettlementService settlement, IAppDbContext db, IClock clock)
    {
        _settlement = settlement;
        _db = db;
        _clock = clock;
    }

    public ObservableCollection<KeyValuePair<int, string>> Employees { get; } = new();
    public ObservableCollection<SettlementLineUiRow> Lines { get; } = new();

    [ObservableProperty] private KeyValuePair<int, string> selectedEmployee;
    [ObservableProperty] private string exitReason = "استقالة";
    [ObservableProperty] private string message = string.Empty;
    [ObservableProperty] private bool hasMessage;
    // «—» مش «0»: قبل أي حساب مفيش نتيجة، ورقم صفر معناه «اتحسب وطلع صفر» — فرق كبير
    // لمحاسب بياخد الرقم ويدفعه للموظف.
    [ObservableProperty] private string netLabel = "—";
    [ObservableProperty] private string yearsLabel = "—";
    [ObservableProperty] private string leaveLabel = "—";

    /// <summary>فيه نتيجة محسوبة على الشاشة ولا لسه.</summary>
    [ObservableProperty] private bool hasResult;

    /// <summary>عنوان الحالة الفاضية — بيتغيّر حسب السبب الحقيقي، مش نص ثابت.</summary>
    [ObservableProperty] private string emptyTitle = "مفيش بنود مخالصة";
    /// <summary>شرح الحالة الفاضية: مفيش موظفين / الموظف مختار والنتيجة لسه / الحساب ماوصلش لبنود.</summary>
    [ObservableProperty] private string emptyHint = "اختار موظف من فوق عشان نحسب مخالصته.";

    /// <summary>
    /// الشاشة بتقول سبب فاضيها الحقيقي: مفيش موظفين ⇒ ضيف موظف؛ موظف مختار ومفيش نتيجة ⇒ الحساب
    /// ماشتغلش/فشل؛ وفيه نتيجة من غير بنود ⇒ مفيش بنود للموظف. النص الثابت كان بيقول «اختار موظف»
    /// والموظف مختار — كدب على المستخدم.
    /// </summary>
    private void UpdateEmptyState()
    {
        if (Employees.Count == 0)
        {
            EmptyTitle = "مفيش موظفين على رأس العمل";
            EmptyHint = "ضيف الموظف من «موظف جديد / تعديل» الأول — وبعدها المخالصة هتتحسب هنا.";
            return;
        }

        if (SelectedEmployee.Key == 0)
        {
            EmptyTitle = "اختار موظف";
            EmptyHint = "اختار موظف من فوق عشان نحسب مخالصته.";
            return;
        }

        if (!HasResult)
        {
            EmptyTitle = "الحساب ماشتغلش";
            EmptyHint = "شوف الرسالة فوق — الحساب ماوصلش لبنود. اضغط «حساب المخالصة» بعد ما تظبّط السبب.";
            return;
        }

        EmptyTitle = "مفيش بنود للموظف ده";
        EmptyHint = "الحساب رجع من غير بنود — راجع رصيد الإجازات وسجلات الحضور.";
    }

    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);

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
        var loadOk = false;
        BeginLoadVisual();
    try
    {
        if (Employees.Count == 0)
        {
            var employees = await _db.Employees.AsNoTracking().Where(e => !e.IsDeleted && e.Status == "active")
                .OrderBy(e => e.FullName).Select(e => new { e.Id, e.FullName }).ToListAsync();
            foreach (var employee in employees)
                Employees.Add(new KeyValuePair<int, string>(employee.Id, employee.FullName));
            if (Employees.Count > 0 && SelectedEmployee.Key == 0) SelectedEmployee = Employees[0];
        }

        // الشاشة بتحسب لوحدها للموظف المختار. قبل كده كانت بتفتح على «0 سنة · مفيش بنود»
        // والمستخدم لازم يدوس زرار — فكانت بتعرض صفر كأنه نتيجة (والموظف متعيّن من ٤ سنين).
        if (SelectedEmployee.Key != 0) await CalculateAsync();

        UpdateEmptyState();
        loadOk = true;
    }
    finally
    {
        EndLoadVisual(loadOk);
    }
    }

    /// <summary>تغيير الموظف بيعيد الحساب فورًا — الشاشة مالهاش حالة «رقم قديم لموظف تاني».</summary>
    partial void OnSelectedEmployeeChanged(KeyValuePair<int, string> value)
    {
        if (value.Key != 0) _ = CalculateAsync();
    }

    [RelayCommand]
    private async Task CalculateAsync()
    {
        if (SelectedEmployee.Key == 0)
        {
            Show("اختار الموظف");
            UpdateEmptyState();
            return;
        }

        var result = await _settlement.CalculateAsync(SelectedEmployee.Key);
        if (result is null)
        {
            HasResult = false;
            NetLabel = "—";
            YearsLabel = "—";
            LeaveLabel = "—";
            Show("الموظف غير موجود");
            UpdateEmptyState();
            return;
        }

        Lines.Clear();
        foreach (var line in result.Lines)
        {
            Lines.Add(new SettlementLineUiRow(line.Description, Money(line.Amount),
                line.IsEarning ? "مستحق" : "خصم"));
        }

        HasResult = true;
        NetLabel = Money(result.NetSettlement);
        YearsLabel = result.YearsOfService.ToString("0.##", CultureInfo.InvariantCulture);
        LeaveLabel = result.LeaveDays.ToString("0.#", CultureInfo.InvariantCulture);
        Show($"مخالصة {result.EmployeeName} في {result.AsOf:dd/MM/yyyy}");
        UpdateEmptyState();
    }

    [RelayCommand]
    private async Task FinalizeAsync()
    {
        if (SelectedEmployee.Key == 0)
        {
            Show("اختار الموظف");
            return;
        }

        if (string.IsNullOrWhiteSpace(ExitReason))
        {
            Show("سبب الخروج مطلوب");
            return;
        }

        var result = await _settlement.FinalizeAsync(SelectedEmployee.Key, _clock.Today, ExitReason);
        Show(result.IsFailure ? result.Error.Message : "اتنفذت التصفية — الموظف اتقفل والسلف اتقفلت");
        if (result.IsSuccess)
        {
            Employees.Clear();
            HasResult = false;
            NetLabel = "—";
            YearsLabel = "—";
            LeaveLabel = "—";
            await LoadAsync();
        }
    }

    private void Show(string text)
    {
        Message = text;
        HasMessage = !string.IsNullOrWhiteSpace(text);
    }
}

public sealed record TimelineUiRow(string Date, string Kind, string Title, string Detail);

/// <summary>
/// بند ١٥٣: تايم لاين ملف الموظف — تعيين، ترقية، تعديل راتب، جزاء، إجازة، عقد، تقييم، سلفة.
/// </summary>
public sealed partial class HrTimelineViewModel : ObservableObject
{
    private readonly EmployeesQueryService _employees;
    private readonly IAppDbContext _db;

    public HrTimelineViewModel(EmployeesQueryService employees, IAppDbContext db)
    {
        _employees = employees;
        _db = db;
    }

    public ObservableCollection<KeyValuePair<int, string>> Employees { get; } = new();
    public ObservableCollection<TimelineUiRow> Events { get; } = new();

    private readonly List<TimelineUiRow> _allEvents = new();

    /// <summary>بحث محلي في أحداث الموظف — مش بيروح للداتابيز ولا بيعيد التحميل.</summary>
    [ObservableProperty] private string searchText = string.Empty;

    /// <summary>في بحث شغال؟ الـEmptyState بيفرّق بين «مفيش نتائج للبحث» و«مفيش داتا».</summary>
    [ObservableProperty] private bool isSearching;

    [ObservableProperty] private KeyValuePair<int, string> selectedEmployee;
    [ObservableProperty] private string countLabel = "0";

    /// <summary>رسالة الشاشة: البانر في الأعلى بيظهرها لما التحميل يفشل (كان مربوط ومش موجود).</summary>
    [ObservableProperty] private string message = string.Empty;
    [ObservableProperty] private bool hasMessage;

    private void ShowMessage(string text)
    {
        Message = text;
        HasMessage = !string.IsNullOrWhiteSpace(text);
    }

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
        var loadOk = false;
        BeginLoadVisual();
        try
        {
        try
        {
            if (Employees.Count == 0)
            {
                var employees = await _db.Employees.AsNoTracking().Where(e => !e.IsDeleted)
                    .OrderBy(e => e.FullName).Select(e => new { e.Id, e.FullName }).ToListAsync();
                foreach (var employee in employees)
                    Employees.Add(new KeyValuePair<int, string>(employee.Id, employee.FullName));
                if (Employees.Count > 0) SelectedEmployee = Employees[0];
            }

            await LoadTimelineAsync();
            ShowMessage(string.Empty);
        }
        catch (Exception ex)
        {
            ShowMessage($"تعذّر تحميل تايم لاين الموظف: {ex.Message}");
        }
                loadOk = true;
        }
        finally
        {
            EndLoadVisual(loadOk);
        }
    }

    [RelayCommand]
    private async Task LoadTimelineAsync()
    {
        if (SelectedEmployee.Key == 0) return;

        var events = await _employees.TimelineAsync(SelectedEmployee.Key);
        _allEvents.Clear();
        foreach (var item in events)
        {
            _allEvents.Add(new TimelineUiRow(item.Date.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture), KindLabel(item.Kind), item.Title,
                item.Detail ?? string.Empty));
        }

        ApplySearch();
    }

    partial void OnSearchTextChanged(string value) => ApplySearch();

    /// <summary>بحث محلي في أحداث الموظف بالنوع أو العنوان أو التفاصيل أو التاريخ — من غير إعادة تحميل.</summary>
    private void ApplySearch()
    {
        var term = (SearchText ?? string.Empty).Trim();
        IsSearching = term.Length > 0;
        Events.Clear();
        foreach (var row in _allEvents)
        {
            if (term.Length == 0
                || row.Kind.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Title.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Detail.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Date.Contains(term, StringComparison.OrdinalIgnoreCase))
                Events.Add(row);
        }

        CountLabel = Events.Count.ToString(CultureInfo.InvariantCulture);
    }

    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    private static string KindLabel(string kind) => kind switch
    {
        "hired" => "تعيين",
        "promoted" => "ترقية",
        "transferred" => "نقل",
        "terminated" => "إنهاء خدمة",
        "salary" => "راتب",
        "bonus" => "مكافأة",
        "penalty" => "جزاء",
        "leave" => "إجازة",
        "contract" => "عقد",
        "evaluation" => "تقييم",
        "loan" => "سلفة",
        "document" => "مستند",
        _ => kind
    };
}
