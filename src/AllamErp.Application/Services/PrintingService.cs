using AllamErp.Application.Abstractions;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

public sealed record PrintingKpis(int RunningJobs, int ScreensInPrep, int PiecesPrinted, int TotalWaste,
    decimal CollectedRevenue);

public sealed record PrintingJobRequest(int CustomerId, string? DesignName, int QtyRequired,
    string BlanksSource, decimal SalePricePerPiece, int ColorsCount, int ScreensCount,
    string? InkType = null, string? PrintLocation = null, int? ProductionOrderId = null,
    OperationMode? Mode = null, bool MachineOwned = true, decimal WastePercent = 0m,
    decimal MachineDepreciationPerUnit = 0m, decimal MachineOutsourcePerUnit = 0m,
    decimal CustomerGoodsPerUnit = 0m);

/// <summary>
/// Silk screen printing is an independent department. Linking a job to a sewing order is optional and
/// never turns printing into a production stage.
/// </summary>
public sealed class PrintingService
{
    private readonly IAppDbContext _db;
    private readonly IDocumentSequenceService _numbers;
    private readonly SettingsService _settings;
    private readonly IAuditWriter _audit;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;

    public PrintingService(IAppDbContext db, IDocumentSequenceService numbers, SettingsService settings,
        IAuditWriter audit, ICurrentUser currentUser, IClock clock)
    {
        _db = db;
        _numbers = numbers;
        _settings = settings;
        _audit = audit;
        _currentUser = currentUser;
        _clock = clock;
    }

    /// <summary>Creates a printing job. Quantities below the configured minimum need a written admin override.</summary>
    public async Task<Result<PrintingJob>> CreateJobAsync(PrintingJobRequest request, string? overrideReason = null,
        CancellationToken cancellationToken = default)
    {
        if (request.QtyRequired <= 0)
            return Result.Failure<PrintingJob>(new Error("printing.qty", "الكمية يجب أن تكون أكبر من صفر"));

        // مراجعة ٢٧/١٢: كان بيقبل أمر طباعة بلا اسم تصميم، وبصفر ألوان وشاشات، وبسعر بيع سالب.
        if (string.IsNullOrWhiteSpace(request.DesignName))
            return Result.Failure<PrintingJob>(new Error("printing.design", "اسم التصميم مطلوب"));
        if (request.ColorsCount <= 0 || request.ScreensCount <= 0)
            return Result.Failure<PrintingJob>(new Error("printing.colors",
                "عدد الألوان وعدد الشاشات لازم يكون أكبر من صفر"));
        if (request.SalePricePerPiece < 0m)
            return Result.Failure<PrintingJob>(new Error("printing.price", "سعر البيع لا يكون سالب"));

        var minimum = await _settings.MinPrintingOrderQtyAsync(cancellationToken);
        if (request.QtyRequired < minimum)
        {
            if (string.IsNullOrWhiteSpace(overrideReason))
                return Result.Failure<PrintingJob>(new Error("printing.minimum",
                    $"أقل كمية للطباعة {minimum} قطعة، أو أدخل سبب تجاوز إداري"));

            if (!_currentUser.HasPermission(Modules.Printing, PermissionAction.Edit))
                return Result.Failure<PrintingJob>(new Error("printing.override", "التجاوز الإداري للمدير فقط"));
        }

        var customer = await _db.Customers.FirstOrDefaultAsync(c => c.Id == request.CustomerId, cancellationToken);
        if (customer is null) return Result.Failure<PrintingJob>(new Error("printing.customer", "العميل غير موجود"));

        var number = await _numbers.NextAsync(DocumentNumber.PrintingJob, _clock.Today.Year, cancellationToken);
        var job = new PrintingJob
        {
            JobNumber = number,
            ProductionOrderId = request.ProductionOrderId,
            CustomerId = request.CustomerId,
            DesignName = request.DesignName,
            QtyRequired = request.QtyRequired,
            BlanksSource = request.BlanksSource,
            ColorsCount = request.ColorsCount,
            ScreensCount = request.ScreensCount,
            InkType = request.InkType,
            PrintLocation = request.PrintLocation,
            SalePricePerPiece = request.SalePricePerPiece,
            // أقسام الطباعة افتراضها «طباعة للغير»، والاختيار بيتغيّر على الأمر.
            Mode = request.Mode ?? OperationModes.DefaultFor(Departments.Silk),
            MachineOwned = request.MachineOwned,
            WastePercent = request.WastePercent,
            MachineDepreciationPerUnit = request.MachineDepreciationPerUnit,
            MachineOutsourcePerUnit = request.MachineOutsourcePerUnit,
            CustomerGoodsPerUnit = request.CustomerGoodsPerUnit,
            Status = PrintingJobStatus.Prep,
            CreatedAt = _clock.UtcNow,
            CreatedByUserId = _currentUser.UserId
        };

        _db.PrintingJobs.Add(job);
        await _db.SaveChangesAsync(cancellationToken);

        if (!string.IsNullOrWhiteSpace(overrideReason))
        {
            await _audit.WriteAsync("printing.minimumOverride", nameof(PrintingJob), job.Id.ToString(),
                newValueJson: $"qty={request.QtyRequired};minimum={minimum}", reason: overrideReason,
                cancellationToken: cancellationToken);
        }

        return Result.Success(job);
    }

