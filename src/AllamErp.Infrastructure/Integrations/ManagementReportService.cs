using AllamErp.Application.Abstractions;
using AllamErp.Shared;
using AllamErp.Application.Services.Insights;
using AllamErp.Domain.Common;
using AllamErp.Infrastructure.Reporting;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Integrations;

public sealed record ManagementReportResult(string PdfPath, string Title, DateOnly From, DateOnly To,
    decimal Sales, decimal Collected, int ProducedQty, decimal WasteValue, decimal StockValue, decimal Payroll,
    decimal GrossProfit);

/// <summary>
/// بند ١٦٦: تقرير إداري شهري جاهز في ملف PDF واحد — المبيعات والتحصيل والإنتاج والهالك
/// والمخزون والرواتب والربح، من نفس الأرقام اللي التقارير بتعرضها، بدون تجميع يدوي.
/// </summary>
public sealed class ManagementReportService
{
    private readonly IAppDbContext _db;
    private readonly ReportsInsightsService _insights;
    private readonly IClock _clock;

    public ManagementReportService(IAppDbContext db, ReportsInsightsService insights, IClock clock)
    {
        _db = db;
        _insights = insights;
        _clock = clock;
    }

    public async Task<ManagementReportResult> BuildAsync(int year, int month, ExportHeader header,
        CancellationToken cancellationToken = default)
    {
        var from = new DateOnly(year, month, 1);
        var to = from.AddMonths(1).AddDays(-1);
        var owner = await _insights.OwnerDashboardAsync(cancellationToken);
        var departments = await _insights.DepartmentsAsync(from, to, cancellationToken);
        var onTime = await _insights.OnTimeDeliveryAsync(from, to, cancellationToken);
        var costs = await _insights.OrderActualCostAsync(from, to, cancellationToken);
        var purchases = await _insights.PurchaseVsConsumptionAsync(from, to, cancellationToken);

        var produced = await _db.ProductionLogs.Where(l => l.WorkDate >= from && l.WorkDate <= to)
            .SumAsync(l => (int?)l.QtyGood, cancellationToken) ?? 0;
        var wasteValue = await _db.WasteLogs.Where(w => w.WorkDate >= from && w.WorkDate <= to)
            .SumAsync(w => (decimal?)w.CostValue, cancellationToken) ?? 0m;
        // الراتب لازم يكون لشهر التقرير نفسه. قبل كده كان بياخد آخر مسير متسجل مهما كان شهره،
        // فتقرير شهر قديم كان بيطلع براتب شهر تاني.
        var payrollMonth = $"{year:0000}-{month:00}";
        var payroll = await _db.PayrollRuns.Where(r => r.Status != "cancelled" && r.Month == payrollMonth)
            .OrderByDescending(r => r.CreatedAt).Select(r => r.TotalNet).FirstOrDefaultAsync(cancellationToken);
        var sales = owner.Find("sales")?.Value ?? 0m;
        var collected = owner.Find("collections")?.Value ?? 0m;
        var stock = owner.Find("stock")?.Value ?? 0m;
        var profit = owner.Find("profit")?.Value ?? 0m;

        var sections = new List<ExportSection>
        {
            new("ملخص الشهر", new[] { new ExportColumn("البند", 2f), new ExportColumn("القيمة", 1f, true) },
                new[]
                {
                    new[] { "المبيعات", sales.ToString("N2") },
                    new[] { "التحصيل", collected.ToString("N2") },
                    new[] { "الربح الإجمالي", profit.ToString("N2") },
                    new[] { "القطع المنتجة", produced.ToString("N0") },
                    new[] { "قيمة الهالك", wasteValue.ToString("N2") },
                    new[] { "قيمة المخزون", stock.ToString("N2") },
                    new[] { "آخر مسير رواتب", payroll.ToString("N2") }
                }, Array.Empty<string>()),

            new("أداء الأقسام",
                new[]
                {
                    new ExportColumn("القسم", 1.2f), new ExportColumn("أوامر", .6f, true),
                    new ExportColumn("قطع", .7f, true), new ExportColumn("تكلفة القطعة", 1f, true),
                    new ExportColumn("هالك ٪", .7f, true), new ExportColumn("كفاءة ٪", .7f, true),
                    new ExportColumn("متأخر", .6f, true)
                },
                departments.Rows.Select(r => new[]
                {
                    r.DepartmentTitle, r.Orders.ToString("N0"), r.Qty.ToString("N0"), r.CostPerPiece.ToString("N2"),
                    r.WastePct.ToString("0.0"), r.EfficiencyPct.ToString("0.0"), r.LateOrders.ToString("N0")
                }).ToList(), Array.Empty<string>()),

            new("الالتزام بالتسليم",
                new[]
                {
                    new ExportColumn("البند", 1.4f), new ExportColumn("مسلَّم", .7f, true),
                    new ExportColumn("في الوقت", .7f, true), new ExportColumn("النسبة ٪", .8f, true),
                    new ExportColumn("متوسط التأخير (يوم)", 1.1f, true)
                },
                onTime.Departments.Select(d => new[]
                {
                    d.Department, d.Delivered.ToString("N0"), d.OnTime.ToString("N0"), d.OnTimePct.ToString("0.0"),
                    d.AvgDelayDays.ToString("0.0")
                }).ToList(),
                new[] { $"الإجمالي: {onTime.OnTimePct:0.0}٪ في الوقت · متوسط التأخير {onTime.AvgDelayDays:0.0} يوم" }),

            new("أعلى ١٠ أوامر في فرق التكلفة",
                new[]
                {
                    new ExportColumn("الأمر", 1f), new ExportColumn("العميل", 1.6f),
                    new ExportColumn("فعلي/قطعة", 1f, true), new ExportColumn("مقدّر/قطعة", 1f, true),
                    new ExportColumn("فرق ٪", .8f, true), new ExportColumn("هامش ٪", .8f, true)
                },
                costs.Rows.Take(10).Select(r => new[]
                {
                    r.OrderNumber, r.Customer, r.ActualPerPiece.ToString("N2"), r.EstimatedPerPiece.ToString("N2"),
                    r.VariancePct.ToString("0.0"), r.MarginPct.ToString("0.0")
                }).ToList(), Array.Empty<string>()),

            new("شراء مقابل استهلاك (أعلى ١٠ فروق)",
                new[]
                {
                    new ExportColumn("الصنف", 2f), new ExportColumn("اشتُري", .8f, true),
                    new ExportColumn("استُهلك", .8f, true), new ExportColumn("الفرق", .8f, true),
                    new ExportColumn("فرق ٪", .8f, true)
                },
                purchases.Rows.OrderByDescending(r => r.Difference).Take(10).Select(r => new[]
                {
                    r.Item, r.Purchased.ToString("0.###"), r.Consumed.ToString("0.###"),
                    r.Difference.ToString("0.###"), r.DifferencePct.ToString("0.0")
                }).ToList(), Array.Empty<string>())
        };

        var title = $"التقرير الإداري — {from:MMMM yyyy}";
        var path = ReportExporter.Pdf(title, $"{from:dd/MM/yyyy} — {to:dd/MM/yyyy}", sections, header);
        return new ManagementReportResult(path, title, from, to, sales, collected, produced, wasteValue, stock,
            payroll, profit);
    }
}
