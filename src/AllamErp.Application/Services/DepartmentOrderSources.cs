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

        // صرف شاشة السلك بيتسجّل في PrintingMaterialIssues مش في MaterialIssues — بنضيفه
        // على نفس خريطة أوامر الطباعة، والإرجاع بيتخصم.
        var materialsByJob = SumByKey(issueLines, l => l.PrintingJobId, l => l.TotalCost);
        var printingIssueLines = await Db.PrintingMaterialIssues.AsNoTracking()
            .Where(i => i.IssueDate >= fromDate && i.IssueDate <= toDate)
            .Select(i => new { i.JobId, i.Kind, i.TotalCost })
            .ToListAsync(cancellationToken);
        foreach (var printingIssue in printingIssueLines)
        {
            var signed = string.Equals(printingIssue.Kind, "return", StringComparison.OrdinalIgnoreCase)
                ? -printingIssue.TotalCost
                : printingIssue.TotalCost;
            materialsByJob[printingIssue.JobId] = materialsByJob.GetValueOrDefault(printingIssue.JobId) + signed;
        }

        return new Activity(
            SumByKey(issueLines, l => l.ProductionOrderId, l => l.TotalCost),
            materialsByJob,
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
                o.MachineOwned, o.MachineDepreciationPerUnit, o.MachineOutsourcePerUnit, o.WastePercent,
                o.EstimatedCost })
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
            var actual = RoundingPolicy.Money(materials + labour + waste + machine);

            // أمر لسه مافيهوش أي حركة فعلية (مفيش صرف ولا أجور مسجّلة ولا هالك): التكلفة الفعلية
            // هتطلع شبه صفر وربحه ١٠٠٪ — وده مضلّل لأن الشاشة بتتفتح قبل التنفيذ عشان التسعير.
            // في الحالة دي بنعرض التكلفة التقديرية من بنود الأمر ونقول إنها تقديرية.
            // **الماكينة حركة**: أمر بماكينة مملوكة استهلاكها مسجّل ومفيش صرف خامات لسه — لو
            // ماكنة مش داخلة في الشرط، تكلفة حقيقية مسجّلة بتتبدل بتقدير والرقم الحقيقي يختفي.
            var hasActivity = materials > 0m || labour > 0m || waste > 0m || machine > 0m;
            var cost = actual;
            var basis = "actual";
            if (!hasActivity && order.EstimatedCost > 0m)
            {
                cost = RoundingPolicy.Money(order.EstimatedCost);
                basis = "estimated";
            }

            // مفيش أي تكلفة مسجّلة ومفيش تقديري: الرقم كان بيطلع ربح = الإيراد وهامش ١٠٠٪.
            // بنعلّم الصف إن التكلفة مش مسجّلة بدل ما نطلع رقم مضلّل.
            var costMissing = revenue > 0m && cost == 0m;
            var profit = costMissing ? 0m : RoundingPolicy.Money(revenue - cost);

            rows.Add(new DepartmentOrderRow(order.Id, "order", order.OrderNumber,
                customers.TryGetValue(order.CustomerId, out var name) ? name : "—",
                order.Mode, OperationModes.TitleAr(order.Mode), order.Qty, order.SalePrice,
                revenue, cost, profit, MarginMath.MarginPct(revenue, cost, costRecorded: !costMissing),
                order.Status, order.DueDate, order.MachineOwned, order.WastePercent,
                materials, labour, waste, machine, CostBasis: costMissing ? "unrecorded" : basis,
                QtyBilled: billedQty, CostMissing: costMissing));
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
        var utcRange1 = LocalDayRange.StartUtc(fromDate);
        var utcRange2 = LocalDayRange.EndUtcInclusive(toDate);
        var activity = await LoadActivityAsync(fromDate, toDate, cancellationToken);
        var customers = await CustomerNamesAsync(cancellationToken);

        var jobs = await Db.PrintingJobs.AsNoTracking()
            .Where(j => !j.IsDeleted && j.Status != "cancelled"
                        && j.CreatedAt >= utcRange1
                        && j.CreatedAt <= utcRange2)
            .Select(j => new { j.Id, j.JobNumber, j.CustomerId, j.QtyRequired, j.QtyPrinted, j.SalePricePerPiece,
                j.CostPerPiece,
                j.Mode, j.Status, j.MachineOwned, j.MachineDepreciationPerUnit, j.MachineOutsourcePerUnit,
                j.WastePercent })
            .ToListAsync(cancellationToken);

        var rows = new List<DepartmentOrderRow>();
        foreach (var job in jobs)
        {
            var billedQty = job.QtyPrinted > 0 ? job.QtyPrinted : job.QtyRequired;
            var revenue = PrintingCostingService.AmountDue(job.SalePricePerPiece, job.QtyRequired, job.QtyPrinted);
            var materials = RoundingPolicy.Money(activity.MaterialsByJob.TryGetValue(job.Id, out var m) ? m : 0m);
            var labour = RoundingPolicy.Money(activity.LabourByJob.TryGetValue(job.Id, out var l) ? l : 0m);
            var waste = RoundingPolicy.Money(activity.WasteByJob.TryGetValue(job.Id, out var w) ? w : 0m);
            var machineRate = job.MachineOwned ? job.MachineDepreciationPerUnit : job.MachineOutsourcePerUnit;
            var machine = RoundingPolicy.Money(machineRate * job.QtyRequired);
            var actual = RoundingPolicy.Money(materials + labour + waste + machine);

            // نفس قاعدة أوامر الإنتاج بالحرف: الفعلي لو فيه حركة، والتقديري معلّم لو مفيش حركة،
            // وغير كده «مش مسجّلة». قبل كده أمر طباعة من غير حركة كان بيطلع ربح = الإيراد.
            // **الماكينة حركة**: أمر بماكينة مملوكة استهلاكها مسجّل ومفيش صرف خامات لسه — لو
            // ماكنة مش داخلة في الشرط، تكلفة حقيقية مسجّلة بتتبدل بتقدير والرقم الحقيقي يختفي.
            var hasActivity = materials > 0m || labour > 0m || waste > 0m || machine > 0m;
            var cost = actual;
            var basis = "actual";
            if (!hasActivity && job.CostPerPiece > 0m)
            {
                cost = RoundingPolicy.Money(job.CostPerPiece * job.QtyRequired);
                basis = "estimated";
            }

            // نفس قاعدة باقي الأقسام: تكلفة صفر مع إيراد = تكلفة مش مسجّلة، مش ربح ١٠٠٪.
            var costMissing = revenue > 0m && cost == 0m;
            var profit = costMissing ? 0m : RoundingPolicy.Money(revenue - cost);

            rows.Add(new DepartmentOrderRow(job.Id, "job", job.JobNumber,
                customers.TryGetValue(job.CustomerId, out var name) ? name : "—",
                job.Mode, OperationModes.TitleAr(job.Mode), job.QtyRequired, job.SalePricePerPiece,
                revenue, cost, profit, MarginMath.MarginPct(revenue, cost, costRecorded: !costMissing),
                job.Status, null, job.MachineOwned, job.WastePercent,
                materials, labour, waste, machine, CostBasis: costMissing ? "unrecorded" : basis,
                QtyBilled: billedQty, CostMissing: costMissing));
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
/// مصدر أوامر DTF — `DtfOrder` الحقيقي: بيقرا أوامر القسم في الفترة ويبني صف لكل أمر،
/// والإنشاء بيروح خدمة DTF (الأمر بيتسجل بالقسم والعميل والكمية والسعر، ومقاس التصميم
/// بيتدخل في شاشة القسم لأن التعشيش والتكلفة محتاجينه).
/// </summary>
public sealed class DtfOrderSource : DepartmentOrderSourceBase
{
    private readonly DtfService _dtf;

    public DtfOrderSource(IAppDbContext db, IClock clock, DtfService dtf) : base(db, clock) => _dtf = dtf;

    public override string DepartmentKey => Departments.Dtf;
    public override string OpenScreenKey => "DtfOrder";

    public override async Task<IReadOnlyList<DepartmentOrderRow>> ReadAsync(DateOnly fromDate, DateOnly toDate,
        CancellationToken cancellationToken = default)
    {
        var start = LocalDayRange.StartUtc(fromDate);
        var end = LocalDayRange.EndUtcInclusive(toDate);

        var orders = await Db.DtfOrders.AsNoTracking()
            .Where(o => !o.IsDeleted && o.Status != DtfStatus.Cancelled
                        && o.CreatedAt >= start && o.CreatedAt <= end)
            .Select(o => new
            {
                o.Id, o.OrderNumber, o.CustomerId, o.Mode, o.QtyRequired, o.SellingPriceTotal,
                o.EstimatedCostTotal, o.Status, o.Stage, o.DueDate, o.MachineOwned, o.WastePercent
            })
            .ToListAsync(cancellationToken);

        if (orders.Count == 0) return Array.Empty<DepartmentOrderRow>();

        var customers = await CustomerNamesAsync(cancellationToken);
        var ids = orders.Select(o => o.Id).ToList();

        var lines = await Db.DtfOrderCostLines.AsNoTracking()
            .Where(l => ids.Contains(l.OrderId))
            .Select(l => new { l.OrderId, l.Category, l.Amount })
            .ToListAsync(cancellationToken);

        var rows = new List<DepartmentOrderRow>();
        foreach (var order in orders)
        {
            var orderLines = lines.Where(l => l.OrderId == order.Id).ToList();

            decimal Sum(params string[] categories)
            {
                var set = categories.ToHashSet(StringComparer.Ordinal);
                return orderLines.Where(l => set.Contains(l.Category)).Sum(l => l.Amount);
            }

            var revenue = RoundingPolicy.Money(order.SellingPriceTotal);
            var cost = RoundingPolicy.Money(order.EstimatedCostTotal);
            // تكلفة مش مسجّلة مش صفر: قبل كده الربح كان بيطلع = الإيراد والهامش ١٠٠٪،
            // يعني قسم تكلفته مجهولة بيبان أربح قسم في المصنع.
            var costMissing = revenue > 0m && cost == 0m;

            // المواد: الصرف الفعلي لو موجود، وإلا تقدير ورقة التكلفة — من غير مضاعفة.
            var actualMaterials = Sum(DtfCostCategory.MaterialIssue);
            var materials = actualMaterials > 0m ? actualMaterials : Sum(DtfCostCategory.Materials);
            var labour = Sum(DtfCostCategory.Labour);
            var waste = Sum(DtfCostCategory.Waste);
            var machine = Sum(DtfCostCategory.Machine);
            var profit = costMissing ? 0m : RoundingPolicy.Money(revenue - cost);

            rows.Add(new DepartmentOrderRow(order.Id, "order", order.OrderNumber,
                customers.TryGetValue(order.CustomerId, out var name) ? name : "—",
                order.Mode, OperationModes.TitleAr(order.Mode), order.QtyRequired,
                order.QtyRequired > 0 ? RoundingPolicy.Money(revenue / order.QtyRequired) : 0m,
                revenue, cost, profit, MarginMath.MarginPct(revenue, cost, costRecorded: !costMissing),
                DtfStatus.Label(order.Status), order.DueDate, order.MachineOwned, order.WastePercent,
                RoundingPolicy.Money(materials), RoundingPolicy.Money(labour), RoundingPolicy.Money(waste),
                RoundingPolicy.Money(machine),
                CostBasis: costMissing ? "unrecorded" : "estimated", CostMissing: costMissing));
        }

        return rows.OrderBy(r => r.DueDate ?? DateOnly.MaxValue).ThenBy(r => r.Number, StringComparer.Ordinal)
            .ToList();
    }

    public override async Task<Result> CreateAsync(DepartmentOrderDraft draft,
        CancellationToken cancellationToken = default)
    {
        var created = await _dtf.CreateFromUnifiedDraftAsync(draft.CustomerId, draft.DesignName, draft.Qty,
            draft.PricePerUnit, draft.DueDate, draft.Mode, draft.MachineOwned, draft.WastePercent,
            cancellationToken);

        return created.IsFailure ? Result.Failure(created.Error) : Result.Success();
    }
}

/// <summary>
/// مصدر أوامر السبليميشن — `SublimationOrder` الحقيقي. الوحدة متر طول قماش + عرض رول،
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
                o.WastePercent, o.Revenue, o.TotalCost, o.Profit,
                o.MaterialsCost, o.LabourCost, o.WasteCost, o.ExpensesCost
            })
            .ToListAsync(cancellationToken);

        var rows = new List<DepartmentOrderRow>();
        foreach (var order in orders)
        {
            var metres = order.FabricMetres;
            // الربح والهامش بيتحسبوا من التكلفة، مش من الأعمدة المخزّنة — والعمود المخزّن
            // ممكن يكون قديم أو صفر، والتكلفة صفر معناها «مش مسجّلة» مش «ربح كامل».
            var revenue = RoundingPolicy.Money(order.Revenue);
            var cost = RoundingPolicy.Money(order.TotalCost);
            var costMissing = revenue > 0m && cost == 0m;
            var profit = costMissing ? 0m : RoundingPolicy.Money(revenue - cost);
            var margin = MarginMath.MarginPct(revenue, cost, costRecorded: !costMissing);

            rows.Add(new DepartmentOrderRow(order.Id, "sub", order.OrderNumber,
                customers.TryGetValue(order.CustomerId, out var name) ? name : "—",
                order.Mode, OperationModes.TitleAr(order.Mode),
                (int)Math.Round(metres, MidpointRounding.AwayFromZero),
                order.SalePricePerMetre,
                revenue, cost, profit, margin,
                order.Status, order.DueDate, order.MachineOwned, order.WastePercent,
                RoundingPolicy.Money(order.MaterialsCost), RoundingPolicy.Money(order.LabourCost),
                RoundingPolicy.Money(order.WasteCost), RoundingPolicy.Money(order.ExpensesCost),
                QtyMetres: metres,
                CostBasis: costMissing ? "unrecorded" : "actual", CostMissing: costMissing));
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
                "أمر السبليميشن محتاج عرض الرول بالسنتيمتر — الشاشة الموحّدة لسه مش بتاخده"));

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
