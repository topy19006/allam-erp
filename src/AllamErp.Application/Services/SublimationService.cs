using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>طلب إنشاء أمر سبليميشن — بيتعمل من جوه القسم، والقسم ثابت في الخدمة.</summary>
public sealed record SublimationOrderRequest(
    int CustomerId,
    decimal FabricMetres,
    decimal RollWidthCm,
    decimal SalePricePerMetre,
    DateOnly OrderDate,
    DateOnly DueDate,
    string? DesignName = null,
    OperationMode? Mode = null,
    bool? MachineOwned = null,
    decimal? WastePercent = null,
    // ملكية القماش بتتحسب من Mode (لحسابي = بتاعنا، للغير = بتاع العميل) — مش حقل من الواجهة.
    decimal FabricPricePerMetre = 0m,
    int? FabricItemId = null,
    int? CustomerCustodyId = null,
    int? ProductionOrderId = null,
    decimal PressTemperatureC = 0m,
    int PressSeconds = 0,
    decimal PressPressure = 0m,
    string? PressProfile = null,
    string? Notes = null);

/// <summary>مدخلات ورقة التكلفة زي ما بتتكتب على الشاشة.</summary>
public sealed record SublimationCostRequest(
    decimal PaperPricePerSqm,
    decimal PaperWidthCm,
    decimal InkMlPerSqm,
    decimal InkPricePerLitre,
    decimal ProtectivePaperPricePerSqm,
    decimal ElectricityCostPerMetre,
    decimal LabourCostPerMetre,
    decimal CuttingPrepCostPerMetre,
    decimal MaintenanceCostPerMetre,
    decimal RentCostPerMetre,
    decimal DepreciationCostPerMetre,
    decimal OutsourceCostPerMetre);

public sealed record SublimationCostLineRow(string Key, string Label, string Bucket, decimal PerMetre,
    decimal Total, string Basis, bool IsExcluded);

public sealed record SublimationStageRow(int Id, string Stage, string StageLabel, DateOnly WorkDate,
    decimal MetresIn, decimal MetresOut, decimal MetresDefect, decimal Cost);

/// <summary>صف أمر في لوحة القسم أو في قائمة الأوامر.</summary>
public sealed record SublimationOrderRow(int Id, string OrderNumber, string CustomerName, string DesignName,
    decimal FabricMetres, decimal RollWidthCm, bool FabricIsCustomerOwned, string Status, string StatusLabel,
    string ModeLabel, decimal CostPerMetre, decimal SalePricePerMetre, decimal Profit, decimal? MarginPct)
{
    /// <summary>عرض الرول كنص جاهز للعرض.</summary>
    public string RollWidthLabel => $"{(RollWidthCm).ToString("N0", CultureInfo.InvariantCulture)} سم";

    public string FabricLabel => FabricIsCustomerOwned ? "قماش العميل" : "قماش بتاعنا";
}

/// <summary>لوحة القسم: عدّاد كل مرحلة، الأمتار الشغالة، والإيراد والربح.</summary>
public sealed record SublimationBoard(
    IReadOnlyList<SublimationOrderRow> Running,
    IReadOnlyList<SublimationOrderRow> Recent,
    int InDesign,
    int InPrinting,
    int InPressing,
    int InFinishing,
    decimal MetresRunning,
    decimal Revenue,
    decimal Profit);

public sealed record SublimationOrderDetail(
    int Id, string OrderNumber, int CustomerId, string CustomerName, string? DesignName,
    decimal FabricMetres, decimal RollWidthCm, bool FabricIsCustomerOwned, decimal FabricPricePerMetre,
    OperationMode Mode, bool MachineOwned, decimal WastePercent, decimal SalePricePerMetre,
    string Status, string StatusLabel, DateOnly OrderDate, DateOnly DueDate,
    decimal PressTemperatureC, int PressSeconds, decimal PressPressure, string? PressProfile,
    decimal MaterialsCost, decimal LabourCost, decimal ExpensesCost, decimal WasteCost, decimal FabricCost,
    decimal TotalCost, decimal CostPerMetre, decimal Revenue, decimal Profit, decimal? MarginPct,
    decimal CostIfFabricOwned, decimal FabricOwnedDelta,
    IReadOnlyList<SublimationCostLineRow> Lines,
    IReadOnlyList<SublimationStageRow> Stages,
    SublimationCostRequest CostInputs)
{
    /// <summary>القماش بتاع العميل: السطر مستبعد من التكلفة والفاتورة.</summary>
    public bool FabricExcluded => FabricIsCustomerOwned;
}

public sealed record SublimationRollRow(int Id, string RollNumber, decimal WidthCm, decimal MetresAvailable,
    decimal GramsPerSqm, string Status, string StatusLabel, decimal PricePerMetre)
{
    public string WidthLabel => $"{(WidthCm).ToString("N0", CultureInfo.InvariantCulture)} سم";
}

