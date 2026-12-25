using AllamErp.Application.Abstractions;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>بيانات إنشاء أمر جديد — الحقول المشتركة بين كل الأقسام، وكل مصدر بياخد اللي يخصه.</summary>
public sealed record DepartmentOrderDraft(
    int CustomerId,
    string? DesignName,
    int Qty,
    decimal PricePerUnit,
    DateOnly DueDate,
    OperationMode Mode,
    bool MachineOwned,
    decimal WastePercent,
    decimal MachineDepreciationPerUnit,
    decimal MachineOutsourcePerUnit,
    decimal CustomerGoodsPerUnit,
    int ColorsCount = 1,
    int ScreensCount = 1,
    decimal RollWidthCm = 0m);

/// <summary>
/// مصدر أوامر قسم واحد: بيقرا أوامر القسم الحقيقية، وبينشئ أمر جواه، وبيعرف شاشته.
/// الشاشة الموحّدة بتختار المصدر من مفتاحها — مفيش أي شرط على القسم جوه الشاشة.
/// </summary>
public interface IDepartmentOrderSource
{
    /// <summary>كود القسم اللي المصدر ده بيخدمه (sewing / silk / dtf / sub).</summary>
    string DepartmentKey { get; }

    /// <summary>مفتاح الشاشة اللي بتفتح الأمر بند بند.</summary>
    string OpenScreenKey { get; }

    /// <summary>الشاشة بتقدر تفتح أمر معيّن بالـid؟ (لو لأ بتفتح النموذج بس).</summary>
    bool CanOpenSpecificOrder { get; }

    Task<IReadOnlyList<DepartmentOrderRow>> ReadAsync(DateOnly fromDate, DateOnly toDate,
        CancellationToken cancellationToken = default);

    Task<Result> CreateAsync(DepartmentOrderDraft draft, CancellationToken cancellationToken = default);
}

/// <summary>
/// أساس مشترك للمصادر: بيحمّل حركات الفترة مرة واحدة (صرف مرحّل · عمالة · هالك) ويوزّعها
/// على الأوامر، عشان كل مصدر يحسب تكلفة أمره بنفس الطريقة.
/// </summary>
public abstract class DepartmentOrderSourceBase : IDepartmentOrderSource
{
    protected readonly IAppDbContext Db;
    protected readonly IClock Clock;

    protected DepartmentOrderSourceBase(IAppDbContext db, IClock clock)
    {
        Db = db;
        Clock = clock;
    }

    public abstract string DepartmentKey { get; }
    public abstract string OpenScreenKey { get; }
    public virtual bool CanOpenSpecificOrder => true;

    public abstract Task<IReadOnlyList<DepartmentOrderRow>> ReadAsync(DateOnly fromDate, DateOnly toDate,
        CancellationToken cancellationToken = default);

    public abstract Task<Result> CreateAsync(DepartmentOrderDraft draft, CancellationToken cancellationToken = default);

