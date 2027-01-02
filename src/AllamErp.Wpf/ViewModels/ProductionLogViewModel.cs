using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using AllamErp.Wpf.Formatting;

namespace AllamErp.Wpf.ViewModels;

/// <summary>سطر في سجل الإنتاج — بحالته عشان الصف يتلوّن زي باقي شاشات الإنتاج.</summary>
public sealed class LogRowItem
{
    public LogRowItem(DateOnly workDate, string orderNumber, int? stageId, string stage, int? employeeId,
        string employee, int qtyGood, int qtyDefect, decimal pieceRate, decimal wage, bool isPaid)
    {
        WorkDateRaw = workDate;
        WorkDate = workDate.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        OrderNumber = orderNumber;
        StageId = stageId;
        Stage = stage;
        EmployeeId = employeeId;
        Employee = employee;
        QtyGood = qtyGood.ToString("N0", CultureInfo.InvariantCulture);
        QtyDefect = qtyDefect.ToString("N0", CultureInfo.InvariantCulture);
        PieceRate = pieceRate.ToString("N2", CultureInfo.InvariantCulture);
        Wage = MoneyFormat.Amount(wage);
        GoodValue = qtyGood;
        DefectValue = qtyDefect;

        var today = DateOnly.FromDateTime(DateTime.Today);
        StatusKey = isPaid ? "closed" : workDate == today ? "active" : workDate < today.AddDays(-1) ? "late" : "open";
        StatusLabel = StatusKey switch
        {
            "closed" => "مقفول",
            "active" => "شغال",
            "late" => "متأخر",
            _ => "مفتوح"
        };
    }

    public DateOnly WorkDateRaw { get; }
    public string WorkDate { get; }
    public string OrderNumber { get; }
    public int? StageId { get; }
    public string Stage { get; }
    public int? EmployeeId { get; }
    public string Employee { get; }
    public int GoodValue { get; }
    public int DefectValue { get; }
    public string QtyGood { get; }
    public string QtyDefect { get; }
    public string PieceRate { get; }
    public string Wage { get; }
    public string StatusKey { get; }
    public string StatusLabel { get; }
}

/// <summary>سطر في كشف الدفعة — بيتحول لـProductionLogRow عند الحفظ.</summary>
public sealed class BatchRow
{
    public int? EmployeeId { get; set; }
    public int StageId { get; set; }
    public int Good { get; set; }
    public int Defect { get; set; }
}

public sealed record StageAnalyticsItem(string Stage, string Good, string Defect, string Wages, string Share);
public sealed record WorkerAnalyticsItem(string Worker, string Good, string Defect, string Wages);

public sealed record LogOrderOption(int Id, string Label) { public override string ToString() => Label; }
public sealed record LogStageOption(int Id, string Label) { public override string ToString() => Label; }
public sealed record LogEmployeeOption(int? Id, string Label) { public override string ToString() => Label; }

