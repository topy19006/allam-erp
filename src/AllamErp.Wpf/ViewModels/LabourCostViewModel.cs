using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Wpf.Formatting;
using AllamErp.Application.Abstractions;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

/// <summary>سطر تكلفة عمالة — بارتفاع عمود في الرسم ونسبته من الإجمالي.</summary>
public sealed class LabourCostRow
{
    public LabourCostRow(string department, string stage, decimal current, decimal previous, string change,
        decimal share, double barHeight)
    {
        Department = department;
        Stage = stage;
        Current = current.ToString("N2", CultureInfo.InvariantCulture);
        Previous = previous.ToString("N2", CultureInfo.InvariantCulture);
        Change = change;
        Share = ArFormat.Percent(share, "0.#");
        BarHeight = Math.Max(4, barHeight);
        ColumnLabel = $"{department} · {stage}";
    }

    public string Department { get; }
    public string Stage { get; }
    public string Current { get; }
    public string Previous { get; }
    public string Change { get; }
    public string Share { get; }
    public double BarHeight { get; }
    public string ColumnLabel { get; }
}

/// <summary>
/// تكلفة العمالة: أجور لكل قسم ومرحلة، ونسبتها من تكلفة الإنتاج، ومقارنة بالشهور.
/// </summary>
public sealed partial class LabourCostViewModel : ObservableObject
{
    private readonly IAppDbContext _db;
    private readonly IClock _clock;

    public LabourCostViewModel(IAppDbContext db, IClock clock)
    {
        _db = db;
        _clock = clock;
    }

    public ObservableCollection<LabourCostRow> Rows { get; } = new();

    /// <summary>كل صفوف التكلفة زي ما اتحسبت — البحث بيفلتر منها من غير إعادة حساب.</summary>
    private readonly List<LabourCostRow> _allRows = new();