    protected async Task<Activity> LoadActivityAsync(DateOnly fromDate, DateOnly toDate,
        CancellationToken cancellationToken)
    {
        var issueLines = await (from issue in Db.MaterialIssues.AsNoTracking()
                                join line in Db.MaterialIssueLines.AsNoTracking() on issue.Id equals line.IssueId
                                where issue.Status == "posted" && issue.IssueDate >= fromDate && issue.IssueDate <= toDate
                                select new { issue.ProductionOrderId, issue.PrintingJobId, line.TotalCost })
            .ToListAsync(cancellationToken);

        var productionLogs = await Db.ProductionLogs.AsNoTracking()
            .Where(l => l.WorkDate >= fromDate && l.WorkDate <= toDate)
            .Select(l => new { l.ProductionOrderId, l.Wage })
            .ToListAsync(cancellationToken);

        var printingLogs = await Db.PrintingStageLogs.AsNoTracking()
            .Where(l => l.WorkDate >= fromDate && l.WorkDate <= toDate)
            .Select(l => new { l.JobId, l.Wage })
            .ToListAsync(cancellationToken);

        var wasteLogs = await Db.WasteLogs.AsNoTracking()
            .Where(w => w.WorkDate >= fromDate && w.WorkDate <= toDate)
            .Select(w => new { w.ProductionOrderId, w.PrintingJobId, w.CostValue })
            .ToListAsync(cancellationToken);

        var deliveries = await Db.DeliveryNotes.AsNoTracking()
            .Where(d => d.DeliveryDate >= fromDate && d.DeliveryDate <= toDate)
            .Select(d => new { d.ProductionOrderId, d.Qty })
            .ToListAsync(cancellationToken);

        return new Activity(
            SumByKey(issueLines, l => l.ProductionOrderId, l => l.TotalCost),
            SumByKey(issueLines, l => l.PrintingJobId, l => l.TotalCost),
            productionLogs.GroupBy(l => l.ProductionOrderId).ToDictionary(g => g.Key, g => g.Sum(x => x.Wage)),
            printingLogs.GroupBy(l => l.JobId).ToDictionary(g => g.Key, g => g.Sum(x => x.Wage)),
            SumByKey(wasteLogs, w => w.ProductionOrderId, w => w.CostValue),
            SumByKey(wasteLogs, w => w.PrintingJobId, w => w.CostValue),
            deliveries.GroupBy(d => d.ProductionOrderId).ToDictionary(g => g.Key, g => g.Sum(x => x.Qty)));
    }

    /// <summary>تجميع مبلغ على مفتاح اختياري (أمر تشغيل / أمر طباعة) — الصفوف بلا مفتاح بتتجاهل.</summary>
    private static Dictionary<int, decimal> SumByKey<T>(IEnumerable<T> rows, Func<T, int?> key,
        Func<T, decimal> value)
    {
        var result = new Dictionary<int, decimal>();
        foreach (var row in rows)
        {
            var id = key(row);
            if (id is null) continue;
            result[id.Value] = (result.TryGetValue(id.Value, out var current) ? current : 0m) + value(row);
        }

        return result;
    }

    protected async Task<Dictionary<int, string>> CustomerNamesAsync(CancellationToken cancellationToken) =>
        await Db.Customers.AsNoTracking().Select(c => new { c.Id, c.Name })
            .ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);

    /// <summary>حركات الفترة مجمّعة لكل أمر/أمر طباعة.</summary>
    protected sealed record Activity(
        IReadOnlyDictionary<int, decimal> MaterialsByOrder,
        IReadOnlyDictionary<int, decimal> MaterialsByJob,
        IReadOnlyDictionary<int, decimal> LabourByOrder,
        IReadOnlyDictionary<int, decimal> LabourByJob,
        IReadOnlyDictionary<int, decimal> WasteByOrder,
        IReadOnlyDictionary<int, decimal> WasteByJob,
        IReadOnlyDictionary<int, int> DeliveredByOrder);
}

/// <summary>مصدر أوامر الخياطة — `ProductionOrder` بقسم الخياطة.</summary>
public sealed class SewingOrderSource : DepartmentOrderSourceBase
{
    private readonly ProductionService _production;

    public SewingOrderSource(IAppDbContext db, IClock clock, ProductionService production) : base(db, clock) =>
        _production = production;

    public override string DepartmentKey => Departments.Sewing;
    public override string OpenScreenKey => "ProductionOrderSheet";

