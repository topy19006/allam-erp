using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using QuestPDF.Fluent;

namespace AllamErp.Wpf.ViewModels;

public sealed record LeaveBalanceUiRow(int EmployeeId, string Code, string Name, string Entitlement, string Carried,
    string Used, string Available);

public sealed record LeaveRequestUiRow(int Id, string Name, string Type, string From, string To, string Days,
    string Status);

/// <summary>
/// بند ١٤٣: أرصدة الإجازات — المستحق والمرحّل والمستخدم والمتاح، اعتماد الطلبات بخصم الرصيد،
/// وترحيل السنة الجديدة بحد أقصى من الإعدادات.
/// </summary>
public sealed partial class HrLeavesViewModel : ObservableObject
{
    private readonly LeaveService _leaves;
    private readonly IClock _clock;

    public HrLeavesViewModel(LeaveService leaves, IClock clock)
    {
        _leaves = leaves;
        _clock = clock;
    }

    public ObservableCollection<LeaveBalanceUiRow> Balances { get; } = new();
    public ObservableCollection<LeaveRequestUiRow> Requests { get; } = new();

    /// <summary>كل الأرصدة والطلبات زي ما نزلت — البحث بيفلتر منها من غير رجوع للداتابيز.</summary>
    private readonly List<LeaveBalanceUiRow> _allBalances = new();
    private readonly List<LeaveRequestUiRow> _allRequests = new();

    /// <summary>فلتر بحث باسم الموظف أو نوع الإجازة أو حالتها.</summary>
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
        Balances.Clear();
        foreach (var balance in _allBalances)
        {
            if (term.Length == 0
                || balance.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
                || balance.Code.Contains(term, StringComparison.OrdinalIgnoreCase))
                Balances.Add(balance);
        }

        Requests.Clear();
        foreach (var request in _allRequests)
        {
            if (term.Length == 0
                || request.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
                || request.Type.Contains(term, StringComparison.OrdinalIgnoreCase)
                || request.Status.Contains(term, StringComparison.OrdinalIgnoreCase))
                Requests.Add(request);
        }
    }

    [ObservableProperty] private LeaveRequestUiRow? selectedRequest;
    [ObservableProperty] private string yearLabel = string.Empty;
    [ObservableProperty] private string message = string.Empty;
    [ObservableProperty] private bool hasMessage;
    [ObservableProperty] private string totalAvailableLabel = "0";
    [ObservableProperty] private string pendingCountLabel = AllamErp.Wpf.Formatting.MoneyFormat.Placeholder;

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
        var year = _clock.Today.Year;
        YearLabel = year.ToString(CultureInfo.InvariantCulture);

        var balances = await _leaves.BalancesAsync(year);
        _allBalances.Clear();
        foreach (var row in balances)
        {
            _allBalances.Add(new LeaveBalanceUiRow(row.EmployeeId, row.Code, row.Name, N(row.Entitlement),
                N(row.Carried), N(row.Used), N(row.Available)));
        }

        TotalAvailableLabel = N(balances.Sum(b => b.Available));

        var requests = await _leaves.RequestsAsync(year);
        _allRequests.Clear();
        foreach (var row in requests)
        {
            _allRequests.Add(new LeaveRequestUiRow(row.Id, row.Name, LeaveTypeLabel(row.LeaveType),
                row.FromDate.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture), row.ToDate.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture),
                row.Days.ToString(CultureInfo.InvariantCulture), StatusLabel(row.Status)));
        }

        ApplySearchFilter();

        PendingCountLabel = requests.Count(r => r.Status == "pending").ToString(CultureInfo.InvariantCulture);
                loadOk = true;
        }
        finally
        {
            EndLoadVisual(loadOk);
        }
    }

    [RelayCommand]
    private async Task ApproveAsync()
    {
        if (SelectedRequest is null)
        {
            Show("اختار طلب إجازة من القائمة");
            return;
        }

        var result = await _leaves.ApproveAsync(SelectedRequest.Id);
        Show(result.IsFailure ? result.Error.Message : $"تم اعتماد إجازة {SelectedRequest.Name}");
        if (result.IsSuccess) await LoadAsync();
    }

    [RelayCommand]
    private async Task RejectAsync()
    {
        if (SelectedRequest is null)
        {
            Show("اختار طلب إجازة من القائمة");
            return;
        }

        var result = await _leaves.RejectAsync(SelectedRequest.Id, "رفض من شاشة الإجازات");
        Show(result.IsFailure ? result.Error.Message : "تم رفض الطلب");
        if (result.IsSuccess) await LoadAsync();
    }

    [RelayCommand]
    private async Task CarryForwardAsync()
    {
        var result = await _leaves.CarryForwardAsync(_clock.Today.Year);
        Show(result.IsFailure
            ? result.Error.Message
            : result.Value.SkippedNames.Count == 0
                ? $"اترحّل رصيد {result.Value.Carried} موظف للسنة الجديدة"
                : $"اترحّل رصيد {result.Value.Carried} موظف · اتخطى {result.Value.Skipped} ({string.Join("، ", result.Value.SkippedNames)}) — رصيد السنة مش مسجل");
        if (result.IsSuccess) await LoadAsync();
    }

    private static string N(decimal value) => value.ToString("0.#", CultureInfo.InvariantCulture);

    private static string LeaveTypeLabel(string type) => type switch
    {
        "sick" => "مرضية",
        "unpaid" => "بدون أجر",
        _ => "سنوية"
    };

    private static string StatusLabel(string status) => status switch
    {
        "approved" => "معتمدة",
        "rejected" => "مرفوضة",
        _ => "معلّقة"
    };

    private void Show(string text)
    {
        Message = text;
        HasMessage = !string.IsNullOrWhiteSpace(text);
    }
}

