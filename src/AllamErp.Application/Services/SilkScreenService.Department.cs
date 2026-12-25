using AllamErp.Application.Abstractions;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>لون على الشبلونة: اسمه ونوع حبره وترتيبه في البرس، والجرامات وسعر الكيلو.</summary>
public sealed record SilkColorSpec(
    int ColorNo,
    string Name,
    string? InkType,
    int PrintOrder,
    decimal GramsPerPiece,
    decimal PricePerKg,
    IReadOnlyList<string>? GarmentColors = null,
    // جرامات الحبر للسم٢ لهذا اللون. صفر = ياخد قيمة الإعدادات Printing.InkGramsPerCm2.
    decimal GramsPerCm2 = 0m);

/// <summary>مقاس على الأمر مع سقوط الطبعة بتاعه.</summary>
public sealed record SilkSizeSpec(string SizeName, int Qty, decimal DropNeckCm, decimal DropWidthCm);

/// <summary>
/// بيانات التشغيل ومدخلات التكلفة الحقيقية لأمر السلك سكرين — كلها إدخال من الشاشة.
/// الافتراضي: طباعة للغير · الماكنة ملكي · هالك صفر (مفيش نسبة ثابتة في الحساب).
/// </summary>
public sealed record SilkOrderSetup(
    OperationMode Mode,
    bool MachineOwned,
    decimal WastePercent,
    decimal ScreenCostPerScreen,
    decimal FilmCostPerColor,
    decimal EmulsionCostPerScreen,
    decimal SensitizerCostPerScreen,
    decimal BlockerCostTotal,
    decimal BenzineCostTotal,
    decimal SolventCostTotal,
    decimal BlanksCostPerPiece,
    IReadOnlyList<SilkColorSpec>? Colors = null,
    IReadOnlyList<SilkSizeSpec>? Sizes = null,
    decimal LabourCostPerPiece = 0m,
    decimal ElectricityCostPerPiece = 0m);

/// <summary>الافتراضيات اللي بتفتح بيها شاشة أمر جديد في القسم — كلها من الإعدادات، مش ثوابت في الكود.</summary>
public sealed record SilkDepartmentDefaults(
    string Department,
    string DepartmentTitleAr,
    OperationMode DefaultMode,
    bool MachineOwned,
    decimal WastePercent,
    int MinOrderQty,
    decimal FilmCostPerColor,
    decimal EmulsionCostPerScreen,
    decimal InkGramsPerCm2);

/// <summary>ورقة أمر السلك سكرين كما بتتعرض: بيانات الأمر + الألوان + المقاسات + بنود التكلفة.</summary>
public sealed record SilkOrderSheetView(
    int JobId,
    string JobNumber,
    string Department,
    OperationMode Mode,
    bool MachineOwned,
    decimal WastePercent,
    int QtyRequired,
    int ColorsCount,
    int ScreensCount,
    string? DesignName,
    int CustomerId,
    decimal SalePricePerPiece,
    IReadOnlyList<SilkColorSpec> Colors,
    IReadOnlyList<SilkSizeSpec> Sizes,
    SilkOrderSheet Sheet);

/// <summary>
/// السطح اللي شاشة الأوامر الموحّدة بتنادي عليه لقسم السلك سكرين.
/// الشاشة بتاخد القسم كبارامتر، وأي حاجة خاصة بالسلك سكرين (الحبر · الشبلونة · الفيلم ·
/// الإيمولشن · البلاكر · البنزين · السولفت · الألوان · المقاسات) بتتحسب من هنا.
/// </summary>
public interface ISilkDepartmentOrders
{
    /// <summary>افتراضيات أمر جديد في القسم (نوع التشغيل · الماكنة · الهالك · أقل كمية · أسعار الفيلم والإيمولشن).</summary>
    Task<SilkDepartmentDefaults> DefaultsAsync(CancellationToken cancellationToken = default);

    /// <summary>معاينة ورقة التكلفة قبل الحفظ — نفس الحساب اللي بيتخزن.</summary>
    SilkOrderSheet Preview(SilkOrderInput input);