public sealed record SublimationCustodyRow(int Id, int CustomerId, string CustomerName, string FabricDesc, decimal RollWidthCm,
    decimal MetresIn, decimal MetresOut, decimal Balance)
{
    public string WidthLabel => $"{(RollWidthCm).ToString("N0", CultureInfo.InvariantCulture)} سم";
}

/// <summary>
/// قسم السبليميشن: الوحدة متر طول قماش + عرض رول بالسنتيمتر. الأمر بيتعمل من جوه القسم،
/// وملكية القماش بتحدد إذا كان سطر القماش بيتحسب في التكلفة والفاتورة ولا مستبعد بصفر.
/// </summary>
public sealed class SublimationService
{
    private readonly IAppDbContext _db;
    private readonly IDocumentSequenceService _numbers;
    private readonly IAuditWriter _audit;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;
    private readonly CustomerCustodyService _custody;
    private readonly InventoryService _inventory;

    public SublimationService(IAppDbContext db, IDocumentSequenceService numbers, IAuditWriter audit,
        ICurrentUser currentUser, IClock clock, CustomerCustodyService custody, InventoryService inventory)
    {
        _db = db;
        _numbers = numbers;
        _audit = audit;
        _currentUser = currentUser;
        _clock = clock;
        _custody = custody;
        _inventory = inventory;
    }

    /// <summary>مخزن قسم السبليميشن جوه المخزن المركزي — الأمانة والرولات بتتحفظ فيه.</summary>
    public async Task<int?> DepartmentWarehouseIdAsync(CancellationToken cancellationToken = default) =>
        await _db.Warehouses.AsNoTracking()
            .Where(w => !w.IsDeleted && w.Kind == WarehouseKinds.Sub)
            .Select(w => (int?)w.Id)
            .FirstOrDefaultAsync(cancellationToken);

    /// <summary>إنشاء أمر من جوه قسم السبليميشن — القسم والافتراضيات بتتحدد هنا مش في قائمة منسدلة.</summary>
    public async Task<Result<SublimationOrder>> CreateAsync(SublimationOrderRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request.FabricMetres <= 0m)
            return Result.Failure<SublimationOrder>(new Error("sub.metres", "طول القماش بالمتر لازم يكون أكبر من صفر"));
        if (request.RollWidthCm <= 0m)
            return Result.Failure<SublimationOrder>(new Error("sub.width", "عرض الرول بالسنتيمتر لازم يكون أكبر من صفر"));
        if (request.DueDate < request.OrderDate)
            return Result.Failure<SublimationOrder>(new Error("sub.dates", "تاريخ التسليم قبل تاريخ الأمر"));
        if (request.WastePercent is < 0m or > 100m)
            return Result.Failure<SublimationOrder>(new Error("sub.waste", "نسبة الهالك لازم تكون بين 0 و100٪"));
        if (request.SalePricePerMetre < 0m || request.FabricPricePerMetre < 0m)
            return Result.Failure<SublimationOrder>(new Error("sub.price", "السعر مالهوش قيمة سالبة"));

        var customer = await _db.Customers.FirstOrDefaultAsync(c => c.Id == request.CustomerId && !c.IsDeleted,
            cancellationToken);
        if (customer is null)
            return Result.Failure<SublimationOrder>(new Error("sub.customer", "العميل غير موجود"));

        // [7] نوع التشغيل هو اللي بيحدد مين مالك القماش — مفيش حقل تاني يقدر يعارضه.
        var mode = request.Mode ?? OperationModes.DefaultFor(Departments.Sub);
        var fabricIsCustomerOwned = !OperationModes.MaterialsInCost(mode);

        // القماش بتاع العميل لازم يكون له رصيد في الأمانة قبل ما الأمر يتعمل —
        // وإلا الأمر بيتسجل والقماش مابيتخصمش (سجل بلا رصيد).
        if (request.CustomerCustodyId is int custodyId)
        {
            var custody = await _db.CustomerCustodies.FirstOrDefaultAsync(c => c.Id == custodyId && !c.IsDeleted,
                cancellationToken);
            if (custody is null)
                return Result.Failure<SublimationOrder>(new Error("sub.custody", "أمانة القماش غير موجودة"));
            if (custody.CustomerId != request.CustomerId)
                return Result.Failure<SublimationOrder>(new Error("sub.custody.customer",
                    "الأمانة دي لعميل تاني — اختار أمانة نفس العميل"));
            if (fabricIsCustomerOwned && custody.Balance < request.FabricMetres)
                return Result.Failure<SublimationOrder>(new Error("sub.custody.balance",
                    $"رصيد الأمانة {(custody.Balance).ToString("N2", CultureInfo.InvariantCulture)} متر والمطلوب {(request.FabricMetres).ToString("N2", CultureInfo.InvariantCulture)} متر"));
        }