    public override async Task<IReadOnlyList<DepartmentOrderRow>> ReadAsync(DateOnly fromDate, DateOnly toDate,
        CancellationToken cancellationToken = default)
    {
        var activity = await LoadActivityAsync(fromDate, toDate, cancellationToken);
        var customers = await CustomerNamesAsync(cancellationToken);

        var orders = await Db.ProductionOrders.AsNoTracking()
            .Where(o => !o.IsDeleted && o.Status != "cancelled" && o.Department == Departments.Sewing
                        && o.OrderDate >= fromDate && o.OrderDate <= toDate)
            .Select(o => new { o.Id, o.OrderNumber, o.CustomerId, o.Mode, o.Qty, o.SalePrice, o.Status, o.DueDate,
                o.MachineOwned, o.MachineDepreciationPerUnit, o.MachineOutsourcePerUnit, o.WastePercent })
            .ToListAsync(cancellationToken);

        var rows = new List<DepartmentOrderRow>();
        foreach (var order in orders)
        {
            var billedQty = activity.DeliveredByOrder.TryGetValue(order.Id, out var delivered) && delivered > 0
                ? delivered
                : order.Qty;
            var revenue = RoundingPolicy.Money(billedQty * order.SalePrice);
            var materials = RoundingPolicy.Money(activity.MaterialsByOrder.TryGetValue(order.Id, out var m) ? m : 0m);
            var labour = RoundingPolicy.Money(activity.LabourByOrder.TryGetValue(order.Id, out var l) ? l : 0m);
            var waste = RoundingPolicy.Money(activity.WasteByOrder.TryGetValue(order.Id, out var w) ? w : 0m);
            var machineRate = order.MachineOwned ? order.MachineDepreciationPerUnit : order.MachineOutsourcePerUnit;
            var machine = RoundingPolicy.Money(machineRate * order.Qty);
            var cost = RoundingPolicy.Money(materials + labour + waste + machine);
            var profit = RoundingPolicy.Money(revenue - cost);

            rows.Add(new DepartmentOrderRow(order.Id, "order", order.OrderNumber,
                customers.TryGetValue(order.CustomerId, out var name) ? name : "—",
                order.Mode, OperationModes.TitleAr(order.Mode), order.Qty, order.SalePrice,
                revenue, cost, profit, revenue > 0m ? RoundingPolicy.Percent(profit / revenue * 100m) : 0m,
                order.Status, order.DueDate, order.MachineOwned, order.WastePercent,
                materials, labour, waste, machine));
        }

        return rows.OrderBy(r => r.DueDate ?? DateOnly.MaxValue).ThenBy(r => r.Number, StringComparer.Ordinal).ToList();
    }

    public override async Task<Result> CreateAsync(DepartmentOrderDraft draft,
        CancellationToken cancellationToken = default)
    {
        var result = await _production.CreateOrderAsync(new ProductionOrderRequest(
            draft.CustomerId, Departments.Sewing, "cmt", Clock.Today, draft.DueDate, draft.Qty,
            draft.PricePerUnit, 0m,
            Mode: draft.Mode, MachineOwned: draft.MachineOwned, WastePercent: draft.WastePercent,
            MachineDepreciationPerUnit: draft.MachineDepreciationPerUnit,
            MachineOutsourcePerUnit: draft.MachineOutsourcePerUnit,
            CustomerGoodsPerUnit: draft.CustomerGoodsPerUnit), cancellationToken);

        return result.IsFailure ? Result.Failure(result.Error) : Result.Success();
    }
}

/// <summary>مصدر أوامر السلك سكرين — `PrintingJob`.</summary>
public sealed class PrintingJobOrderSource : DepartmentOrderSourceBase
{
    private readonly PrintingService _printing;

    public PrintingJobOrderSource(IAppDbContext db, IClock clock, PrintingService printing) : base(db, clock) =>
        _printing = printing;

    public override string DepartmentKey => Departments.Silk;
    public override string OpenScreenKey => "SilkOrder";

    /// <summary>شاشة أمر الطباعة لسه مش بتفتح أمر معيّن بالـid — بتفتح النموذج.</summary>
    public override bool CanOpenSpecificOrder => false;