    /// <summary>فلتر بحث بالقسم أو المرحلة.</summary>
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
        Rows.Clear();
        foreach (var row in _allRows)
        {
            if (term.Length == 0
                || row.Department.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Stage.Contains(term, StringComparison.OrdinalIgnoreCase))
                Rows.Add(row);
        }
    }

    [ObservableProperty] private string monthLabel = string.Empty;
    [ObservableProperty] private string totalCurrentLabel = "0.00";
    [ObservableProperty] private string totalPreviousLabel = "0.00";
    [ObservableProperty] private string productionCostLabel = "0.00";
    /// <summary>«٣ من ٧ أوامر من غير تكلفة مسجلة» — الرقم من غير سياقه كدبة.</summary>
    [ObservableProperty] private string productionCostNote = string.Empty;
    [ObservableProperty] private bool hasProductionCostNote;
    [ObservableProperty] private string shareLabel = "0٪";
    /// <summary>رسالة الشاشة: خطأ تحميل أو ملاحظة إن مفيش حركة إنتاج الشهر ده.</summary>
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
        var loadOk = false;
        BeginLoadVisual();
    try
    {
        try
        {
            await LoadCoreAsync();
            Show(Rows.Count == 0
                ? "مفيش حركة إنتاج الشهر ده — تكلفة العمالة بتتحسب من سجلات الإنتاج وأسعار القطع."
                : string.Empty);
        }
        catch (Exception ex)
        {
            Show($"تعذّر تحميل تكلفة العمالة: {ex.Message}");
        }

        loadOk = true;
    }
    finally
    {
        EndLoadVisual(loadOk);
    }
    }

    private void Show(string text)
    {
        Message = text;
        HasMessage = !string.IsNullOrWhiteSpace(text);
    }

    private async Task LoadCoreAsync()
    {
        var today = _clock.Today;
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var monthEnd = monthStart.AddMonths(1).AddDays(-1);
        var prevStart = monthStart.AddMonths(-1);
        var prevEnd = monthStart.AddDays(-1);

        MonthLabel = $"{today.Year}-{today.Month:00}";

        var logs = await _db.ProductionLogs.AsNoTracking()
            .Where(l => l.WorkDate >= prevStart && l.WorkDate <= monthEnd).ToListAsync();
        var employees = await _db.Employees.AsNoTracking().ToDictionaryAsync(e => e.Id, e => e);
        var stages = await _db.ProductionStages.AsNoTracking().ToDictionaryAsync(s => s.Id, s => s.Name);

        var current = logs.Where(l => l.WorkDate >= monthStart).ToList();
        var previous = logs.Where(l => l.WorkDate <= prevEnd).ToList();

        var currentTotal = current.Sum(l => l.Wage);
        var previousTotal = previous.Sum(l => l.Wage);

        var groups = current
            .GroupBy(l => new
            {
                Department = l.EmployeeId is not null && employees.TryGetValue(l.EmployeeId.Value, out var employee)
                    ? DepartmentArabic(employee.Department)
                    : "بدون قسم",
                Stage = l.StageId is not null && stages.TryGetValue(l.StageId.Value, out var stage) ? stage : "بدون مرحلة"
            })
            .Select(g => new
            {
                g.Key.Department,
                g.Key.Stage,
                Current = g.Sum(x => x.Wage)
            })
            .OrderByDescending(g => g.Current)
            .ToList();

        _allRows.Clear();
        Rows.Clear();
        var rows = new List<(string Department, string Stage, decimal Current, decimal Previous, string Change, decimal Share)>();
        foreach (var group in groups)
        {
            var prevValue = previous
                .Where(p => p.EmployeeId is not null && employees.TryGetValue(p.EmployeeId.Value, out var employee)
                            && DepartmentArabic(employee.Department) == group.Department)
                .Sum(p => p.Wage);
            var change = group.Current - prevValue;
            var share = currentTotal == 0m ? 0m : group.Current / currentTotal * 100m;
            rows.Add((group.Department, group.Stage, group.Current, prevValue, Money(change), share));
        }

        // رسم الأعمدة: أطول عمود = أعلى تكلفة، والباقي بنسبته (١٤٠px أقصى ارتفاع).
        var maxCost = rows.Count == 0 ? 0m : rows.Max(r => r.Current);
        foreach (var row in rows)
        {
            var height = maxCost <= 0m ? 4d : 140d * (double)(row.Current / maxCost);
            _allRows.Add(new LabourCostRow(row.Department, row.Stage, row.Current, row.Previous, row.Change,
                row.Share, height));
        }

        ApplySearchFilter();

        // نفس الفلتر بالحرف للرقم وللعدّ — «٣ من ٧» تحت تكلفة محسوبة على ٥ أوامر تناقض جديد.
        var monthOrders = _db.ProductionOrders.AsNoTracking()
            .Where(o => !o.IsDeleted && o.OrderDate >= monthStart && o.OrderDate <= monthEnd);
        var orderCount = await monthOrders.CountAsync();
        var missingCost = await monthOrders.CountAsync(o => o.ActualCost == null || o.ActualCost == 0m);
        var productionCost = await monthOrders.SumAsync(o => (decimal?)o.ActualCost);

        TotalCurrentLabel = Money(currentTotal);
        TotalPreviousLabel = Money(previousTotal);
        // نفس المنطق للاتنين: صفر أو مش مسجل = «—». قبل كده النسبة كانت «—» والرقم 0.00
        // في نفس الشاشة، يعني الكود عارف إنه مش رقم وبيعرضه كرقم برضه.
        ProductionCostLabel = productionCost is { } cost && cost != 0m ? Money(cost) : Formatting.HonestNumber.None;
        ShareLabel = productionCost is { } basis && basis != 0m
            ? ArFormat.Percent(currentTotal / basis * 100m, "0.#")
            : Formatting.HonestNumber.None;

        HasProductionCostNote = missingCost > 0 && orderCount > 0;
        ProductionCostNote = HasProductionCostNote
            ? $"{missingCost} من {orderCount} أمر من غير تكلفة مسجلة — نسبة العمالة مش محسوبة"
            : string.Empty;
    }

    [RelayCommand]
    private Task RefreshAsync() => LoadAsync();

    private static string DepartmentArabic(string department) => department switch
    {
        "sewing" => "الخياطة",
        "printing" => "الطباعة",
        "cutting" => "القص",
        "dtf" => "DTF",
        "warehouse" => "المخزن",
        "admin" => "إدارة",
        _ => string.IsNullOrWhiteSpace(department) ? "بدون قسم" : department
    };

    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);
}
