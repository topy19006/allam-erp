using System.Globalization;
using AllamErp.Application.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

/// <summary>
/// التقرير المالي للقسمين. إيراد وتكلفة الخياطة من ملخص الأقسام،
/// وإيراد وتكلفة أوامر الطباعة المستقلة بقاعدة FIN-02 بالحرف — مفيش عدّ مزدوج
/// (الأمر المرتبط بأوردر بيتحسب جوّه الأوردر).
/// </summary>
public sealed partial class FinancialReportViewModel : ObservableObject
{
    private readonly ProfitabilityService _profitability;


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

    public FinancialReportViewModel(ProfitabilityService profitability) => _profitability = profitability;

    [ObservableProperty] private string periodLabel = string.Empty;
    [ObservableProperty] private string sewingRevenue = "—";
    [ObservableProperty] private string printingRevenue = "—";
    [ObservableProperty] private string totalRevenue = "—";
    [ObservableProperty] private string sewingCost = "—";

    /// <summary>تكلفة أوامر الطباعة المربوطة بأوامر الخياطة — بند منفصل، مش مضموم على الخياطة.</summary>
    [ObservableProperty] private string linkedPrintingCost = "—";
    [ObservableProperty] private string printingCost = "—";
    [ObservableProperty] private string totalCost = "—";
    [ObservableProperty] private string profit = "0.00";
    [ObservableProperty] private string margin = "0.0٪";
    [ObservableProperty] private string invoicedRevenue = "—";
    [ObservableProperty] private int standaloneJobs;
    [ObservableProperty] private string standaloneJobsText = "—";
    [ObservableProperty] private bool costMissing;
    [ObservableProperty] private string costMissingNote = string.Empty;

    public async Task LoadAsync()
    {
        var completed = false;
        BeginLoadVisual();
    try
    {
        var today = DateTime.Today;
        var from = new DateOnly(today.Year, today.Month, 1);
        var to = from.AddMonths(1).AddDays(-1);

        var summary = await _profitability.SummaryAsync(from, to);
        var standaloneResult = await _profitability.StandaloneFinancialAsync(from, to);
        var printingRevenueValue = standaloneResult.Revenue;
        var printingCostValue = standaloneResult.Cost;

        var standalone = standaloneResult.JobCount;
        StandaloneJobs = standalone;
        StandaloneJobsText = standalone.ToString("N0", CultureInfo.InvariantCulture);

        PeriodLabel = $"{from.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture)} — {to.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture)}";
        SewingRevenue = Money(summary.SewingRevenue);
        PrintingRevenue = Money(printingRevenueValue);
        SewingCost = Money(summary.SewingCost);
        LinkedPrintingCost = Money(summary.LinkedPrintingCost);
        PrintingCost = Money(printingCostValue);
        InvoicedRevenue = Money(summary.InvoicedRevenue);

        var revenue = summary.SewingRevenue + printingRevenueValue;
        var cost = summary.SewingCost + summary.LinkedPrintingCost + printingCostValue;
        var net = revenue - cost;

        TotalRevenue = Money(revenue);
        // تكلفة = صفر وإيراد موجود = التكلفة مش مسجّلة، مش ربح حقيقي.
        CostMissing = cost <= 0m && revenue > 0m;
        // والكارت مايقولش «إجمالي التكلفة 0.00» وهو نفسه بيقول «الربح —»: الرقم الظاهر
        // بيقول إن التكلفة معروفة وهي صفر، والشرطة بتقول إنها مش معروفة. الاتنين مش مع بعض.
        TotalCost = CostMissing ? "—" : Money(cost);
        CostMissingNote = CostMissing
            ? "التكلفة المسجّلة صفر: مفيش صرف خامات ولا أجور مسجّلة على أوامر الفترة، فالهامش ده مش ربح حقيقي."
            : string.Empty;

        // تكلفة مش مسجّلة = مفيش ربح ولا هامش يتحسبوا. ١٠٠٪ من إيراد بتقرأ «ربح كامل» وهو مش ربح.
        Profit = CostMissing ? "—" : Money(net);
        // «0.0٪» على إيراد صفر كانت نسبة مخترعة لمقام مش موجود — الشرطة هي الجواب الصح.
        Margin = CostMissing || revenue <= 0m
            ? "—"
            : (Math.Round(net / revenue * 100m, 1, MidpointRounding.AwayFromZero))
                .ToString("0.0", CultureInfo.InvariantCulture) + "٪";
        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();

    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);
}
