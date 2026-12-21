using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Shared;
using QuestPDF.Fluent;

namespace AllamErp.Infrastructure.Reporting;

/// <summary>
/// يبني كرت تشغيل أمر الطباعة من بيانات الأمر ويحوّله PDF.
/// </summary>
public sealed class PrintingJobCardBuilder
{
    private readonly PrintingDetailQueryService _details;
    private readonly SettingsService _settings;

    public PrintingJobCardBuilder(PrintingDetailQueryService details, SettingsService settings)
    {
        _details = details;
        _settings = settings;
    }

    public async Task<CompanyHeader> CompanyAsync(CancellationToken cancellationToken = default)
    {
        var name = await _settings.GetAsync(SettingKeys.CompanyName, cancellationToken);
        var address = await _settings.GetAsync(SettingKeys.CompanyAddress, cancellationToken);
        var tax = await _settings.GetAsync(SettingKeys.CompanyTaxNo, cancellationToken);
        var phone = await _settings.GetAsync(SettingKeys.CompanyPhone, cancellationToken);

        return new CompanyHeader(
            string.IsNullOrWhiteSpace(name) ? "علام تكستايل" : name!,
            string.IsNullOrWhiteSpace(address) ? string.Empty : address!,
            string.IsNullOrWhiteSpace(tax) ? null : tax,
            string.IsNullOrWhiteSpace(phone) ? null : phone);
    }

    public async Task<PrintingJobCardPrintModel?> ModelAsync(int jobId, CancellationToken cancellationToken = default)
    {
        var detail = await _details.LoadAsync(jobId, cancellationToken);
        if (detail is null) return null;

        var mix = detail.Mix.Select(m => new PrintingJobCardColorRow(
            m.ColorNo, m.ColorName, m.InkType, m.ScreenNo, m.IsUnderbase, m.FlashAfter,
            m.CoveragePct, m.GramsPerPiece, m.OrderGrams, MixLabel(m))).ToList();

        var fabrics = detail.FabricColors
            .Select(f => new PrintingJobCardFabricRow(f.ColorName, f.QtyRequired, f.QtyPrinted, f.DefectQty))
            .ToList();

        var positions = detail.Positions
            .Select(p => new PrintingJobCardPositionRow(p.PositionName, p.Dimensions, p.Notes))
            .ToList();

        return new PrintingJobCardPrintModel(
            detail.JobNumber, detail.CustomerName, detail.DesignName, detail.BlanksSourceLabel,
            detail.PrintLocation, detail.InkType, detail.MeshCount, detail.DryerTemp,
            detail.QtyRequired, detail.QtyPrinted, detail.DefectQty, detail.ColorsCount, detail.ScreensCount,
            detail.Mix.Sum(m => m.OrderGrams), mix, fabrics, positions);
    }

    public async Task<byte[]?> RenderAsync(int jobId, CancellationToken cancellationToken = default)
    {
        var model = await ModelAsync(jobId, cancellationToken);
        if (model is null) return null;

        var company = await CompanyAsync(cancellationToken);
        return PdfDocuments.PrintingJobCard(company, model).GeneratePdf();
    }

    private static string MixLabel(PrintingMixRow row)
    {
        var parts = new List<string>(4);
        if (row.BinderPct > 0) parts.Add("بيندر " + Percent(row.BinderPct));
        if (row.PastePct > 0) parts.Add("بست " + Percent(row.PastePct));
        if (row.ThinnerPct > 0) parts.Add("مخفف " + Percent(row.ThinnerPct));
        if (row.RetarderPct > 0) parts.Add("ريتاردر " + Percent(row.RetarderPct));
        return parts.Count == 0 ? "غير مسجلة" : string.Join(" · ", parts);
    }

    private static string Percent(decimal value) =>
        value.ToString("N0", CultureInfo.InvariantCulture) + "%";
}