    /// <summary>Recomputes the job cost from its colour lines and stores the per-piece snapshot.</summary>
    public async Task<Result<PrintingCostResult>> RecalculateCostAsync(int jobId, decimal filmCostPerColor,
        decimal emulsionCostPerScreen, decimal pieceWage, decimal energyPerPiece, decimal solventPerPiece,
        decimal otherPerPiece, decimal wasteMaterialsCost, CancellationToken cancellationToken = default)
    {
        var job = await _db.PrintingJobs.Include(j => j.Colors)
            .FirstOrDefaultAsync(j => j.Id == jobId, cancellationToken);
        if (job is null) return Result.Failure<PrintingCostResult>(new Error("printing.job", "أمر الطباعة غير موجود"));
        if (job.Colors.Count == 0)
            return Result.Failure<PrintingCostResult>(new Error("printing.colors", "أضف ألوان الأمر أولًا"));

        var input = new PrintingCostInput(
            job.QtyRequired, job.QtyPrinted, job.DefectQty,
            job.Colors.Select(c => new InkColorInput(c.ColorNo, c.ColorName, c.PrintAreaCm2, c.CoveragePct,
                c.GramsPerCm2, c.InkPricePerKg, c.DirectGramsPer1000Pieces)).ToList(),
            filmCostPerColor, emulsionCostPerScreen, job.ColorsCount, job.ScreensCount,
            pieceWage, energyPerPiece, solventPerPiece, otherPerPiece, wasteMaterialsCost, job.SalePricePerPiece);

        PrintingCostResult result;
        try
        {
            result = PrintingCostingService.Calculate(input);
        }
        catch (DomainException ex)
        {
            return Result.Failure<PrintingCostResult>(new Error("printing.invalid", ex.Message));
        }

        job.CostPerPiece = result.CostPerGoodPiece;
        await _db.SaveChangesAsync(cancellationToken);
        return Result.Success(result);
    }

    /// <summary>Settles a job: the amount due uses the printed quantity when present, otherwise the required quantity.</summary>
    public async Task<Result<decimal>> SettleAsync(int jobId, decimal paidAmount, DateOnly paidDate,
        CancellationToken cancellationToken = default)
    {
        var job = await _db.PrintingJobs.FirstOrDefaultAsync(j => j.Id == jobId, cancellationToken);
        if (job is null) return Result.Failure<decimal>(new Error("printing.job", "أمر الطباعة غير موجود"));
        if (paidAmount <= 0m) return Result.Failure<decimal>(new Error("printing.amount", "المبلغ غير صالح"));

        var due = PrintingCostingService.AmountDue(job.SalePricePerPiece, job.QtyRequired, job.QtyPrinted);
        job.SettledAmount = RoundingPolicy.Money((job.SettledAmount ?? 0m) + paidAmount);
        job.SettledDate = paidDate;
        job.IsSettled = job.SettledAmount >= due;

        var excess = RoundingPolicy.Money(Math.Max(0m, job.SettledAmount.Value - due));
        if (excess > 0m)
        {
            var customer = await _db.Customers.FirstOrDefaultAsync(c => c.Id == job.CustomerId, cancellationToken);
            if (customer is not null)
                customer.CreditBalance = RoundingPolicy.Money(customer.CreditBalance + excess);
        }

        await _db.SaveChangesAsync(cancellationToken);
        return Result.Success(due);
    }