/// <summary>
/// سجل الإنتاج ويومية العمال — تسجيل إنتاج فردي وأجور بالقطعة/المرحلة،
/// والأرقام كلها من `ProductionService` (مفيش حساب في الواجهة).
/// السجل بيفلتر بالمرحلة والعامل والحالة والفترة، وصفوفه بتتلوّن بالحالة زي باقي شاشات الإنتاج.
/// </summary>
public sealed partial class ProductionLogViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "SaveEntryCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private readonly ProductionService _production;
    private readonly IAppDbContext _db;
    private readonly List<LogRowItem> _allRows = new();

    public ProductionLogViewModel(ProductionService production, IAppDbContext db)
    {
        _production = production;
        _db = db;
    }

    public ObservableCollection<LogRowItem> Rows { get; } = new();

    [ObservableProperty] private string searchText = string.Empty;

    /// <summary>بحث محلي في السجل (الأمر/المرحلة/العامل/الحالة) مع باقي الفلاتر — من غير إعادة تحميل.</summary>
    partial void OnSearchTextChanged(string value)
    {
        if (!_loading) ApplyFilters();
    }
    public ObservableCollection<BatchRow> BatchRows { get; } = new();
    public ObservableCollection<StageAnalyticsItem> StageAnalytics { get; } = new();
    public ObservableCollection<WorkerAnalyticsItem> WorkerAnalytics { get; } = new();
    public ObservableCollection<LogOrderOption> Orders { get; } = new();
    public ObservableCollection<LogStageOption> Stages { get; } = new();
    public ObservableCollection<LogEmployeeOption> Employees { get; } = new();
    public ObservableCollection<LogStageOption> StageFilters { get; } = new();
    public ObservableCollection<LogEmployeeOption> EmployeeFilters { get; } = new();
    public ObservableCollection<string> StatusOptions { get; } = new() { "كل الحالات", "مفتوح", "شغال", "متأخر", "مقفول" };

    [ObservableProperty] private string goodToday = "0";
    [ObservableProperty] private string defectToday = "0";
    [ObservableProperty] private string wagesToday = "0.00";
    [ObservableProperty] private string entriesLabel = "0 سطر";
    [ObservableProperty] private string monthLabel = string.Empty;
    [ObservableProperty] private LogOrderOption? selectedOrder;
    [ObservableProperty] private LogStageOption? selectedStage;
    [ObservableProperty] private LogEmployeeOption? selectedEmployee;
    [ObservableProperty] private LogStageOption? selectedStageFilter;
    [ObservableProperty] private LogEmployeeOption? selectedEmployeeFilter;
    [ObservableProperty] private string selectedStatusFilter = "كل الحالات";
    [ObservableProperty] private string fromFilterText = string.Empty;
    [ObservableProperty] private string toFilterText = string.Empty;
    [ObservableProperty] private string resultCountLabel = "0 سطر";
    [ObservableProperty] private bool hasRows;
    /// <summary>
    /// فيه فلتر شغّال؟ الفترة الافتراضية (الشهر) مش فلتر — الحالة الفاضية معناها «مفيش سطور في الشهر»
    /// مش «مفيش نتائج بحث».
    /// </summary>
    [ObservableProperty] private bool hasFilter;
    [ObservableProperty] private string qtyGood = "0";
    [ObservableProperty] private string qtyDefect = "0";
    [ObservableProperty] private string? message;
    [ObservableProperty] private bool hasMessage;
    [ObservableProperty] private bool isLogTab = true;
    [ObservableProperty] private bool isBatchTab;
    [ObservableProperty] private bool isAnalyticsTab;
    [ObservableProperty] private string analyticsScope = string.Empty;
    [ObservableProperty] private string batchResult = string.Empty;
    [ObservableProperty] private bool hasBatchResult;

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
        var loadOk = false;
        BeginLoadVisual();
    try
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var from = new DateOnly(today.Year, today.Month, 1);
        MonthLabel = $"{from.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture)} — {today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture)}";

        _loading = true;
        try
        {
            Stages.Clear();
            StageFilters.Clear();
            StageFilters.Add(new LogStageOption(0, "كل المراحل"));
            foreach (var stage in await _db.ProductionStages.AsNoTracking().Where(s => s.IsActive)
                         .OrderBy(s => s.SortOrder).ToListAsync())
            {
                Stages.Add(new LogStageOption(stage.Id, stage.Name));
                StageFilters.Add(new LogStageOption(stage.Id, stage.Name));
            }

            SelectedStage = Stages.FirstOrDefault();
            SelectedStageFilter ??= StageFilters.FirstOrDefault();

            Employees.Clear();
            EmployeeFilters.Clear();
            EmployeeFilters.Add(new LogEmployeeOption(null, "كل العمال"));
            Employees.Add(new LogEmployeeOption(null, "بدون عامل"));
            foreach (var employee in await _db.Employees.AsNoTracking().Where(e => !e.IsDeleted)
                         .OrderBy(e => e.FullName).ToListAsync())
            {
                Employees.Add(new LogEmployeeOption(employee.Id, employee.FullName));
                EmployeeFilters.Add(new LogEmployeeOption(employee.Id, employee.FullName));
            }

            SelectedEmployee = Employees.FirstOrDefault();
            SelectedEmployeeFilter ??= EmployeeFilters.FirstOrDefault();

            Orders.Clear();
            foreach (var order in await _db.ProductionOrders.AsNoTracking()
                         .Where(o => !AllamErp.Domain.Calculators.ProductionLate.ClosedStatuses.Contains(o.Status))
                         .OrderByDescending(o => o.Id).Take(50).ToListAsync())
            {
                Orders.Add(new LogOrderOption(order.Id, order.OrderNumber));
            }

            SelectedOrder = Orders.FirstOrDefault();

            if (BatchRows.Count == 0 && Stages.Count > 0)
            {
                BatchRows.Add(new BatchRow { StageId = Stages[0].Id, Good = 0, Defect = 0 });
            }

            if (string.IsNullOrWhiteSpace(FromFilterText)) FromFilterText = from.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
            if (string.IsNullOrWhiteSpace(ToFilterText)) ToFilterText = today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        }
        finally
        {
            _loading = false;
        }

        await ReloadLogsAsync();

        loadOk = true;
    }
    finally
    {
        EndLoadVisual(loadOk);
    }
    }

    /// <summary>قراءة السجل على الفترة المختارة، وبعدها الفلاتر بتتطبق في الذاكرة.</summary>
    [RelayCommand]
    private async Task ReloadLogsAsync()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var from = DateOnly.TryParseExact(FromFilterText.Trim(), AppDate.AcceptedFormats, CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var parsedFrom) ? parsedFrom : new DateOnly(today.Year, today.Month, 1);
        var to = DateOnly.TryParseExact(ToFilterText.Trim(), AppDate.AcceptedFormats, CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var parsedTo) ? parsedTo : today;
        if (to < from) (from, to) = (to, from);

        var logs = await _db.ProductionLogs.AsNoTracking()
            .Where(l => l.WorkDate >= from && l.WorkDate <= to)
            .OrderByDescending(l => l.WorkDate).ThenByDescending(l => l.Id)
            .Take(600).ToListAsync();

        var orderNumbers = await _db.ProductionOrders.AsNoTracking()
            .ToDictionaryAsync(o => o.Id, o => o.OrderNumber);
        var stageNames = await _db.ProductionStages.AsNoTracking()
            .ToDictionaryAsync(s => s.Id, s => s.Name);
        var employeeNames = await _db.Employees.AsNoTracking()
            .ToDictionaryAsync(e => e.Id, e => e.FullName);

        _allRows.Clear();
        foreach (var log in logs)
        {
            _allRows.Add(new LogRowItem(log.WorkDate,
                orderNumbers.TryGetValue(log.ProductionOrderId, out var number) ? number : "—",
                log.StageId,
                log.StageId is { } stageId && stageNames.TryGetValue(stageId, out var stage) ? stage : "—",
                log.EmployeeId,
                log.EmployeeId is { } employeeId && employeeNames.TryGetValue(employeeId, out var name) ? name : "بدون عامل",
                log.QtyGood, log.QtyDefect, log.PieceRate, log.Wage, log.PayrollLineId is not null));
        }

        BuildAnalytics(logs, stageNames, employeeNames, orderNumbers);
        ApplyFilters();

        GoodToday = Num(logs.Sum(l => l.QtyGood));
        DefectToday = Num(logs.Sum(l => l.QtyDefect));
        WagesToday = Money(logs.Sum(l => l.Wage));
        EntriesLabel = Rows.Count.ToString("N0", CultureInfo.InvariantCulture) + " سطر";
    }

    partial void OnSelectedStageFilterChanged(LogStageOption? value)
    {
        if (!_loading) ApplyFilters();
    }

    partial void OnSelectedEmployeeFilterChanged(LogEmployeeOption? value)
    {
        if (!_loading) ApplyFilters();
    }

    partial void OnSelectedStatusFilterChanged(string value)
    {
        if (!_loading) ApplyFilters();
    }

    private void ApplyFilters()
    {
        var stageId = SelectedStageFilter?.Id ?? 0;
        var employeeId = SelectedEmployeeFilter?.Id;
        var status = SelectedStatusFilter ?? "كل الحالات";

        Rows.Clear();
        foreach (var row in _allRows)
        {
            if (stageId != 0 && row.StageId != stageId) continue;
            if (employeeId is not null && row.EmployeeId != employeeId) continue;
            if (status != "كل الحالات" && row.StatusLabel != status) continue;
            if (!AllamErp.Wpf.Services.LocalSearch.Contains(row, SearchText)) continue;
            Rows.Add(row);
        }

        HasRows = Rows.Count > 0;
        HasFilter = !string.IsNullOrWhiteSpace(SearchText)
                    || SelectedStageFilter is not null
                    || SelectedEmployeeFilter is not null
                    || SelectedStatusFilter != "كل الحالات";
        ResultCountLabel = Rows.Count.ToString("N0", CultureInfo.InvariantCulture) + " سطر";
    }

    [RelayCommand]
    private void ClearFilters()
    {
        SelectedStageFilter = StageFilters.FirstOrDefault();
        SelectedEmployeeFilter = EmployeeFilters.FirstOrDefault();
        SelectedStatusFilter = "كل الحالات";
        ApplyFilters();
    }

    [RelayCommand]
    private async Task SaveEntryAsync()
    {
        HasMessage = false;
        if (SelectedOrder is null || SelectedStage is null)
        {
            Message = "اختر أمر الإنتاج والمرحلة الأول.";
            HasMessage = true;
            return;
        }

        // النص اللي مش رقم كان بيتحوّل صفر والكمية السالبة كانت بتتقص لصفر بهدوء،
        // فالسطر يتسجل بناقص من غير ما حد ياخد باله. دلوقتي بيوقف برسالة واضحة.
        if (!AllamErp.Shared.ArabicInput.TryInt(QtyGood, out var good))
        {
            Message = "الكمية السليمة مش رقم — اكتبها بالأرقام.";
            HasMessage = true;
            return;
        }

        if (!AllamErp.Shared.ArabicInput.TryInt(QtyDefect, out var defect))
        {
            Message = "كمية التالف مش رقم — اكتبها بالأرقام.";
            HasMessage = true;
            return;
        }

        if (good < 0 || defect < 0)
        {
            Message = "الكمية مايكونش بالسالب.";
            HasMessage = true;
            return;
        }

        if (good <= 0 && defect <= 0)
        {
            Message = "الكمية لازم تكون أكبر من صفر.";
            HasMessage = true;
            return;
        }

        var row = new ProductionLogRow(SelectedEmployee?.Id, SelectedStage.Id, good, defect, 0, 0);
        var result = await _production.LogBatchAsync(SelectedOrder.Id, DateOnly.FromDateTime(DateTime.Today),
            new[] { row });

        if (result.IsFailure)
        {
            Message = result.Error?.Message ?? "تعذّر تسجيل الإنتاج.";
            HasMessage = true;
            return;
        }

        Message = $"اتسجل {good} قطعة على مرحلة {SelectedStage.Label}.";
        HasMessage = true;
        await ReloadLogsAsync();
    }

    /// <summary>تحليلات الفترة: توزيع على المراحل + صدارة العمال — من نفس سطور السجل.</summary>
    private void BuildAnalytics(List<ProductionLog> logs, IReadOnlyDictionary<int, string> stageNames,
        IReadOnlyDictionary<int, string> employeeNames, IReadOnlyDictionary<int, string> orderNumbers)
    {
        var totalGood = logs.Sum(l => l.QtyGood);
        var totalWages = logs.Sum(l => l.Wage);

        StageAnalytics.Clear();
        foreach (var group in logs.GroupBy(l => l.StageId).OrderByDescending(g => g.Sum(l => l.QtyGood)))
        {
            var name = group.Key is { } id && stageNames.TryGetValue(id, out var stage) ? stage : "بدون مرحلة";
            var good = group.Sum(l => l.QtyGood);
            var share = totalGood > 0 ? Math.Round((decimal)good / totalGood * 100m, 1) : 0m;
            StageAnalytics.Add(new StageAnalyticsItem(name, Num(good), Num(group.Sum(l => l.QtyDefect)),
                Money(group.Sum(l => l.Wage)), ArFormat.Percent(share, "0.0")));
        }

        WorkerAnalytics.Clear();
        foreach (var group in logs.GroupBy(l => l.EmployeeId).OrderByDescending(g => g.Sum(l => l.Wage)))
        {
            var name = group.Key is { } id && employeeNames.TryGetValue(id, out var worker) ? worker : "بدون عامل";
            WorkerAnalytics.Add(new WorkerAnalyticsItem(name, Num(group.Sum(l => l.QtyGood)),
                Num(group.Sum(l => l.QtyDefect)), Money(group.Sum(l => l.Wage))));
        }

        AnalyticsScope = $"{(logs.Count).ToString("N0", CultureInfo.InvariantCulture)} سطر إنتاج · {Num(totalGood)} قطعة سليمة · أجور {Money(totalWages)}";
    }

    [RelayCommand]
    private void SelectTab(string? key)
    {
        IsLogTab = key is null or "log";
        IsBatchTab = key == "batch";
        IsAnalyticsTab = key == "analytics";
    }

    [RelayCommand]
    private void AddBatchRow() => BatchRows.Add(new BatchRow { Good = 0, Defect = 0 });

    [RelayCommand]
    private void RemoveBatchRow(BatchRow? row)
    {
        if (row is not null) BatchRows.Remove(row);
    }

    [RelayCommand]
    private async Task SubmitBatchAsync()
    {
        HasBatchResult = false;
        if (SelectedOrder is null)
        {
            BatchResult = "اختر أمر الإنتاج الأول.";
            HasBatchResult = true;
            return;
        }

        var rows = BatchRows
            .Where(r => r.Good > 0 || r.Defect > 0)
            .Select(r => new ProductionLogRow(r.EmployeeId, r.StageId, r.Good, r.Defect, 0, 0))
            .ToList();

        if (rows.Count == 0)
        {
            BatchResult = "أضف سطر واحد على الأقل بكمية أكبر من صفر.";
            HasBatchResult = true;
            return;
        }

        var result = await _production.LogBatchAsync(SelectedOrder.Id, DateOnly.FromDateTime(DateTime.Today), rows);
        if (result.IsFailure)
        {
            BatchResult = result.Error?.Message ?? "تعذّر تسجيل الدفعة.";
            HasBatchResult = true;
            return;
        }

        var accepted = result.Value?.Accepted.Count ?? 0;
        var skipped = result.Value?.Skipped.Count ?? 0;
        BatchResult = skipped == 0
            ? $"اتسجل {accepted} سطر في يومية {SelectedOrder.Label}."
            : $"اتسجل {accepted} سطر، و{skipped} سطر اتجاهل: " +
              string.Join(" · ", result.Value!.Skipped.Select(x => $"سطر {x.RowIndex + 1}: {x.Reason}"));

        HasBatchResult = true;
        BatchRows.Clear();
        await LoadAsync();
    }

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();

    private static string Num(int value) => value.ToString("N0", CultureInfo.InvariantCulture);

    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);
}