public sealed record ContractUiRow(int Id, int EmployeeId, string Name, string Type, string Start, string End,
    string Status, string Days, string Salary);

/// <summary>
/// بند ١٤٨: عقود الموظفين — العقود القريبة من الانتهاء، التجديد، وسجل التجديدات.
/// </summary>
public sealed partial class HrContractsViewModel : ObservableObject
{
    private readonly ContractService _contracts;
    private readonly IClock _clock;

    public HrContractsViewModel(ContractService contracts, IClock clock)
    {
        _contracts = contracts;
        _clock = clock;
    }

    public ObservableCollection<ContractUiRow> Expiring { get; } = new();
    public ObservableCollection<ContractUiRow> EmployeeContracts { get; } = new();

    private readonly List<ContractUiRow> _allExpiring = new();

    /// <summary>فلتر البحث في العقود القريبة من الانتهاء.</summary>
    [ObservableProperty] private string searchText = string.Empty;

    [ObservableProperty] private ContractUiRow? selectedContract;
    [ObservableProperty] private string newStart = string.Empty;
    [ObservableProperty] private string newEnd = string.Empty;
    [ObservableProperty] private string newSalary = string.Empty;
    [ObservableProperty] private string message = string.Empty;
    [ObservableProperty] private bool hasMessage;
    [ObservableProperty] private string expiringCountLabel = "0";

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
        var rows = await _contracts.ExpiringAsync();
        _allExpiring.Clear();
        foreach (var row in rows)
        {
            _allExpiring.Add(new ContractUiRow(row.Id, row.EmployeeId, row.EmployeeName, TypeLabel(row.ContractType),
                row.StartDate.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture), row.EndDate?.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture) ?? "—",
                StatusLabel(row.Status), row.DaysToExpiry?.ToString(CultureInfo.InvariantCulture) ?? "—",
                row.Salary is null ? "—" : Money(row.Salary.Value)));
        }

        ApplyContractFilter();

        if (NewStart.Length == 0) NewStart = _clock.Today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        if (NewEnd.Length == 0) NewEnd = _clock.Today.AddYears(1).ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);

        loadOk = true;
    }
    finally
    {
        EndLoadVisual(loadOk);
    }
    }

    partial void OnSearchTextChanged(string value) => ApplyContractFilter();

    /// <summary>فلتر بالاسم أو نوع العقد، والعدّاد بيعكس نتيجة الفلتر.</summary>
    private void ApplyContractFilter()
    {
        var term = (SearchText ?? string.Empty).Trim();
        Expiring.Clear();
        foreach (var row in _allExpiring)
        {
            if (term.Length == 0
                || row.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Type.Contains(term, StringComparison.OrdinalIgnoreCase))
                Expiring.Add(row);
        }

        ExpiringCountLabel = Expiring.Count.ToString(CultureInfo.InvariantCulture);
    }

    [RelayCommand]
    private async Task LoadEmployeeAsync()
    {
        if (SelectedContract is null) return;

        var rows = await _contracts.EmployeeContractsAsync(SelectedContract.EmployeeId);
        EmployeeContracts.Clear();
        foreach (var row in rows)
        {
            EmployeeContracts.Add(new ContractUiRow(row.Id, row.EmployeeId, row.EmployeeName,
                TypeLabel(row.ContractType), row.StartDate.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture),
                row.EndDate?.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture) ?? "—", StatusLabel(row.Status),
                row.DaysToExpiry?.ToString(CultureInfo.InvariantCulture) ?? "—",
                row.Salary is null ? "—" : Money(row.Salary.Value)));
        }
    }

    [RelayCommand]
    private async Task RenewAsync()
    {
        if (SelectedContract is null)
        {
            Show("اختار عقد من القائمة");
            return;
        }

        if (!ArabicInput.TryDate(NewStart, out var start) || !ArabicInput.TryDate(NewEnd, out var end))
        {
            Show("التواريخ لازم تكون بصيغة يوم/شهر/سنة");
            return;
        }

        decimal? salary = !string.IsNullOrWhiteSpace(NewSalary)
                          && AllamErp.Shared.ArabicInput.TryNumber(NewSalary, out var parsed)
            ? parsed
            : null;

        var result = await _contracts.RenewAsync(SelectedContract.Id, start, end, salary, "تجديد من شاشة العقود");
        Show(result.IsFailure ? result.Error.Message : "تم تجديد العقد");
        if (result.IsSuccess) await LoadAsync();
    }

    /// <summary>طباعة عقد العمل اللي متحدد في القائمة على الورق المعتمد (A4، أسود فقط).</summary>
    [RelayCommand]
    private void PrintContract()
    {
        if (SelectedContract is null)
        {
            Show("اختار عقد من القائمة الأول");
            return;
        }

        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            FileName = $"عقد-{SelectedContract.Name}.pdf".Replace('/', '-'),
            Filter = "PDF (*.pdf)|*.pdf",
            DefaultExt = ".pdf"
        };
        if (dialog.ShowDialog() != true) return;

        var model = new AllamErp.Infrastructure.Reporting.ContractPrintModel(
            AllamErp.Infrastructure.Reporting.CompanyHeader.Default,
            SelectedContract.Name, SelectedContract.Type, SelectedContract.Start, SelectedContract.End,
            SelectedContract.Salary, SelectedContract.Status, _clock.Today);
        AllamErp.Infrastructure.Reporting.ContractPrints.Employment(model).GeneratePdf(dialog.FileName);
        Show($"اتطبع العقد: {dialog.FileName}");
    }

    private static string TypeLabel(string type) => type switch
    {
        "fixed_term" => "محدد المدة",
        "temporary" => "مؤقت",
        _ => "دائم"
    };

    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);

    private static string StatusLabel(string status) => status switch
    {
        "expired" => "منتهي",
        "renewed" => "متجدد",
        _ => "ساري"
    };

    private void Show(string text)
    {
        Message = text;
        HasMessage = !string.IsNullOrWhiteSpace(text);
    }
}
