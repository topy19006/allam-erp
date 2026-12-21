using System.Globalization;
using AllamErp.Application.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>سطر في جدول الخلطة: لون الطباعة ونسب مكوّنات الحبر واستهلاكه للأمر.</summary>
public sealed record PrintingMixRow(int ColorNo, string ColorName, string InkType, string ScreenNo, int MeshCount,
    bool IsUnderbase, bool FlashAfter, decimal CoveragePct, decimal GramsPerPiece, decimal OrderGrams,
    decimal BinderPct, decimal PastePct, decimal ThinnerPct, decimal RetarderPct, string Viscosity);

/// <summary>لون قماش في الأمر مع الكميات.</summary>
public sealed record PrintingFabricRow(string ColorName, string Hex, int QtyRequired, int QtyPrinted, int DefectQty);

/// <summary>موضع طباعة في جدول السقوط.</summary>
public sealed record PrintingPositionRow(string PositionName, string Dimensions, string Notes);

public sealed record PrintingDetail(
    int JobId,
    string JobNumber,
    string CustomerName,
    string DesignName,
    string StatusLabel,
    string BlanksSourceLabel,
    string PrintLocation,
    string InkType,
    int QtyRequired,
    int QtyPrinted,
    int DefectQty,
    int ColorsCount,
    int ScreensCount,
    int MeshCount,
    string DryerTemp,
    decimal CostPerPiece,
    decimal SalePricePerPiece,
    string CreatedAt,
    IReadOnlyList<PrintingMixRow> Mix,
    IReadOnlyList<PrintingFabricRow> FabricColors,
    IReadOnlyList<PrintingPositionRow> Positions);

/// <summary>تفاصيل أمر الطباعة: الخلطة وألوان القماش وجدول السقوط.</summary>
public sealed class PrintingDetailQueryService
{
    private readonly IAppDbContext _db;

    public PrintingDetailQueryService(IAppDbContext db) => _db = db;

    /// <summary>آخر أمر طباعة مسجّل — الشاشة بتفتح عليه افتراضيًا.</summary>
    public Task<int?> LatestJobIdAsync(CancellationToken cancellationToken = default) =>
        _db.PrintingJobs.Where(j => !j.IsDeleted).OrderByDescending(j => j.Id)
            .Select(j => (int?)j.Id).FirstOrDefaultAsync(cancellationToken);

    public async Task<PrintingDetail?> LoadAsync(int jobId, CancellationToken cancellationToken = default)
    {
        var job = await _db.PrintingJobs.Where(j => j.Id == jobId && !j.IsDeleted)
            .Select(j => new
            {
                j.Id, j.JobNumber, j.DesignName, j.Status, j.BlanksSource, j.PrintLocation, j.InkType,
                j.QtyRequired, j.QtyPrinted, j.DefectQty, j.ColorsCount, j.ScreensCount, j.MeshCount,
                j.DryerTemp, j.CostPerPiece, j.SalePricePerPiece, j.CreatedAt, j.CustomerId
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (job is null) return null;

        var customerName = await _db.Customers.Where(c => c.Id == job.CustomerId)
            .Select(c => c.Name).FirstOrDefaultAsync(cancellationToken) ?? "—";

        var colors = await _db.PrintingJobColors.Where(c => c.JobId == jobId)
            .OrderBy(c => c.ColorNo).ToListAsync(cancellationToken);

        var mix = colors.Select(c => new PrintingMixRow(
            c.ColorNo,
            c.ColorName,
            string.IsNullOrWhiteSpace(c.InkType) ? "—" : c.InkType!,
            string.IsNullOrWhiteSpace(c.ScreenNo) ? "—" : c.ScreenNo!,
            job.MeshCount ?? 0,
            c.IsUnderbase,
            c.FlashAfter,
            c.CoveragePct,
            c.InkGramsPerPiece,
            Math.Round(c.InkGramsPerPiece * job.QtyRequired, 0, MidpointRounding.AwayFromZero),
            c.BinderPct, c.PastePct, c.ThinnerPct, c.RetarderPct,
            c.ViscositySeconds is null
                ? "—"
                : c.ViscositySeconds.Value.ToString("N0", CultureInfo.InvariantCulture) + " ث")).ToList();

        var fabrics = await _db.PrintingJobFabricColors.Where(f => f.JobId == jobId)
            .OrderBy(f => f.Id)
            .Select(f => new PrintingFabricRow(f.ColorName,
                string.IsNullOrWhiteSpace(f.ColorHex) ? "#E7E2D8" : f.ColorHex!,
                f.QtyRequired, f.QtyPrinted, f.DefectQty))
            .ToListAsync(cancellationToken);

        var positions = await _db.PrintingJobPositions.Where(p => p.JobId == jobId)
            .OrderBy(p => p.Id)
            .Select(p => new PrintingPositionRow(p.PositionName,
                p.WidthCm.ToString("N1", CultureInfo.InvariantCulture) + " × "
                + p.HeightCm.ToString("N1", CultureInfo.InvariantCulture) + " سم",
                p.Notes ?? "—"))
            .ToListAsync(cancellationToken);

        return new PrintingDetail(
            job.Id, job.JobNumber, customerName,
            string.IsNullOrWhiteSpace(job.DesignName) ? "—" : job.DesignName!,
            PrintingStatusLabel(job.Status),
            job.BlanksSource == "own" ? "قماش من الورشة" : "قماش من العميل",
            string.IsNullOrWhiteSpace(job.PrintLocation) ? "—" : job.PrintLocation!,
            string.IsNullOrWhiteSpace(job.InkType) ? "—" : job.InkType!,
            job.QtyRequired, job.QtyPrinted, job.DefectQty,
            job.ColorsCount, job.ScreensCount, job.MeshCount ?? 0,
            job.DryerTemp is null ? "—" : job.DryerTemp.Value.ToString(CultureInfo.InvariantCulture) + "°م",
            job.CostPerPiece, job.SalePricePerPiece,
            job.CreatedAt.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
            mix, fabrics, positions);
    }

    private static string PrintingStatusLabel(string status) => status switch
    {
        "prep" => "تجهيز",
        "printing" => "تحت الطباعة",
        "dryer" => "فرن التجفيف",
        "quality" => "مراجعة جودة",
        "completed" => "مكتمل",
        "cancelled" => "ملغي",
        _ => status
    };
}