        var number = await _numbers.NextAsync(DocumentNumber.SublimationOrder, request.OrderDate.Year, cancellationToken);
        var order = new SublimationOrder
        {
            OrderNumber = number,
            Department = Departments.Sub,
            Mode = mode,
            MachineOwned = request.MachineOwned ?? true,
            WastePercent = request.WastePercent ?? 0m,
            CustomerId = request.CustomerId,
            DesignName = request.DesignName,
            FabricMetres = RoundingPolicy.Quantity(request.FabricMetres),
            RollWidthCm = request.RollWidthCm,
            FabricIsCustomerOwned = fabricIsCustomerOwned,
            FabricPricePerMetre = request.FabricPricePerMetre,
            FabricItemId = request.FabricItemId,
            CustomerCustodyId = request.CustomerCustodyId,
            ProductionOrderId = request.ProductionOrderId,
            SalePricePerMetre = request.SalePricePerMetre,
            // الإيراد بيتكتب مع الأمر نفسه: السعر × الأمتار معروف لحظة الإنشاء، ومكانه هنا مش على
            // ورقة التكلفة. قبل كده كان بيتحفظ في SaveCostAsync بس، فأي أمر ما اتفتحش عليه ورقة
            // تكلفة كان إيراده صفر في لوحة القسم وفي تقرير أرباح الأقسام.
            // الربح والهامش بيفضلوا صفر لحد ما التكلفة تتسجل — صفر يعني «التكلفة مش معروفة»،
            // مش هامش ١٠٠٪.
            Revenue = RoundingPolicy.Money(RoundingPolicy.Quantity(request.FabricMetres) * request.SalePricePerMetre),
            PressTemperatureC = request.PressTemperatureC,
            PressSeconds = request.PressSeconds,
            PressPressure = request.PressPressure,
            PressProfile = request.PressProfile,
            Notes = request.Notes,
            Status = SublimationStatus.Draft,
            OrderDate = request.OrderDate,
            DueDate = request.DueDate,
            CreatedAt = _clock.UtcNow,
            CreatedByUserId = _currentUser.UserId
        };

        _db.SublimationOrders.Add(order);
        await _db.SaveChangesAsync(cancellationToken);

        // القماش بتاع العميل بيتخصم من أمانته لو الأمر مربوط بأمانة — ولو الصرف فشل الأمر بيتشال
        // عشان مايفضلش أمر بقماش مش متخصوم من رصيد العميل.
        if (order.CustomerCustodyId is int custodyIdToTake && order.FabricIsCustomerOwned)
        {
            var taken = await TakeCustodyAsync(custodyIdToTake, order.FabricMetres, order.ProductionOrderId,
                cancellationToken);
            if (taken.IsFailure)
            {
                order.IsDeleted = true;
                await _db.SaveChangesAsync(cancellationToken);
                return Result.Failure<SublimationOrder>(taken.Error);
            }
        }

        await _audit.WriteAsync("sublimation.create", nameof(SublimationOrder), order.Id.ToString(),
            newValueJson: $"metres={order.FabricMetres};width={order.RollWidthCm};customerOwned={order.FabricIsCustomerOwned}",
            cancellationToken: cancellationToken);