    public override async Task<IReadOnlyList<DepartmentOrderRow>> ReadAsync(DateOnly fromDate, DateOnly toDate,
        CancellationToken cancellationToken = default)
    {
        var activity = await LoadActivityAsync(fromDate, toDate, cancellationToken);
        var customers = await CustomerNamesAsync(cancellationToken);

        var jobs = await Db.PrintingJobs.AsNoTracking()
            .Where(j => !j.IsDeleted && j.Status != "cancelled"
                        && j.CreatedAt >= fromDate.ToDateTime(TimeOnly.MinValue)
                        && j.CreatedAt <= toDate.ToDateTime(TimeOnly.MaxValue))
            .Select(j => new { j.Id, j.JobNumber, j.CustomerId, j.QtyRequired, j.QtyPrinted, j.SalePricePerPiece,
                j.Mode, j.Status, j.MachineOwned, j.MachineDepreciationPerUnit, j.MachineOutsourcePerUnit,
                j.WastePercent })
            .ToListAsync(cancellationToken);

        var rows = new List<DepartmentOrderRow>();
        foreach (var job in jobs)
        {
            var revenue = PrintingCostingService.AmountDue(job.SalePricePerPiece, job.QtyRequired, job.QtyPrinted);
            var materials = RoundingPolicy.Money(activity.MaterialsByJob.TryGetValue(job.Id, out var m) ? m : 0m);
            var labour = RoundingPolicy.Money(activity.LabourByJob.TryGetValue(job.Id, out var l) ? l : 0m);
            var waste = RoundingPolicy.Money(activity.WasteByJob.TryGetValue(job.Id, out var w) ? w : 0m);
            var machineRate = job.MachineOwned ? job.MachineDepreciationPerUnit : job.MachineOutsourcePerUnit;
            var machine = RoundingPolicy.Money(machineRate * job.QtyRequired);
            var cost = RoundingPolicy.Money(materials + labour + waste + machine);
            var profit = RoundingPolicy.Money(revenue - cost);

            rows.Add(new DepartmentOrderRow(job.Id, "job", job.JobNumber,
                customers.TryGetValue(job.CustomerId, out var name) ? name : "—",
                job.Mode, OperationModes.TitleAr(job.Mode), job.QtyRequired, job.SalePricePerPiece,
                revenue, cost, profit, revenue > 0m ? RoundingPolicy.Percent(profit / revenue * 100m) : 0m,
                job.Status, null, job.MachineOwned, job.WastePercent,
                materials, labour, waste, machine));
        }

        return rows.OrderBy(r => r.Number, StringComparer.Ordinal).ToList();
    }

    public override async Task<Result> CreateAsync(DepartmentOrderDraft draft,
        CancellationToken cancellationToken = default)
    {
        var result = await _printing.CreateJobAsync(new PrintingJobRequest(
            draft.CustomerId, draft.DesignName, draft.Qty, "customer", draft.PricePerUnit,
            draft.ColorsCount, draft.ScreensCount,
            Mode: draft.Mode, MachineOwned: draft.MachineOwned, WastePercent: draft.WastePercent,
            MachineDepreciationPerUnit: draft.MachineDepreciationPerUnit,
            MachineOutsourcePerUnit: draft.MachineOutsourcePerUnit,
            CustomerGoodsPerUnit: draft.CustomerGoodsPerUnit), cancellationToken: cancellationToken);

        return result.IsFailure ? Result.Failure(result.Error) : Result.Success();
    }
}

/// <summary>
/// مصدر أوامر DTF — **لسه مش موصول**.
/// أوامر DTF الحقيقية كيان `DtfOrder` (على فرع `integrate`، مع `DtfCosting` و`DtfStage`)،
/// والفرع ده لسه مش مدموج. لما يندمج: اقرا من `DtfOrders` (الحقول: OrderNumber · CustomerId ·
/// QtyRequired · SellingPriceTotal · EstimatedCostTotal · Stage · Status · DueDate) وابنِ
/// `DepartmentOrderRow` بنفس شكل باقي المصادر، والإنشاء يروح خدمة DTF بدل ما يفشل.
/// </summary>
public sealed class DtfOrderSource : DepartmentOrderSourceBase
{
    public DtfOrderSource(IAppDbContext db, IClock clock) : base(db, clock) { }

    public override string DepartmentKey => Departments.Dtf;
    public override string OpenScreenKey => "DtfOrder";