    /// <summary>ورقة أمر محفوظ: بنوده وتكلفته وربحه.</summary>
    Task<Result<SilkOrderSheetView>> SheetAsync(int jobId, CancellationToken cancellationToken = default);
}

public sealed partial class SilkScreenService : ISilkDepartmentOrders
{
    /// <summary>القسم اللي الخدمة دي بتبني أوامره.</summary>
    public const string Department = Departments.Silk;

    /// <summary>
    /// افتراضيات الشاشة: نوع التشغيل من العقد (<see cref="OperationModes.DefaultFor"/> = طباعة للغير للسلك سكرين)،
    /// الماكنة ملكي، الهالك صفر لحد ما المستخدم يكتبه، وأقل كمية وأسعار الفيلم/الإيمولشن من الإعدادات.
    /// </summary>
    public async Task<SilkDepartmentDefaults> DefaultsAsync(CancellationToken cancellationToken = default)
    {
        var minQty = await _settings.MinPrintingOrderQtyAsync(cancellationToken);
        var film = await _settings.GetDecimalAsync(SettingKeys.SeparationFilmCostPerScreen, 0m, cancellationToken);
        var emulsion = await _settings.GetDecimalAsync(SettingKeys.SeparationEmulsionCostPerScreen, 0m, cancellationToken);

        var inkGramsPerCm2 = await _settings.InkGramsPerCm2Async(cancellationToken);

        return new SilkDepartmentDefaults(Departments.Silk, Departments.TitleAr(Departments.Silk),
            OperationModes.DefaultFor(Departments.Silk), true, 0m, minQty, film, emulsion, inkGramsPerCm2);
    }

    public SilkOrderSheet Preview(SilkOrderInput input) => SilkOrderCosting.Calculate(input);

    /// <summary>بيانات الأمر وبنوده من قاعدة البيانات، والتكلفة بتتحسب من نفس المحرك.</summary>
    public async Task<Result<SilkOrderSheetView>> SheetAsync(int jobId, CancellationToken cancellationToken = default)
    {
        var job = await _db.PrintingJobs
            .Include(j => j.Colors)
            .Include(j => j.Sizes)
            .Include(j => j.FabricColors).ThenInclude(f => f.Lines)
            .FirstOrDefaultAsync(j => j.Id == jobId && !j.IsDeleted, cancellationToken);
        if (job is null) return Result.Failure<SilkOrderSheetView>(new Error("silk.missing", "أمر الطباعة غير موجود"));

        var colors = job.Colors
            .OrderBy(c => c.PrintOrder)
            .Select(c => new SilkColorSpec(c.ColorNo, c.ColorName, c.InkType, c.PrintOrder,
                c.InkGramsPerPiece, c.InkPricePerKg,
                job.FabricColors
                    .Where(f => f.Lines.Any(l => l.ColorNo == c.ColorNo))
                    .Select(f => f.FabricColorName).ToList()))
            .ToList();

        var sizes = job.Sizes
            .Select(s => new SilkSizeSpec(s.SizeName, s.QtyRequired, s.DropNeckCm, s.DropWidthCm))
            .ToList();

        var input = new SilkOrderInput(
            job.Mode, job.QtyRequired, job.WastePercent,
            colors.Select(c => new SilkInkSpec(c.ColorNo, c.Name, c.GramsPerPiece, c.PricePerKg)).ToList(),
            job.ColorsCount, job.ScreensCount,
            await CostLineTotalAsync(job.Id, "screen", cancellationToken),
            await CostLineTotalAsync(job.Id, "film", cancellationToken),
            await CostLineTotalAsync(job.Id, "emulsion", cancellationToken),
            await CostLineTotalAsync(job.Id, "sensitizer", cancellationToken),
            await CostLineTotalAsync(job.Id, "blocker", cancellationToken),
            await CostLineTotalAsync(job.Id, "benzine", cancellationToken),
            await CostLineTotalAsync(job.Id, "solvent", cancellationToken),
            await CostLinePerPieceAsync(job.Id, "labour", cancellationToken),
            await CostLinePerPieceAsync(job.Id, "electricity", cancellationToken),
            await CostLinePerPieceAsync(job.Id, "blanks", cancellationToken),
            job.SalePricePerPiece);

        return Result.Success(new SilkOrderSheetView(job.Id, job.JobNumber, job.Department, job.Mode,
            job.MachineOwned, job.WastePercent, job.QtyRequired, job.ColorsCount, job.ScreensCount,
            job.DesignName, job.CustomerId,
            job.SalePricePerPiece, colors, sizes, SilkOrderCosting.Calculate(input)));
    }