        return Result.Success(order);
    }

    /// <summary>
    /// ورقة التكلفة: كل بند بإدخال، والمحرك بيحسب التكلفة والربح ويحفظهم على الأمر مع البنود.
    /// </summary>
    public async Task<Result<SublimationCostResult>> SaveCostAsync(int orderId, SublimationCostRequest request,
        CancellationToken cancellationToken = default)
    {
        var order = await _db.SublimationOrders.Include(o => o.CostLines)
            .FirstOrDefaultAsync(o => o.Id == orderId && !o.IsDeleted, cancellationToken);
        if (order is null)
            return Result.Failure<SublimationCostResult>(new Error("sub.order", "أمر السبليميشن غير موجود"));

        // [7] ملكية القماش من نوع التشغيل مش من حالة قديمة محفوظة على الأمر.
        order.FabricIsCustomerOwned = !OperationModes.MaterialsInCost(order.Mode);

        var before = new
        {
            Materials = order.MaterialsCost,
            Labour = order.LabourCost,
            Expenses = order.ExpensesCost,
            Waste = order.WasteCost,
            Total = order.TotalCost,
            CostPerMetre = order.CostPerMetre,
            Sale = order.SalePricePerMetre
        };

        SublimationCostResult result;
        try
        {
            result = SublimationCosting.Calculate(new SublimationCostInput(
                order.FabricMetres, order.RollWidthCm, order.WastePercent, order.FabricIsCustomerOwned,
                order.FabricPricePerMetre, request.PaperPricePerSqm, request.PaperWidthCm, request.InkMlPerSqm,
                request.InkPricePerLitre, request.ProtectivePaperPricePerSqm, request.ElectricityCostPerMetre,
                request.LabourCostPerMetre, request.CuttingPrepCostPerMetre, request.MaintenanceCostPerMetre,
                request.RentCostPerMetre, order.MachineOwned, request.DepreciationCostPerMetre,
                request.OutsourceCostPerMetre, order.SalePricePerMetre));
        }
        catch (DomainException ex)
        {
            return Result.Failure<SublimationCostResult>(new Error("sub.cost", ex.Message));
        }

        foreach (var line in order.CostLines.ToList())
            _db.SublimationCostLines.Remove(line);

        foreach (var line in result.Lines)
        {
            order.CostLines.Add(new SublimationCostLine
            {
                OrderId = order.Id,
                LineKey = line.Key,
                Label = line.Label,
                Bucket = line.Bucket,
                PerMetre = line.PerMetre,
                Total = line.Total,
                Basis = line.Basis,
                IsExcluded = line.IsExcluded
            });
        }

        order.PaperPricePerSqm = request.PaperPricePerSqm;
        order.PaperWidthCm = request.PaperWidthCm;
        order.InkMlPerSqm = request.InkMlPerSqm;
        order.InkPricePerLitre = request.InkPricePerLitre;
        order.ProtectivePaperPricePerSqm = request.ProtectivePaperPricePerSqm;
        order.ElectricityCostPerMetre = request.ElectricityCostPerMetre;
        order.LabourCostPerMetre = request.LabourCostPerMetre;
        order.CuttingPrepCostPerMetre = request.CuttingPrepCostPerMetre;
        order.MaintenanceCostPerMetre = request.MaintenanceCostPerMetre;
        order.RentCostPerMetre = request.RentCostPerMetre;
        order.DepreciationCostPerMetre = request.DepreciationCostPerMetre;
        order.OutsourceCostPerMetre = request.OutsourceCostPerMetre;

        order.MaterialsCost = result.MaterialsCost;
        order.LabourCost = result.LabourCost;
        order.ExpensesCost = result.ExpensesCost;
        order.WasteCost = result.WasteCost;
        order.FabricCost = result.FabricCost;
        order.TotalCost = result.TotalCost;
        order.CostPerMetre = result.CostPerMetre;
        order.Revenue = result.Revenue;
        order.Profit = result.Profit;
        // العمود المخزّن decimal ومابيشيلش «مش معروف» — بنكتبه بس لما النسبة تكون معروفة.
        // الكتابة القديمة كانت بتحط ١٠٠٪ لما التكلفة مش مسجّلة. القراء بيستخدموا MarginMath.
        if (result.MarginPct is { } margin) order.MarginPct = margin;
        order.CostIfFabricOwned = result.CostIfFabricOwned;

        if (order.Status == SublimationStatus.Draft) order.Status = SublimationStatus.Design;

        await _db.SaveChangesAsync(cancellationToken);

        // [10] تعديل ورقة التكلفة بيغيّر ربح الأمر — بيتسجل قبل/بعد زي أي حركة مالية.
        await _audit.WriteAsync("sublimation.cost", nameof(SublimationOrder), order.Id.ToString(),
            oldValueJson: $"total={before.Total};materials={before.Materials};labour={before.Labour};"
                          + $"expenses={before.Expenses};waste={before.Waste};perMetre={before.CostPerMetre}",
            newValueJson: $"total={order.TotalCost};materials={order.MaterialsCost};labour={order.LabourCost};"
                          + $"expenses={order.ExpensesCost};waste={order.WasteCost};perMetre={order.CostPerMetre}",
            cancellationToken: cancellationToken);

        return Result.Success(result);
    }

    /// <summary>نقل الأمر للمرحلة اللي بعدها وتسجيل المتر الخارج والهالك.</summary>
    public async Task<Result> MoveStageAsync(int orderId, string? stage, decimal metresOut, decimal metresDefect,
        int? employeeId, decimal minutesWorked, decimal cost, CancellationToken cancellationToken = default)
    {
        var order = await _db.SublimationOrders.FirstOrDefaultAsync(o => o.Id == orderId && !o.IsDeleted,
            cancellationToken);
        if (order is null) return Result.Failure(new Error("sub.order", "أمر السبليميشن غير موجود"));
        if (metresOut < 0m || metresDefect < 0m)
            return Result.Failure(new Error("sub.metres", "الأمتار مالهاش قيمة سالبة"));

        if (metresOut > order.FabricMetres)
            return Result.Failure(new Error("sub.metres",
                $"المتر الخارج ({(metresOut).ToString("N2", CultureInfo.InvariantCulture)}) أكبر من طول القماش في الأمر ({(order.FabricMetres).ToString("N2", CultureInfo.InvariantCulture)})"));

        if (order.Status is SublimationStatus.Completed or SublimationStatus.Cancelled)
            return Result.Failure(new Error("sub.stage.closed", "الأمر مقفول — مينفعش يتحرك لمرحلة تانية"));

        var target = string.IsNullOrWhiteSpace(stage) ? SublimationStatus.Next(order.Status) : stage!;
        if (!SublimationStatus.Stages.Contains(target) && target != SublimationStatus.Completed
            && target != SublimationStatus.Cancelled)
            return Result.Failure(new Error("sub.stage", "مرحلة غير معروفة"));

        // ممنوع الرجوع لمرحلة سابقة أو إعادة تسجيل نفس المرحلة — السجل بيمشي للأمام بس.
        var currentIndex = Array.IndexOf(SublimationStatus.Stages, order.Status);
        var targetIndex = Array.IndexOf(SublimationStatus.Stages, target);
        if (currentIndex >= 0 && targetIndex >= 0 && targetIndex <= currentIndex)
            return Result.Failure(new Error("sub.stage.back",
                $"الأمر في «{SublimationStatus.Label(order.Status)}» — مينفعش يرجع أو يتكرر لنفس المرحلة"));

        _db.SublimationStageLogs.Add(new SublimationStageLog
        {
            OrderId = order.Id,
            Stage = target,
            WorkDate = _clock.Today,
            MetresIn = order.FabricMetres,
            MetresOut = RoundingPolicy.Quantity(metresOut),
            MetresDefect = RoundingPolicy.Quantity(metresDefect),
            EmployeeId = employeeId,
            MinutesWorked = minutesWorked,
            Cost = RoundingPolicy.Money(cost),
            CreatedAt = _clock.UtcNow
        });

        order.Status = target;
        if (target == SublimationStatus.Completed) order.CompletedAt = _clock.UtcNow;

        await _db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    /// <summary>
    /// لوحة القسم بفترة: كل الأرقام (المؤشرات والإيراد والربح) على أوامر الفترة بس،
    /// و«أوامر خلصت» باستعلامها الخاص — مش آخر ٣٠٠ أمر لكل حاجة.
    /// </summary>
    public async Task<SublimationBoard> LoadBoardAsync(DateOnly? fromDate = null, DateOnly? toDate = null,
        CancellationToken cancellationToken = default)
    {
        var from = fromDate ?? DateOnly.MinValue;
        var to = toDate ?? DateOnly.MaxValue;

        var orders = await _db.SublimationOrders.AsNoTracking()
            .Where(o => !o.IsDeleted && o.OrderDate >= from && o.OrderDate <= to)
            .OrderByDescending(o => o.Id)
            .Select(o => new
            {
                o.Id, o.OrderNumber, o.CustomerId, o.DesignName, o.FabricMetres, o.RollWidthCm,
                o.FabricIsCustomerOwned, o.Status, o.Mode, o.CostPerMetre, o.SalePricePerMetre,
                o.Profit, o.Revenue, o.TotalCost
            })
            .ToListAsync(cancellationToken);

        var customerIds = orders.Select(o => o.CustomerId).Distinct().ToList();
        var customers = await _db.Customers.AsNoTracking().Where(c => customerIds.Contains(c.Id))
            .Select(c => new { c.Id, c.Name }).ToListAsync(cancellationToken);

        var rows = orders.Select(o => new SublimationOrderRow(
            o.Id, o.OrderNumber,
            customers.FirstOrDefault(c => c.Id == o.CustomerId)?.Name ?? "—",
            o.DesignName ?? "—", o.FabricMetres, o.RollWidthCm, o.FabricIsCustomerOwned, o.Status,
            SublimationStatus.Label(o.Status), OperationModes.TitleAr(o.Mode),
            o.CostPerMetre, o.SalePricePerMetre, o.Profit,
            MarginMath.MarginPct(o.Revenue, o.TotalCost, costRecorded: o.TotalCost > 0m))).ToList();

        var running = rows.Where(r => SublimationStatus.Stages.Contains(r.Status)).ToList();

        // [9] أوامر خلصت باستعلامها الخاص — مابتعتمدش على اللي اتحمّل في اللوحة.
        var recent = await ListByStatusAsync(new[] { SublimationStatus.Completed, SublimationStatus.Cancelled },
            take: 50, cancellationToken);

        var active = orders.Where(o => SublimationStatus.Stages.Contains(o.Status)).ToList();

        // المؤشرات المالية على الأوامر غير الملغية بس — نفس منطق SublimationLedgerSource بالحرف.
        // قبل كده اللوحة كانت بتجمع الملغية وتقرير أرباح الأقسام بيستثنيها، فنفس إيراد الفترة
        // كان بيظهر برقمين مختلفين.
        var counted = orders.Where(o => o.Status != SublimationStatus.Cancelled).ToList();
        return new SublimationBoard(
            running,
            recent,
            rows.Count(r => r.Status == SublimationStatus.Design),
            rows.Count(r => r.Status == SublimationStatus.Printing),
            rows.Count(r => r.Status == SublimationStatus.Pressing),
            rows.Count(r => r.Status == SublimationStatus.Finishing),
            RoundingPolicy.Quantity(active.Sum(o => o.FabricMetres)),
            RoundingPolicy.Money(counted.Sum(o => o.Revenue)),
            RoundingPolicy.Money(counted.Sum(o => o.Profit)));
    }

    public async Task<SublimationOrderDetail?> LoadAsync(int orderId, CancellationToken cancellationToken = default)
    {
        var order = await _db.SublimationOrders.AsNoTracking()
            .Include(o => o.CostLines)
            .Include(o => o.StageLogs)
            .FirstOrDefaultAsync(o => o.Id == orderId && !o.IsDeleted, cancellationToken);
        if (order is null) return null;

        var customer = await _db.Customers.AsNoTracking().Where(c => c.Id == order.CustomerId)
            .Select(c => c.Name).FirstOrDefaultAsync(cancellationToken);

        var lines = order.CostLines
            .OrderBy(l => l.Bucket).ThenBy(l => l.LineKey)
            .Select(l => new SublimationCostLineRow(l.LineKey, l.Label, l.Bucket.ToString(), l.PerMetre, l.Total,
                l.Basis ?? string.Empty, l.IsExcluded))
            .ToList();

        var stages = order.StageLogs.OrderBy(l => l.Id)
            .Select(l => new SublimationStageRow(l.Id, l.Stage, SublimationStatus.Label(l.Stage), l.WorkDate,
                l.MetresIn, l.MetresOut, l.MetresDefect, l.Cost))
            .ToList();

        return new SublimationOrderDetail(
            order.Id, order.OrderNumber, order.CustomerId, customer ?? "—", order.DesignName,
            order.FabricMetres, order.RollWidthCm, order.FabricIsCustomerOwned, order.FabricPricePerMetre,
            order.Mode, order.MachineOwned, order.WastePercent, order.SalePricePerMetre,
            order.Status, SublimationStatus.Label(order.Status), order.OrderDate, order.DueDate,
            order.PressTemperatureC, order.PressSeconds, order.PressPressure, order.PressProfile,
            order.MaterialsCost, order.LabourCost, order.ExpensesCost, order.WasteCost, order.FabricCost,
            order.TotalCost, order.CostPerMetre, order.Revenue, order.Profit,
            MarginMath.MarginPct(order.Revenue, order.TotalCost, costRecorded: order.TotalCost > 0m),
            order.CostIfFabricOwned, RoundingPolicy.Money(order.CostIfFabricOwned - order.TotalCost),
            lines, stages,
            new SublimationCostRequest(order.PaperPricePerSqm, order.PaperWidthCm, order.InkMlPerSqm,
                order.InkPricePerLitre, order.ProtectivePaperPricePerSqm, order.ElectricityCostPerMetre,
                order.LabourCostPerMetre, order.CuttingPrepCostPerMetre, order.MaintenanceCostPerMetre,
                order.RentCostPerMetre, order.DepreciationCostPerMetre, order.OutsourceCostPerMetre));
    }

    /// <summary>أوامر قسم السبليميشن بحسب الحالة — استعلام مستقل، مش اشتقاق من اللوحة.</summary>
    public async Task<IReadOnlyList<SublimationOrderRow>> ListAsync(string? status,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(status) || status == "all")
            return await ListByStatusAsync(null, take: 200, cancellationToken);

        return await ListByStatusAsync(new[] { status }, take: 200, cancellationToken);
    }

    private async Task<IReadOnlyList<SublimationOrderRow>> ListByStatusAsync(IReadOnlyCollection<string>? statuses,
        int take, CancellationToken cancellationToken)
    {
        var query = _db.SublimationOrders.AsNoTracking().Where(o => !o.IsDeleted);
        if (statuses is { Count: > 0 }) query = query.Where(o => statuses.Contains(o.Status));

        var orders = await query
            .OrderByDescending(o => o.OrderDate).ThenByDescending(o => o.Id)
            .Take(take)
            .Select(o => new
            {
                o.Id, o.OrderNumber, o.CustomerId, o.DesignName, o.FabricMetres, o.RollWidthCm,
                o.FabricIsCustomerOwned, o.Status, o.Mode, o.CostPerMetre, o.SalePricePerMetre,
                o.Profit, o.MarginPct
            })
            .ToListAsync(cancellationToken);

        if (orders.Count == 0) return Array.Empty<SublimationOrderRow>();

        var customerIds = orders.Select(o => o.CustomerId).Distinct().ToList();
        var customers = await _db.Customers.AsNoTracking().Where(c => customerIds.Contains(c.Id))
            .Select(c => new { c.Id, c.Name }).ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);

        return orders.Select(o => new SublimationOrderRow(
            o.Id, o.OrderNumber, customers.TryGetValue(o.CustomerId, out var name) ? name : "—",
            o.DesignName ?? "—", o.FabricMetres, o.RollWidthCm, o.FabricIsCustomerOwned, o.Status,
            SublimationStatus.Label(o.Status), OperationModes.TitleAr(o.Mode),
            o.CostPerMetre, o.SalePricePerMetre, o.Profit, o.MarginPct)).ToList();
    }

    // ── مخزن الرولات ───────────────────────────────────────────────────────

    public async Task<IReadOnlyList<SublimationRollRow>> ListRollsAsync(CancellationToken cancellationToken = default)
    {
        var rolls = await _db.SublimationRolls.AsNoTracking().Where(r => !r.IsDeleted)
            .OrderBy(r => r.RollNumber).ToListAsync(cancellationToken);
        return rolls.Select(r => new SublimationRollRow(r.Id, r.RollNumber, r.WidthCm, r.MetresAvailable,
            r.GramsPerSqm, r.Status, SublimationRollStatus.Label(r.Status), r.PricePerMetre)).ToList();
    }

    public async Task<Result<SublimationRoll>> SaveRollAsync(int? id, string rollNumber, decimal widthCm,
        decimal metresAvailable, decimal gramsPerSqm, decimal pricePerMetre, string? status,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(rollNumber))
            return Result.Failure<SublimationRoll>(new Error("sub.roll.number", "رقم الرول مطلوب"));
        if (widthCm <= 0m || metresAvailable < 0m)
            return Result.Failure<SublimationRoll>(new Error("sub.roll.values", "العرض لازم يكون أكبر من صفر والمتر مش سالب"));
        if (gramsPerSqm < 0m || pricePerMetre < 0m)
            return Result.Failure<SublimationRoll>(new Error("sub.roll.values", "الجرام وسعر المتر مالهومش قيمة سالبة"));
        if (!string.IsNullOrWhiteSpace(status) && !SublimationRollStatus.All.Contains(status))
            return Result.Failure<SublimationRoll>(new Error("sub.roll.status", "حالة الرول غير معروفة"));

        SublimationRoll? roll = null;
        if (id is int rollId)
        {
            roll = await _db.SublimationRolls.FirstOrDefaultAsync(r => r.Id == rollId && !r.IsDeleted, cancellationToken);
            // تعديل رول مش موجود مايتحولش لإنشاء رول جديد بنفس البيانات.
            if (roll is null)
                return Result.Failure<SublimationRoll>(new Error("sub.roll.missing", "الرول المطلوب تعديله مش موجود"));
        }

        if (roll is null)
        {
            roll = new SublimationRoll { CreatedAt = _clock.UtcNow };
            _db.SublimationRolls.Add(roll);
        }

        roll.RollNumber = rollNumber.Trim();
        roll.WidthCm = widthCm;
        roll.MetresAvailable = RoundingPolicy.Quantity(metresAvailable);
        roll.GramsPerSqm = gramsPerSqm;
        roll.PricePerMetre = pricePerMetre;
        roll.Status = string.IsNullOrWhiteSpace(status) ? SublimationRollStatus.Available : status!;

        await _db.SaveChangesAsync(cancellationToken);
        return Result.Success(roll);
    }

    /// <summary>
    /// صرف متر من رول على أمر — لازم يعدي على سند صرف مخزني عشان المخزن يتحرك.
    /// الرول اللي مش مربوط بصنف بيترفض بدل ما ينقص رصيده من غير أي حركة مخزن.
    /// </summary>
    public async Task<Result> ConsumeRollAsync(int rollId, decimal metres, int orderId,
        CancellationToken cancellationToken = default)
    {
        if (metres <= 0m) return Result.Failure(new Error("sub.roll.metres", "المتر المسحوب لازم يكون أكبر من صفر"));
        if (orderId <= 0) return Result.Failure(new Error("sub.roll.order", "اختار الأمر اللي هيتصرف عليه الرول"));
        var roll = await _db.SublimationRolls.AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == rollId && !r.IsDeleted, cancellationToken);
        if (roll is null) return Result.Failure(new Error("sub.roll", "الرول غير موجود"));
        if (roll.ItemId is null)
            return Result.Failure(new Error("sub.roll.item",
                "الرول مش مربوط بصنف في المخزن — اربطه بصنف عشان الصرف يطلع بسند وحركة مخزن"));

        return await IssueRollToOrderAsync(rollId, orderId, metres, cancellationToken);
    }

    // ── أمانة قماش العملاء ─────────────────────────────────────────────────

    public async Task<IReadOnlyList<SublimationCustodyRow>> ListCustodyAsync(CancellationToken cancellationToken = default)
    {
        var rows = await _db.CustomerCustodies.AsNoTracking().Where(c => !c.IsDeleted).OrderBy(c => c.CustomerId)
            .ToListAsync(cancellationToken);
        var customerIds = rows.Select(r => r.CustomerId).Distinct().ToList();
        var customers = await _db.Customers.AsNoTracking().Where(c => customerIds.Contains(c.Id))
            .Select(c => new { c.Id, c.Name }).ToListAsync(cancellationToken);

        return rows.Select(r => new SublimationCustodyRow(r.Id, r.CustomerId,
            customers.FirstOrDefault(c => c.Id == r.CustomerId)?.Name ?? "—", r.FabricDesc, r.RollWidthCm,
            r.MetresIn, r.MetresOut, r.Balance)).ToList();
    }

    /// <summary>
    /// استلام أمانة قماش من العميل — بيتسجل في مخزن قسم السبليميشن (مش من غير مخزن)،
    /// وبيطلع له سند استلام زي باقي سندات المخزن.
    /// </summary>
    public async Task<Result<CustomerCustody>> AddCustodyAsync(int customerId, string fabricDesc, decimal rollWidthCm,
        decimal metresIn, int? warehouseId = null, int rollCount = 1, CancellationToken cancellationToken = default)
    {
        if (metresIn <= 0m)
            return Result.Failure<CustomerCustody>(new Error("sub.custody.metres", "المتر الداخل لازم يكون أكبر من صفر"));

        var warehouse = warehouseId ?? await DepartmentWarehouseIdAsync(cancellationToken);
        if (warehouse is null)
            return Result.Failure<CustomerCustody>(new Error("sub.custody.warehouse",
                "مفيش مخزن بنوع «sub» — اعمل مخزن قسم السبليميشن الأول عشان الأمانة تتحفظ فيه"));

        return await _custody.ReceiveAsync(new ReceiveCustodyRequest(customerId, fabricDesc, rollWidthCm,
            rollCount, metresIn, _clock.Today, warehouse, null, "استلام من قسم السبليميشن"), cancellationToken);
    }

    /// <summary>صرف متر من أمانة العميل على أمر — بسند صرف مخزني حقيقي، مش خصم صامت.</summary>
    public async Task<Result> TakeCustodyAsync(int custodyId, decimal metres, int? productionOrderId = null,
        CancellationToken cancellationToken = default)
    {
        if (metres <= 0m) return Result.Failure(new Error("sub.custody.metres", "المتر لازم يكون أكبر من صفر"));

        var issued = await _custody.IssueAsync(
            new IssueCustodyRequest(custodyId, metres, _clock.Today, productionOrderId, "صرف على أمر سبليميشن"),
            cancellationToken);

        return issued.IsFailure ? Result.Failure(issued.Error) : Result.Success();
    }

    /// <summary>
    /// صرف متر من رول المخزن على أمر سبليميشن: الرول بينقص، وبيطلع سند صرف مخزني مرحّل
    /// مربوط بالأمر، والمخزن بيتحرك بالتكلفة المتوسطة.
    /// </summary>
    public async Task<Result> IssueRollToOrderAsync(int rollId, int orderId, decimal metres,
        CancellationToken cancellationToken = default)
    {
        if (metres <= 0m) return Result.Failure(new Error("sub.roll.metres", "المتر المسحوب لازم يكون أكبر من صفر"));

        var roll = await _db.SublimationRolls.FirstOrDefaultAsync(r => r.Id == rollId && !r.IsDeleted, cancellationToken);
        if (roll is null) return Result.Failure(new Error("sub.roll", "الرول غير موجود"));
        if (roll.ItemId is not int itemId)
            return Result.Failure(new Error("sub.roll.item",
                "الرول مش مربوط بصنف في المخزن — اربطه بصنف عشان يطلع سند صرف"));
        if (roll.MetresAvailable < metres)
            return Result.Failure(new Error("sub.roll.balance", $"المتاح في الرول {(roll.MetresAvailable).ToString("N2", CultureInfo.InvariantCulture)} متر بس"));

        var order = await _db.SublimationOrders.FirstOrDefaultAsync(o => o.Id == orderId && !o.IsDeleted, cancellationToken);
        if (order is null) return Result.Failure(new Error("sub.order", "أمر السبليميشن غير موجود"));

        var warehouse = roll.WarehouseId ?? await DepartmentWarehouseIdAsync(cancellationToken);
        if (warehouse is null)
            return Result.Failure(new Error("sub.roll.warehouse", "الرول مش مربوط بمخزن ومفيش مخزن قسم سبليميشن"));

        var issue = await _inventory.IssueAsync(warehouse.Value, _clock.Today, new[] { (itemId, metres) },
            productionOrderId: order.ProductionOrderId,
            sublimationOrderId: order.Id, cancellationToken: cancellationToken);
        if (issue.IsFailure) return Result.Failure(issue.Error);

        roll.MetresAvailable = RoundingPolicy.Quantity(roll.MetresAvailable - metres);
        if (roll.MetresAvailable <= 0m) roll.Status = SublimationRollStatus.Finished;
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync("sublimation.rollIssue", nameof(SublimationRoll), roll.Id.ToString(),
            newValueJson: $"metres={metres};issue={issue.Value.IssueNumber};order={order.OrderNumber}",
            cancellationToken: cancellationToken);

        return Result.Success();
    }
}
