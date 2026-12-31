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

    public FinancialReportViewModel(ProfitabilityService profitability) => _profitability = profitability;

    [ObservableProperty] private string periodLabel = string.Empty;
    [ObservableProperty] private string sewingRevenue = "0.00";
    [ObservableProperty] private string printingRevenue = "0.00";
    [ObservableProperty] private string totalRevenue = "0.00";
    [ObservableProperty] private string sewingCost = "0.00";

    /// <summary>تكلفة أوامر الطباعة المربوطة بأوامر الخياطة — بند منفصل، مش مضموم على الخياطة.</summary>
    [ObservableProperty] private string linkedPrintingCost = "0.00";
    [ObservableProperty] private string printingCost = "0.00";
    [ObservableProperty] private string totalCost = "0.00";
    [ObservableProperty] private string profit = "0.00";
    [ObservableProperty] private string margin = "0.0٪";
    [ObservableProperty] private string invoicedRevenue = "0.00";
    [ObservableProperty] private int standaloneJobs;
    [ObservableProperty] private string standaloneJobsText = "0";
    [ObservableProperty] private bool costMissing;
    [ObservableProperty] private string costMissingNote = string.Empty;

    public async Task LoadAsync()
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
        TotalCost = Money(cost);
        Profit = Money(net);
        // تكلفة = صفر وإيراد موجود = التكلفة مش مسجّلة، مش ربح حقيقي.
        CostMissing = cost <= 0m && revenue > 0m;
        CostMissingNote = CostMissing
            ? "التكلفة المسجّلة صفر: مفيش صرف خامات ولا أجور مسجّلة على أوامر الفترة، فالهامش ده مش ربح حقيقي."
            : string.Empty;

        // تكلفة مش مسجلة = هامش مش معروف: «—» أوضح من ١٠٠٪.
        Margin = CostMissing
            ? "—"
            : revenue > 0m
                ? (Math.Round(net / revenue * 100m, 1, MidpointRounding.AwayFromZero))
                    .ToString("0.0", CultureInfo.InvariantCulture) + "٪"
                : "0.0٪";
    }

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();

    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);
}
