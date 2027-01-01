using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Wpf.Formatting;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

public sealed class SilkProfitRowItem
{
    public SilkProfitRowItem(SilkProfitRow row)
    {
        JobNumber = row.JobNumber;
        JobTitle = row.JobTitle;
        CustomerName = row.CustomerName;
        Qty = row.EffectiveQty.ToString("N0", CultureInfo.InvariantCulture);
        Revenue = MoneyFormat.Amount(row.Revenue);
        // مفيش سند صرف فعلي على الأمر = الخامات تقديرية، والشاشة لازم تقول كده.
        Materials = row.MaterialsActual
            ? row.Materials.ToString("N2", CultureInfo.InvariantCulture)
            : row.Materials.ToString("N2", CultureInfo.InvariantCulture) + " (تقديري)";
        // العمالة مش مسجّلة = الأمر مش بيتحمّل عليه أجر، فالهامش على الخامات والهالك بس.
        Labor = row.LaborRecorded ? ArFormat.Number(row.Labor, "N2") : "مش مسجّلة";
        Waste = row.Waste.ToString("N2", CultureInfo.InvariantCulture);
        // التكلفة التقديرية اللي الشاشة بتقارن بيها: تكلفة أمر الإنتاج التقديرية وقت الإنشاء.
        EstimatedCost = row.EstimatedCost.ToString("N2", CultureInfo.InvariantCulture);
        // تكلفة مش مسجّلة: مفيش ربح ولا هامش يتعرضوا — الرقم كان بيطلع = الإيراد وهامش ١٠٠٪.
        Profit = row.CostMissing ? "—" : MoneyFormat.Amount(row.Profit);
        ProfitPct = row.CostMissing ? "—"
            : row.LaborRecorded ? ArFormat.Percent(row.ProfitPct, "N1")
            : ArFormat.Percent(row.ProfitPct, "N1") + " *";
        // نفس معايير تنبيه الهامش في الفواتير: أخضر فوق ٢٠٪، برتقالي ١٠-٢٠٪، أحمر تحت ١٠٪
        MarginTone = row.CostMissing ? "warning"
            : row.ProfitPct < 0m ? "danger" : row.ProfitPct < 10m ? "danger"
            : row.ProfitPct < 20m ? "warning" : "success";
        Status = row.CostMissing ? "التكلفة غير مسجّلة"
            : !row.LaborRecorded ? "هامش على الخامات بس"
            : row.ProfitPct < 0m ? "خسران" : row.ProfitPct < 20m ? "هامش ضعيف" : "مربح";
        StatusTone = MarginTone;
    }

    public string JobNumber { get; }
    public string JobTitle { get; }
    public string CustomerName { get; }
    public string Qty { get; }
    public string Revenue { get; }
    public string Materials { get; }
    public string Labor { get; }
    public string Waste { get; }
    public string EstimatedCost { get; }
    public string Profit { get; }
    public string ProfitPct { get; }
    public string MarginTone { get; }
    public string Status { get; }
    public string StatusTone { get; }
}

/// <summary>ربحية أوامر الطباعة وإنتاجية الفترة — من تقارير SilkScreenService.</summary>
public sealed partial class SilkProfitViewModel : ObservableObject
{
    private readonly SilkScreenService _silk;

    [ObservableProperty] private bool isLoading = true;
    [ObservableProperty] private bool isEmpty;
    [ObservableProperty] private string fromDate = string.Empty;
    [ObservableProperty] private string toDate = string.Empty;
    [ObservableProperty] private string totalRevenue = AllamErp.Wpf.Formatting.MoneyFormat.Placeholder;
    [ObservableProperty] private string totalProfit = AllamErp.Wpf.Formatting.MoneyFormat.Placeholder;
    [ObservableProperty] private string totalMaterials = AllamErp.Wpf.Formatting.MoneyFormat.Placeholder;
    [ObservableProperty] private string totalLabor = AllamErp.Wpf.Formatting.MoneyFormat.Placeholder;
    [ObservableProperty] private string totalWaste = AllamErp.Wpf.Formatting.MoneyFormat.Placeholder;
    [ObservableProperty] private string piecesPerHour = AllamErp.Wpf.Formatting.MoneyFormat.Placeholder;
    [ObservableProperty] private string defectPct = AllamErp.Wpf.Formatting.MoneyFormat.Placeholder;
    [ObservableProperty] private string reprintRate = AllamErp.Wpf.Formatting.MoneyFormat.Placeholder;
    [ObservableProperty] private string periodLabel = "—";
    [ObservableProperty] private string previousLabel = "—";
    [ObservableProperty] private string previousPiecesPerHour = AllamErp.Wpf.Formatting.MoneyFormat.Placeholder;
    [ObservableProperty] private string previousDefectPct = "0";