    /// <summary>بيانات التشغيل + الألوان + المقاسات + بنود التكلفة على الأمر، وتخزين تكلفة القطعة.</summary>
    private async Task<Result<SilkOrderSheet>> ApplySetupAsync(PrintingJob job, SilkOrderSetup setup,
        CancellationToken cancellationToken)
    {
        if (setup.WastePercent < 0m || setup.WastePercent > 100m)
            return Result.Failure<SilkOrderSheet>(new Error("silk.waste", "نسبة الهالك لازم تكون بين ٠ و١٠٠"));

        job.Department = Departments.Silk;
        job.Mode = setup.Mode;
        job.MachineOwned = setup.MachineOwned;
        job.WastePercent = setup.WastePercent;

        // جرامات الحبر للسم٢: المكتوبة يدوي لكل لون هي الـoverride، والفاضي بياخد مفتاح الإعدادات
        // (نفس المفتاح اللي شاشة فصل الألوان بتكتبه) عشان القسمين ما يختلفوش.
        var defaultGramsPerCm2 = await _settings.InkGramsPerCm2Async(cancellationToken);
        var colors = (setup.Colors ?? Array.Empty<SilkColorSpec>())
            .Where(c => c.PricePerKg > 0 || c.GramsPerPiece > 0)
            .ToList();

        // الألوان بترتيب البرس: الأسود آخر لون (قاعدة المصنع)، والباقي بترتيب المستخدم.
        var ordered = SilkPressOrder.Apply(colors, c => c.Name, c => c.PrintOrder).ToList();

        await ReplaceChildRowsAsync(job.Id, cancellationToken);

        foreach (var color in ordered)
        {
            _db.PrintingJobColors.Add(new PrintingJobColor
            {
                JobId = job.Id,
                ColorNo = color.ColorNo,
                ColorName = color.Name,
                InkType = color.InkType,
                PrintOrder = color.PrintOrder,
                InkGramsPerPiece = color.GramsPerPiece,
                InkPricePerKg = color.PricePerKg,
                GramsPerCm2 = color.GramsPerCm2 > 0m ? color.GramsPerCm2 : defaultGramsPerCm2
            });
        }

        // لون القطعة: كل لون قماش وليه الألوان المطبوعة عليه.
        var garmentIndex = 1;
        var garmentColors = ordered
            .SelectMany(c => (c.GarmentColors ?? Array.Empty<string>()).Select(g => (Garment: g.Trim(), Color: c)))
            .Where(x => !string.IsNullOrWhiteSpace(x.Garment))
            .GroupBy(x => x.Garment, StringComparer.Ordinal);

        foreach (var group in garmentColors)
        {
            var fabric = new PrintingFabricColor
            {
                JobId = job.Id,
                FabricColorName = group.Key,
                PrintOrder = garmentIndex++
            };
            foreach (var item in group)
            {
                fabric.Lines.Add(new PrintingFabricColorLine
                {
                    ColorNo = item.Color.ColorNo,
                    ColorName = item.Color.Name
                });
            }
            _db.PrintingFabricColors.Add(fabric);
        }

        foreach (var size in setup.Sizes ?? Array.Empty<SilkSizeSpec>())
        {
            if (string.IsNullOrWhiteSpace(size.SizeName)) continue;
            _db.PrintingJobSizes.Add(new PrintingJobSize
            {
                JobId = job.Id,
                SizeName = size.SizeName.Trim(),
                QtyRequired = Math.Max(0, size.Qty),
                DropNeckCm = size.DropNeckCm,
                DropWidthCm = size.DropWidthCm
            });
        }

        var input = new SilkOrderInput(
            setup.Mode, job.QtyRequired, setup.WastePercent,
            ordered.Select(c => new SilkInkSpec(c.ColorNo, c.Name, c.GramsPerPiece, c.PricePerKg)).ToList(),
            job.ColorsCount, job.ScreensCount,
            setup.ScreenCostPerScreen, setup.FilmCostPerColor, setup.EmulsionCostPerScreen,
            setup.SensitizerCostPerScreen, setup.BlockerCostTotal, setup.BenzineCostTotal, setup.SolventCostTotal,
            setup.LabourCostPerPiece, setup.ElectricityCostPerPiece, setup.BlanksCostPerPiece,
            job.SalePricePerPiece);

        var sheet = SilkOrderCosting.Calculate(input);

        // ورقة التكلفة بتتخزن بند بند — عشان تتفتح تاني بنفس الأرقام وتتطبع.
        foreach (var line in sheet.Lines)
        {
            _db.PrintingCostLines.Add(new PrintingCostLine
            {
                JobId = job.Id,
                Category = CategoryOf(line.Kind),
                Description = line.TitleAr,
                IsFixed = line.IsFixed,
                Amount = line.Total,
                Basis = line.IsFixed ? "job" : "piece"
            });
        }

        job.CostPerPiece = sheet.UnitCost;
        return Result.Success(sheet);
    }

