using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Wpf.Formatting;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Calculators;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

public sealed record VarianceRow(string OrderNumber, string Customer, string Estimated, string Actual,
    string Variance, string VariancePercent, bool IsOver, bool IsUnder, double PlannedRatio, double ActualRatio);

/// <summary>
/// فعلي مقابل مقدر: لكل أمر — التكلفة المقدرة وقت الأمر، والفعلية بعده، والفرق ونسبته.
/// </summary>
public sealed partial class ProductionVarianceViewModel : ObservableObject
{
    private readonly IAppDbContext _db;

    public ProductionVarianceViewModel(IAppDbContext db) => _db = db;

    public ObservableCollection<VarianceRow> Rows { get; } = new();

    private readonly List<VarianceRow> _allRows = new();

    [ObservableProperty] private string searchText = string.Empty;

    partial void OnSearchTextChanged(string value) => ApplyRowFilter();

    /// <summary>بحث محلي في فروق التنفيذ (رقم الأمر أو العميل) — من غير إعادة تحميل.</summary>
    private void ApplyRowFilter() => AllamErp.Wpf.Services.LocalSearch.Apply(Rows, _allRows, SearchText);

    [ObservableProperty] private string totalEstimatedLabel = "0.00";
    [ObservableProperty] private string totalActualLabel = "0.00";
    [ObservableProperty] private string totalVarianceLabel = "0.00";
    [ObservableProperty] private string overCountLabel = "0";
    /// <summary>سبب الشرطة جنب التكلفة الفعلية: «مفيش فعلي مسجّل على ١٢٠ من ١٢٠ أمر».</summary>
    [ObservableProperty] private string actualNote = string.Empty;
    /// <summary>لون «إجمالي الفرق»: أحمر فوق المقدر، أخضر تحته، محايد لو اتساوى.</summary>
    [ObservableProperty] private string totalVarianceBrush = "#1F1B16";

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
        _allRows.Clear();

        var orders = await _db.ProductionOrders.AsNoTracking()
            .Where(o => !o.IsDeleted && (o.Department ?? "").Trim().ToLower() == AllamErp.Domain.Entities.Departments.Sewing)
            .OrderByDescending(o => o.Id).Take(120).ToListAsync();
        var customers = await _db.Customers.AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.Name);
        var costLines = await _db.OrderCostLines.AsNoTracking().ToListAsync();

        var totalEstimated = 0m;
        var totalActual = 0m;
        var over = 0;
        var missingActual = 0;

        foreach (var order in orders)
        {
            var lines = costLines.Where(l => l.ProductionOrderId == order.Id).ToList();
            var estimated = order.EstimatedCost == 0m ? lines.Sum(l => l.Estimated) : order.EstimatedCost;
            var actual = OrderSheetMath.ActualCost(lines.Select(l => l.Actual), order.ActualCost);
            if (estimated == 0m && actual == 0m) continue;

            // التكلفة الفعلية مش مسجّلة = مجهولة، مش صفر. قبل كده الفرق كان بيطلع −١٠٠٪ على كل أمر
            // وكأن كل أمر خسر كل تكلفته، والكارت «أوامر زادت عن المقدر 0» كان صح — لأن مفيش فعلي يزيد.
            var actualKnown = CostTruth.Known(estimated, actual);
            var variance = actualKnown is null ? 0m : OrderSheetMath.Variance(actualKnown.Value, estimated);
            var percent = actualKnown is null ? 0m : OrderSheetMath.VariancePercent(actualKnown.Value, estimated);
            if (actualKnown is null) missingActual++;
            else if (variance > 0m) over++;

            totalEstimated += estimated;
            if (actualKnown is not null) totalActual += actualKnown.Value;

            // الشريط بيتقاس على أكبر رقم في السطر: المقدر رمادي والفعلي أخضر/أحمر بنفس المقياس.
            var scale = Math.Max(estimated, actual);
            var plannedRatio = scale <= 0m ? 0d : (double)(estimated / scale);
            var actualRatio = scale <= 0m ? 0d : (double)(actual / scale);

            _allRows.Add(new VarianceRow(order.OrderNumber,
                customers.TryGetValue(order.CustomerId, out var name) ? name : "—",
                Money(estimated), actualKnown is null ? CostTruth.Placeholder : Money(actual),
                actualKnown is null ? CostTruth.Placeholder : Money(variance),
                actualKnown is null ? CostTruth.Placeholder : ArFormat.Percent(percent, "0.##"),
                variance > 0m, variance < 0m, plannedRatio, actualRatio));
        }
        ApplyRowFilter();

        TotalEstimatedLabel = Money(totalEstimated);
        // الكارت بيقول الحقيقة: مفيش فعلي مسجّل على كام أمر، مش إجمالي أصفار.
        var rowsCount = _allRows.Count;
        TotalActualLabel = rowsCount > 0 && missingActual == rowsCount
            ? CostTruth.Placeholder
            : Money(totalActual);
        ActualNote = CostTruth.Note(missingActual, rowsCount);
        var totalVariance = OrderSheetMath.Variance(totalActual, totalEstimated);
        TotalVarianceLabel = Money(totalVariance);
        // الفرق مش دايمًا خسارة: أحمر لما الفعلي يزيد عن المقدر، أخضر لما يقل، محايد لما يتساوى
        TotalVarianceBrush = totalVariance > 0m ? "#B42318" : totalVariance < 0m ? "#0B4A38" : "#1F1B16";
        OverCountLabel = over.ToString("N0", CultureInfo.InvariantCulture);

        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    [RelayCommand]
    private Task RefreshAsync() => LoadAsync();

    /// <summary>عزل LTR: من غيره الفرق السالب بيتقلب في RTL («40.3-» بدل «-3.40»).</summary>
    private static string Money(decimal value) => AllamErp.Wpf.Formatting.MoneyFormat.Amount(value);
}
