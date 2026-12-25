using AllamErp.Application.Abstractions;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

public sealed record DtfDesignRequest(
    string Name,
    decimal WidthCm,
    decimal HeightCm,
    int Qty,
    bool AllowRotation,
    bool CustomerApproved,
    string? ImagePath = null,
    string? Notes = null);

/// <summary>طلب حساب تكلفة أمر DTF — نفس المدخلات اللي المستخدم بيدخلها في النموذج.</summary>
public sealed record DtfCostRequest(
    IReadOnlyList<DtfDesignRequest> Designs,
    int? PrinterId,
    int? PressProfileId,
    string QualityMode,
    bool WhiteInkMode,
    decimal? WhiteCoveragePct,
    bool IncludePressing,
    bool MachineOwned,
    decimal WastePercent,
    decimal SellingPriceTotal,
    bool BlanksAreOurs = false,
    decimal BlankUnitCost = 0m,
    int? FilmConsumableId = null);

/// <summary>معاينة التكلفة: التعشيش + بنود التكلفة + الإعدادات اللي اتحسبت بيها.</summary>
public sealed record DtfCostPreview(
    DtfNestingResult Nesting,
    DtfCostResult Cost,
    DtfDepartmentSettings Settings,
    string PrinterName,
    string QualityLabel,
    int TotalTransfers,
    decimal WhiteCoveragePct);

/// <summary>
/// بيركّب مدخلات محرك التكلفة من بيانات القسم الحقيقية (الطابعة والخامات والمعدلات والمكبس والإعدادات)
/// وبعدها ينادي <see cref="DtfCosting"/> — كل الحساب في الـDomain، والخدمة دي بس بتجيب الأرقام.
/// </summary>
public sealed class DtfCostService
{
    private readonly IAppDbContext _db;
    private readonly DtfSettingsService _settings;

    public DtfCostService(IAppDbContext db, DtfSettingsService settings)
    {
        _db = db;
        _settings = settings;
    }

    public async Task<DtfCostPreview> PreviewAsync(DtfCostRequest request, string orderRef = "ORDER",
        CancellationToken cancellationToken = default)
    {
        if (request.Designs.Count == 0)
            throw new DomainException("أمر DTF لازم يكون فيه تصميم واحد على الأقل.");

        var settings = await _settings.ReadAsync(cancellationToken);
        if (!settings.IsComplete)
        {
            throw new DomainException(
                "إعدادات قسم DTF ناقصة: " + string.Join("، ", settings.Missing) +
                " — سجّلها من إعدادات القسم الأول.");
        }

        var printers = await _db.DtfPrinters
            .Where(p => !p.IsDeleted && p.IsActive)
            .OrderBy(p => p.Id)
            .ToListAsync(cancellationToken);
        if (printers.Count == 0)
            throw new DomainException("مفيش طابعة DTF مسجلة. سجّل الطابعة بسرعاتها وكهربائها الأول.");

        var printer = request.PrinterId is { } printerId
            ? printers.FirstOrDefault(p => p.Id == printerId) ?? printers[0]
            : printers[0];

        var quality = DtfQualityMode.All.Contains(request.QualityMode)
            ? request.QualityMode
            : DtfQualityMode.Normal;

        var rate = await _db.DtfConsumptionRates
            .Where(r => !r.IsDeleted && r.QualityMode == quality)
            .OrderByDescending(r => r.CalibratedAt)
            .FirstOrDefaultAsync(cancellationToken);
        if (rate is null)
            throw new DomainException(
                $"معدلات استهلاك وضع الجودة ({DtfQualityMode.Label(quality)}) مش مسجلة. سجّلها من معايرة القسم.");

        var consumables = await _db.DtfConsumables
            .Where(c => !c.IsDeleted && c.IsActive)
            .ToListAsync(cancellationToken);

        DtfConsumable Need(string kind, string label) =>
            consumables.FirstOrDefault(c => c.Kind == kind)
            ?? throw new DomainException($"خامة ({label}) مش مسجلة في قسم DTF.");

        var film = request.FilmConsumableId is { } filmId
            ? consumables.FirstOrDefault(c => c.Id == filmId && c.Kind == DtfConsumableKind.Film)
              ?? Need(DtfConsumableKind.Film, "فيلم")
            : Need(DtfConsumableKind.Film, "فيلم");
        var powder = Need(DtfConsumableKind.Powder, "بودر");
        var cmyk = Need(DtfConsumableKind.CmykInk, "حبر ألوان");
        var white = Need(DtfConsumableKind.WhiteInk, "حبر أبيض");

        DtfPressProfile? press = null;
        if (request.PressProfileId is { } pressId)
        {
            press = await _db.DtfPressProfiles
                .FirstOrDefaultAsync(p => p.Id == pressId && !p.IsDeleted, cancellationToken);
        }

        press ??= await _db.DtfPressProfiles
            .Where(p => !p.IsDeleted && p.IsActive)
            .OrderBy(p => p.Id)
            .FirstOrDefaultAsync(cancellationToken);

        var rollWidthCm = film.WidthCm > 0m ? film.WidthCm : printer.PrintableWidthCm;

        var nesting = DtfNesting.Pack(
            request.Designs.Select((d, index) => new DtfNestDesign(
                $"D{index + 1}", orderRef, d.Name, d.WidthCm, d.HeightCm, d.Qty, d.AllowRotation)).ToList(),
            rollWidthCm, settings.SideMarginCm, settings.TopBottomMarginCm, settings.DesignGapCm,
            settings.MaxSheetLengthM);

        var totalTransfers = request.Designs.Sum(d => d.Qty);
        var whiteCoverage = request.WhiteCoveragePct ?? rate.DefaultWhiteCoveragePct;

        var input = new DtfCostInput(
            nesting.TotalFilmLengthM,
            nesting.TotalFilmAreaUsedM2,
            nesting.TotalPrintedDesignAreaM2,
            nesting.Sheets.Count,
            totalTransfers,
            settings.DefectRatePct,
            film.PricePerUnit,
            cmyk.PricePerUnit,
            white.PricePerUnit,
            powder.PricePerUnit,
            rate.CmykMlPerM2,
            rate.WhiteMlPerM2,
            rate.PowderGPerM2,
            rate.InkLossPct,
            rate.PowderLossPct,
            false,
            request.WhiteInkMode && printer.WhiteInkMode,
            whiteCoverage,
            printer.SpeedForMode(quality),
            printer.ElectricityPerHour,
            printer.MaintenancePerHour,
            printer.DepreciationPerHour,
            settings.OutsourcePerHour,
            request.MachineOwned,
            settings.RentPerHour,
            press?.OvenCostPerHour ?? 0m,
            settings.HandlingMinPerSheet,
            settings.HandlingMinPerPiece,
            settings.LabourRatePerHour,
            request.IncludePressing,
            press?.PressSeconds ?? 0m,
            press?.PressCostPerHour ?? 0m,
            request.WastePercent,
            request.SellingPriceTotal,
            request.BlanksAreOurs,
            request.BlankUnitCost);

        var cost = DtfCosting.Calculate(input);

        return new DtfCostPreview(nesting, cost, settings, printer.Name, DtfQualityMode.Label(quality),
            totalTransfers, whiteCoverage);
    }
}
