using System.Collections.ObjectModel;
using AllamErp.Domain.Common;
using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Wpf.Formatting;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

public sealed record PrintingRowItem(string JobNumber, string Title, string Customer, string Status,
    string Qty, string Printed, string Waste, string Cost, string Price)
{
    /// <summary>حالة الأمر كتسمية لون من التوكنز في الكروت.</summary>
    public string StatusTone => Status switch
    {
        "مكتمل" or "تم التسليم" or "مكتملة" => "success",
        "متأخر" or "ملغي" => "danger",
        "قيد التنفيذ" or "جاري الطباعة" => "warning",
        _ => "neutral"
    };

    /// <summary>نسبة المطبوع من المطلوب — شريط تقدم في الكارت.</summary>
    public double ProgressPct
    {
        get
        {
            // الأرقام المعروضة بتتكتب باللاتيني؛ التحليل لازم يكون باللاتيني كمان،
            // وإلا "12.5" بترجع ٠ تحت ثقافة عربية والنسبة تطلع غلط.
            var required = decimal.TryParse(Qty.Replace(",", string.Empty), System.Globalization.NumberStyles.Number,
                System.Globalization.CultureInfo.InvariantCulture, out var q) ? q : 0m;
            var printed = decimal.TryParse(Printed.Replace(",", string.Empty), System.Globalization.NumberStyles.Number,
                System.Globalization.CultureInfo.InvariantCulture, out var p) ? p : 0m;
            return required <= 0m ? 0d : (double)Math.Round(Math.Min(100m, printed * 100m / required), 0);
        }
    }

    /// <summary>عدد الألوان كدوائر على الكارت.</summary>
    public string ColorsLabel { get; init; } = string.Empty;

    /// <summary>
    /// التكلفة الفعلية للقطعة (خامات مصروفة + أجور مراحل + هالك) ÷ الكمية المطلوبة.
    /// «التكلفة» في الكارت تقديرية من ورقة التكلفة، ودي الفعلية بعد ما الشغل يتسجل.
    /// </summary>
    public string ActualCostLabel { get; init; } = string.Empty;

    /// <summary>فيه تكلفة فعلية معروفة تتعرض جنب التقديرية؟</summary>
    public bool HasActualCost { get; init; }
}

/// <summary>
/// نظرة عامة على قسم الطباعة: مؤشرات أوامر الطباعة وآخر الأوامر،
/// والتفاصيل الكاملة في قسم السلك سكرين (نفس أوامر الطباعة).
/// </summary>
public sealed partial class PrintingViewModel : ObservableObject
{
    private readonly SilkScreenService _silk;
    private readonly PrintingJobCostService _jobCost;

    public PrintingViewModel(SilkScreenService silk, PrintingJobCostService jobCost)
    {
        _silk = silk;
        _jobCost = jobCost;
    }

    public ObservableCollection<PrintingRowItem> Rows { get; } = new();

    private readonly List<PrintingRowItem> _allRows = new();

    [ObservableProperty] private string searchText = string.Empty;

    partial void OnSearchTextChanged(string value) => ApplyRowFilter();

    /// <summary>بحث محلي في أوامر الطباعة (رقم الأمر/العنوان/العميل) — من غير إعادة تحميل.</summary>
    private void ApplyRowFilter() => AllamErp.Wpf.Services.LocalSearch.Apply(Rows, _allRows, SearchText);

    [ObservableProperty] private string activeJobs = AllamErp.Wpf.Formatting.MoneyFormat.Placeholder;
    [ObservableProperty] private string screensPreparing = AllamErp.Wpf.Formatting.MoneyFormat.Placeholder;
    [ObservableProperty] private string printedPieces = AllamErp.Wpf.Formatting.MoneyFormat.Placeholder;
    [ObservableProperty] private string defects = AllamErp.Wpf.Formatting.MoneyFormat.Placeholder;
    [ObservableProperty] private string settledRevenue = AllamErp.Wpf.Formatting.MoneyFormat.Placeholder;
    [ObservableProperty] private bool showCards = true;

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
        var page = await _silk.ListAsync(new SilkFilter(null, null, null, null, "all", 1, 60));
        var kpis = page.Kpis;

        // التكلفة الفعلية من المصدر الواحد (PrintingJobCostService): خامات مصروفة فعليًا
        // + أجور المراحل من سجلات أمر الإنتاج + الهالك. التقديرية بتفضل من ورقة التكلفة.
        IReadOnlyDictionary<int, PrintingJobCost> actualCosts = page.Rows.Count == 0
            ? new Dictionary<int, PrintingJobCost>()
            : await _jobCost.ComputeAsync(page.Rows.Select(r => r.Id).ToList());

        ActiveJobs = kpis.ActiveJobs.ToString("N0", CultureInfo.InvariantCulture);
        ScreensPreparing = kpis.ScreensPreparing.ToString("N0", CultureInfo.InvariantCulture);
        PrintedPieces = kpis.PrintedPieces.ToString("N0", CultureInfo.InvariantCulture);
        Defects = kpis.Defects.ToString("N0", CultureInfo.InvariantCulture);
        SettledRevenue = MoneyFormat.Amount(kpis.SettledRevenue);

        _allRows.Clear();
        foreach (var row in page.Rows)
        {
            var actual = actualCosts.TryGetValue(row.Id, out var jobCost) ? jobCost : null;
            var actualPerPiece = actual is null || row.QtyRequired <= 0
                ? 0m
                : RoundingPolicy.Round(actual.Total / row.QtyRequired, 2);
            var hasActual = actual is not null && actualPerPiece > 0m
                            && (actual.MaterialsActual || actual.LaborRecorded);

            _allRows.Add(new PrintingRowItem(row.JobNumber, row.JobTitle, row.CustomerName, row.StatusLabel,
                row.QtyRequired.ToString("N0", CultureInfo.InvariantCulture),
                row.QtyPrinted.ToString("N0", CultureInfo.InvariantCulture),
                row.DefectQty.ToString("N0", CultureInfo.InvariantCulture),
                row.CostPerPiece.ToString("N2", CultureInfo.InvariantCulture),
                row.SellingPricePerPiece.ToString("N2", CultureInfo.InvariantCulture))
            {
                ColorsLabel = $"{row.ColorsCount} لون · {row.ScreensCount} شبلونة",
                ActualCostLabel = hasActual ? $"فعلية {actualPerPiece.ToString("N2", CultureInfo.InvariantCulture)}" : string.Empty,
                HasActualCost = hasActual
            });
        }
        ApplyRowFilter();

        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    [RelayCommand]
    private void OpenSilk() => ShellNavigation.Show("Silk");

    [RelayCommand]
    private void NewJob() => ShellNavigation.Show("SilkJob");

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();

    /// <summary>تبديل بين الكروت (كانفس بصري) والجدول.</summary>
    [RelayCommand]
    private void ShowAsCards() => ShowCards = true;

    [RelayCommand]
    private void ShowAsTable() => ShowCards = false;

    /// <summary>فتح أمر الطباعة في قسم السلك سكرين.</summary>
    [RelayCommand]
    private void OpenJob(PrintingRowItem? row)
    {
        if (row is null) return;
        ShellNavigation.Show("Silk");
    }
}