    public override Task<IReadOnlyList<DepartmentOrderRow>> ReadAsync(DateOnly fromDate, DateOnly toDate,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<DepartmentOrderRow>>(Array.Empty<DepartmentOrderRow>());

    public override Task<Result> CreateAsync(DepartmentOrderDraft draft, CancellationToken cancellationToken = default) =>
        Task.FromResult(Result.Failure(new Error("departmentOrders.dtf",
            "أوامر DTF لسه مش موصولة بالشاشة الموحّدة — كيان DtfOrder على فرع الدمج. متسجّلش الأمر في أمر تشغيل.")));
}

/// <summary>
/// مصدر أوامر السبلميشن — `SublimationOrder` الحقيقي. الوحدة متر طول قماش + عرض رول،
/// والقماش بتاع العميل بيبقى سطر مستبعد فمابيدخلش تكلفة.
/// </summary>
public sealed class SublimationOrderSource : DepartmentOrderSourceBase
{
    private readonly SublimationService _sublimation;

    public SublimationOrderSource(IAppDbContext db, IClock clock, SublimationService sublimation) : base(db, clock) =>
        _sublimation = sublimation;

    public override string DepartmentKey => Departments.Sub;
    public override string OpenScreenKey => "SublimationOrder";

    public override async Task<IReadOnlyList<DepartmentOrderRow>> ReadAsync(DateOnly fromDate, DateOnly toDate,
        CancellationToken cancellationToken = default)
    {
        var customers = await CustomerNamesAsync(cancellationToken);

        var orders = await Db.SublimationOrders.AsNoTracking()
            .Where(o => !o.IsDeleted && o.Status != SublimationStatus.Cancelled
                        && o.OrderDate >= fromDate && o.OrderDate <= toDate)
            .Select(o => new
            {
                o.Id, o.OrderNumber, o.CustomerId, o.Mode, o.FabricMetres, o.RollWidthCm,
                o.FabricIsCustomerOwned, o.SalePricePerMetre, o.Status, o.DueDate, o.MachineOwned,
                o.WastePercent, o.Revenue, o.TotalCost, o.Profit, o.MarginPct,
                o.MaterialsCost, o.LabourCost, o.WasteCost, o.ExpensesCost
            })
            .ToListAsync(cancellationToken);

        var rows = new List<DepartmentOrderRow>();
        foreach (var order in orders)
        {
            var metres = order.FabricMetres;
            rows.Add(new DepartmentOrderRow(order.Id, "sub", order.OrderNumber,
                customers.TryGetValue(order.CustomerId, out var name) ? name : "—",
                order.Mode, OperationModes.TitleAr(order.Mode),
                (int)Math.Round(metres, MidpointRounding.AwayFromZero),
                order.SalePricePerMetre,
                RoundingPolicy.Money(order.Revenue),
                RoundingPolicy.Money(order.TotalCost),
                RoundingPolicy.Money(order.Profit),
                RoundingPolicy.Percent(order.MarginPct),
                order.Status, order.DueDate, order.MachineOwned, order.WastePercent,
                RoundingPolicy.Money(order.MaterialsCost), RoundingPolicy.Money(order.LabourCost),
                RoundingPolicy.Money(order.WasteCost), RoundingPolicy.Money(order.ExpensesCost),
                QtyMetres: metres));
        }

        return rows.OrderBy(r => r.DueDate ?? DateOnly.MaxValue).ThenBy(r => r.Number, StringComparer.Ordinal).ToList();
    }

    public override async Task<Result> CreateAsync(DepartmentOrderDraft draft,
        CancellationToken cancellationToken = default)
    {
        // الوحدة متر: الكمية اللي جاية من الشاشة الموحّدة بتتقرأ كأمتار، والسعر سعر المتر.
        // عرض الرول لازم ييجي من الشاشة (RollWidthCm) — مفيش عرض افتراضي في الكود.
        if (draft.RollWidthCm <= 0m)
            return Result.Failure(new Error("departmentOrders.sub.width",
                "أمر السبلميشن محتاج عرض الرول بالسنتيمتر — الشاشة الموحّدة لسه مش بتاخده"));

        var result = await _sublimation.CreateAsync(new SublimationOrderRequest(
            draft.CustomerId,
            draft.Qty,
            draft.RollWidthCm,
            draft.PricePerUnit,
            Clock.Today,
            draft.DueDate,
            draft.DesignName,
            draft.Mode,
            draft.MachineOwned,
            draft.WastePercent), cancellationToken);

        return result.IsFailure ? Result.Failure(result.Error) : Result.Success();
    }
}