    private static string CategoryOf(SilkCostKind kind) => kind switch
    {
        SilkCostKind.Ink => "ink",
        SilkCostKind.Screen => "screen",
        SilkCostKind.Film => "film",
        SilkCostKind.Emulsion => "emulsion",
        SilkCostKind.Sensitizer => "sensitizer",
        SilkCostKind.Blocker => "blocker",
        SilkCostKind.Benzine => "benzine",
        SilkCostKind.Solvent => "solvent",
        SilkCostKind.Labour => "labour",
        SilkCostKind.Electricity => "electricity",
        SilkCostKind.Blanks => "blanks",
        _ => "waste"
    };

    /// <summary>مسح أولاد الأمر قبل إعادة الكتابة — التعديل بيستبدل البنود مش يضيف عليها.</summary>
    private async Task ReplaceChildRowsAsync(int jobId, CancellationToken cancellationToken)
    {
        var colors = await _db.PrintingJobColors.Where(c => c.JobId == jobId).ToListAsync(cancellationToken);
        if (colors.Count > 0) _db.PrintingJobColors.RemoveRange(colors);

        var sizes = await _db.PrintingJobSizes.Where(s => s.JobId == jobId).ToListAsync(cancellationToken);
        if (sizes.Count > 0) _db.PrintingJobSizes.RemoveRange(sizes);

        var fabrics = await _db.PrintingFabricColors.Include(f => f.Lines).Where(f => f.JobId == jobId)
            .ToListAsync(cancellationToken);
        if (fabrics.Count > 0) _db.PrintingFabricColors.RemoveRange(fabrics);

        var lines = await _db.PrintingCostLines.Where(l => l.JobId == jobId).ToListAsync(cancellationToken);
        if (lines.Count > 0) _db.PrintingCostLines.RemoveRange(lines);
    }

    private async Task<decimal> CostLineTotalAsync(int jobId, string category, CancellationToken cancellationToken) =>
        await _db.PrintingCostLines.Where(l => l.JobId == jobId && l.Category == category)
            .SumAsync(l => (decimal?)l.Amount, cancellationToken) ?? 0m;

    /// <summary>البند اللي اتخزن إجمالي بيتقسم على الكمية عشان يدخل الحساب تاني كتكلفة للقطعة.</summary>
    private async Task<decimal> CostLinePerPieceAsync(int jobId, string category, CancellationToken cancellationToken)
    {
        var total = await CostLineTotalAsync(jobId, category, cancellationToken);
        var qty = await _db.PrintingJobs.Where(j => j.Id == jobId).Select(j => j.QtyRequired)
            .FirstOrDefaultAsync(cancellationToken);
        return qty <= 0 ? 0m : Math.Round(total / qty, 4, MidpointRounding.AwayFromZero);
    }
}