    public SilkProfitViewModel(SilkScreenService silk)
    {
        _silk = silk;
        var today = DateOnly.FromDateTime(DateTime.Today);
        FromDate = today.AddDays(-30).ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        ToDate = today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
    }

    [ObservableProperty] private bool hasProfitNote;
    [ObservableProperty] private string profitNote = string.Empty;

    public ObservableCollection<SilkProfitRowItem> Rows { get; } = new();

    private readonly List<SilkProfitRowItem> _allRows = new();

    [ObservableProperty] private string searchText = string.Empty;

    partial void OnSearchTextChanged(string value) => ApplyRowFilter();

    /// <summary>بحث محلي في ربحية الأوامر — من غير إعادة تحميل.</summary>
    private void ApplyRowFilter()
    {
        AllamErp.Wpf.Services.LocalSearch.Apply(Rows, _allRows, SearchText);
        IsEmpty = Rows.Count == 0;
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

    public async Task LoadAsync()
    {
        var completed = false;
        BeginLoadVisual();
    try
    {
        IsLoading = true;
        try
        {
            var from = ParseDate(FromDate, DateOnly.FromDateTime(DateTime.Today).AddDays(-30));
            var to = ParseDate(ToDate, DateOnly.FromDateTime(DateTime.Today));

            var rows = await _silk.ProfitabilityReportAsync(from, to);
            _allRows.Clear();
            foreach (var row in rows) _allRows.Add(new SilkProfitRowItem(row));
            ApplyRowFilter();

            // أمر تكلفته مش مسجّلة ربحه محسوب صفر بالتصميم؛ جمع الأصفار وطبعه كـ«إجمالي الربح»
            // كان بيقرأ كأن مفيش ربح خالص (إيراد 45,896.80 جنب ربح 0.00). بنعرض «—» والملاحظة تحت.
            var missingCostRows = rows.Count(r => r.CostMissing);
            TotalRevenue = rows.Sum(r => r.Revenue).ToString("N2", CultureInfo.InvariantCulture);
            TotalProfit = missingCostRows > 0
                ? "—"
                : rows.Sum(r => r.Profit).ToString("N2", CultureInfo.InvariantCulture);
            TotalMaterials = rows.Sum(r => r.Materials).ToString("N2", CultureInfo.InvariantCulture);
            TotalLabor = rows.Sum(r => r.Labor).ToString("N2", CultureInfo.InvariantCulture);
            TotalWaste = rows.Sum(r => r.Waste).ToString("N2", CultureInfo.InvariantCulture);

            HasProfitNote = missingCostRows > 0;
            ProfitNote = missingCostRows > 0 ? $"تكلفة {missingCostRows} أمر غير مسجّلة — الربح مش دقيق" : string.Empty;

            var productivity = await _silk.ProductivityAsync(from, to);
            PiecesPerHour = productivity.Current.PiecesPerHour.ToString("N1", CultureInfo.InvariantCulture);
            DefectPct = ArFormat.Percent(productivity.Current.DefectPct, "N1");
            ReprintRate = ArFormat.Percent(productivity.Current.ReprintRate, "N1");
            PeriodLabel = productivity.PeriodLabel;
            PreviousLabel = productivity.PreviousLabel;
            PreviousPiecesPerHour = productivity.Previous.PiecesPerHour.ToString("N1", CultureInfo.InvariantCulture);
            PreviousDefectPct = ArFormat.Percent(productivity.Previous.DefectPct, "N1");
        }
        finally
        {
            IsLoading = false;
        }

        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    private static DateOnly ParseDate(string value, DateOnly fallback) =>
        DateOnly.TryParseExact(value, AppDate.AcceptedFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            ? parsed
            : fallback;

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();

    [RelayCommand]
    private void Back() => ShellNavigation.Show("Silk");
}