    /// <summary>The five printing indicators shown at the top of the printing screen.</summary>
    public async Task<PrintingKpis> KpisAsync(CancellationToken cancellationToken = default)
    {
        var running = await _db.PrintingJobs.CountAsync(j => !j.IsDeleted &&
            (j.Status == PrintingJobStatus.Printing || j.Status == PrintingJobStatus.Dryer
             || j.Status == PrintingJobStatus.Quality), cancellationToken);

        var inPrep = await _db.PrintingJobs.CountAsync(j => !j.IsDeleted && j.Status == PrintingJobStatus.Prep,
            cancellationToken);

        var printed = await _db.PrintingJobs.Where(j => !j.IsDeleted).SumAsync(j => j.QtyPrinted, cancellationToken);
        var waste = await _db.PrintingJobs.Where(j => !j.IsDeleted).SumAsync(j => j.DefectQty, cancellationToken);
        var collected = await _db.PrintingJobs.Where(j => !j.IsDeleted).SumAsync(j => j.SettledAmount ?? 0m,
            cancellationToken);

        return new PrintingKpis(running, inPrep, printed, waste, RoundingPolicy.Money(collected));
    }

    public async Task<Result> LogStageAsync(int jobId, string stage, DateOnly workDate, int qtyIn, int qtyOut,
        int qtyDefect, int? employeeId, int minutesWorked, decimal pieceRate,
        CancellationToken cancellationToken = default)
    {
        var job = await _db.PrintingJobs.FirstOrDefaultAsync(j => j.Id == jobId, cancellationToken);
        if (job is null) return Result.Failure(new Error("printing.job", "أمر الطباعة غير موجود"));
        if (qtyOut > qtyIn) return Result.Failure(new Error("printing.qty", "الكمية الخارجية أكبر من الداخلة"));

        var wage = WageCalculator.PieceWage(qtyOut, qtyDefect, pieceRate, deductDefects: false);
        _db.PrintingStageLogs.Add(new PrintingStageLog
        {
            JobId = jobId, Stage = stage, WorkDate = workDate, QtyIn = qtyIn, QtyOut = qtyOut,
            QtyDefect = qtyDefect, EmployeeId = employeeId, MinutesWorked = minutesWorked,
            PieceRate = pieceRate, Wage = wage, CreatedAt = _clock.UtcNow
        });

        if (qtyOut > job.QtyPrinted) job.QtyPrinted = qtyOut;
        job.DefectQty += qtyDefect;

        if (job.Status == PrintingJobStatus.Prep) job.Status = PrintingJobStatus.Printing;

        await _db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    /// <summary>نوع التشغيل ومفتاح المكن والهالك على أمر الطباعة — الاختيار على كل أمر.</summary>
    public async Task<Result> SetOperationModeAsync(int jobId, OperationMode mode, bool machineOwned,
        decimal wastePercent, decimal machineDepreciationPerUnit, decimal machineOutsourcePerUnit,
        decimal customerGoodsPerUnit, CancellationToken cancellationToken = default)
    {
        if (wastePercent < 0m || wastePercent > 100m)
            return Result.Failure(new Error("printing.waste", "نسبة الهالك لازم تكون بين صفر و١٠٠"));

        var job = await _db.PrintingJobs.FirstOrDefaultAsync(j => j.Id == jobId, cancellationToken);
        if (job is null) return Result.Failure(new Error("printing.job", "أمر الطباعة غير موجود"));
        if (job.Status == PrintingJobStatus.Cancelled)
            return Result.Failure(new Error("printing.closed", "الأمر ملغي — مينفعش يتعدل"));

        var before = $"{job.Mode};owned={job.MachineOwned};waste={job.WastePercent}";
        job.Mode = mode;
        job.MachineOwned = machineOwned;
        job.WastePercent = RoundingPolicy.Percent(wastePercent);
        job.MachineDepreciationPerUnit = RoundingPolicy.Money(machineDepreciationPerUnit);
        job.MachineOutsourcePerUnit = RoundingPolicy.Money(machineOutsourcePerUnit);
        job.CustomerGoodsPerUnit = RoundingPolicy.Money(customerGoodsPerUnit);
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync("printing.operationMode", nameof(PrintingJob), jobId.ToString(),
            oldValueJson: before,
            newValueJson: $"{job.Mode};owned={job.MachineOwned};waste={job.WastePercent}",
            cancellationToken: cancellationToken);
        return Result.Success();
    }
}
