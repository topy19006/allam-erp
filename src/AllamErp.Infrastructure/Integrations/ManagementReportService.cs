using AllamErp.Application.Abstractions;
using AllamErp.Shared;
using AllamErp.Domain.Common;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Reporting;

namespace AllamErp.Infrastructure.Integrations;

public sealed record ManagementReportResult(string PdfPath, string Title, DateOnly From, DateOnly To,
    decimal Sales, decimal Collected, int ProducedQty, decimal WasteValue, decimal StockValue, decimal Payroll,
    decimal GrossProfit);

/// <summary>
/// بند ١٦٦: تقرير إداري شهري جاهز في ملف PDF واحد — المبيعات والتحصيل والإنتاج والهالك
/// والمخزون والرواتب والربح، من نفس الأرقام اللي التقارير بتعرضها، بدون تجميع يدوي.
///
/// ٣٠/١٢: الأقسام بقت بتتبني من ReportBuilder بنفس مفتاح الفهرس «management»، فالشاشة
/// والتصدير الموحد والتقرير المجدول بيطلعوا كلهم من نفس الحساب — مفيش نسختين من الأرقام.
/// </summary>
public sealed class ManagementReportService
{
    private readonly AppDbContext _db;
    private readonly IClock _clock;

    public ManagementReportService(AppDbContext db, IClock clock)
    {
        _db = db;
        _clock = clock;
    }

    public async Task<ManagementReportResult> BuildAsync(int year, int month, ExportHeader header,
        CancellationToken cancellationToken = default)
    {
        var from = new DateOnly(year, month, 1);
        var to = from.AddMonths(1).AddDays(-1);
        var report = await new ReportBuilder(_db, _clock).BuildManagementAsync(from, to, cancellationToken);

        var title = $"التقرير الإداري — {from.ToString("MMMM yyyy", new System.Globalization.CultureInfo("ar-EG"))}";
        var path = ReportExporter.Pdf(title, $"{from:dd/MM/yyyy} — {to:dd/MM/yyyy}", report.Sections, header);
        return new ManagementReportResult(path, title, from, to, report.Sales, report.Collected,
            report.ProducedQty, report.WasteValue, report.StockValue, report.Payroll, report.GrossProfit);
    }
}
