using AllamErp.Application.Abstractions;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

public sealed record OrderProfit(int OrderId, string OrderNumber, decimal Revenue, decimal SewingCost,
    decimal LinkedPrintingCost, decimal TotalCost, decimal Profit, decimal? MarginPct,
    string CostBasis = "actual", decimal Undelivered = 0m, decimal CostAfterClose = 0m, bool InProgress = false)
{
    /// <summary>الأساس كلمة تتعرض على الشاشة: «قيد التنفيذ» / «ربح تقديري» / «ربح فعلي» / «غير مسجّل».</summary>
    public string BasisLabel => InProgress
        ? "قيد التنفيذ — الأمر لسه ما اتسلّمش"
        : CostBasis switch
        {
            "unrecorded" => "غير مسجّل",
            "estimated" => "ربح تقديري — الأمر لسه شغال",
            _ => "ربح فعلي"
        };
}

public sealed record StandaloneFinancial(decimal Revenue, decimal Cost, int JobCount);

public sealed record PrintingProfit(int JobId, string JobNumber, bool LinkedToOrder, decimal Revenue,
    decimal Cost, decimal Profit);

/// <summary>
/// ملخص ربحية الفترة. التكلفة مقسومة بند واضح الاسم: خياطة الأوامر لوحدها، الطباعة المربوطة
/// بالأوامر لوحدها، والطباعة المستقلة لوحدها — عشان محدش يقرأ رقم واحد ويفتكر إنه التكلفة كلها.
/// </summary>
public sealed record DepartmentSummary(DateOnly FromDate, DateOnly ToDate, decimal SewingRevenue,
    decimal PrintingRevenue, decimal InvoicedRevenue, decimal SewingCost, decimal PrintingCost,
    decimal Profit, IReadOnlyList<OrderProfit> Orders, IReadOnlyList<PrintingProfit> Jobs,
    decimal LinkedPrintingCost = 0m,
    // إيراد القسم اللي تكلفته مش مسجّلة (أو تقديرية) — العرض بيحسب نسبته من TotalRevenue ويحذّر.
    decimal SewingUnknownCostRevenue = 0m,
    decimal PrintingUnknownCostRevenue = 0m)
{
    /// <summary>إجمالي التكلفة: خياطة + طباعة مربوطة + طباعة مستقلة.</summary>
    public decimal TotalCost => RoundingPolicy.Money(SewingCost + LinkedPrintingCost + PrintingCost);

    /// <summary>إجمالي إيراد القسم: خياطة + طباعة مستقلة (المربوطة داخلة في إيراد أمرها).</summary>
    public decimal TotalRevenue => RoundingPolicy.Money(SewingRevenue + PrintingRevenue);

    /// <summary>إيراد تكلفته مش مسجّلة — من الاتنين (خياطة + طباعة).</summary>
    public decimal UnknownCostRevenue => RoundingPolicy.Money(SewingUnknownCostRevenue + PrintingUnknownCostRevenue);

    /// <summary>نسبة الإيراد اللي تكلفته مش مسجّلة من إجمالي إيراد القسم.</summary>
    public decimal UnknownCostRevenuePct =>
        TotalRevenue > 0m ? RoundingPolicy.Percent(UnknownCostRevenue / TotalRevenue * 100m) : 0m;
}

/// <summary>
/// Profitability with the no-double-counting rule (FIN-02):
/// a printing job linked to a sewing order has its cost counted once, inside that order,
/// and its revenue is represented by the order price, never added again at department level.
/// A printing job that is not linked is counted once, as its own printing revenue and cost.
/// </summary>
public sealed class ProfitabilityService
{
    private readonly IAppDbContext _db;

    public ProfitabilityService(IAppDbContext db) => _db = db;

    public async Task<OrderProfit?> OrderProfitAsync(int orderId, CancellationToken cancellationToken = default)
    {
        var order = await _db.ProductionOrders.AsNoTracking()
            .FirstOrDefaultAsync(o => o.Id == orderId, cancellationToken);
        if (order is null) return null;

        var sewing = await SewingCostAsync(orderId, cancellationToken);
        var sewingCost = sewing.Cost;
        var linkedPrintingCost = await LinkedPrintingCostAsync(orderId, cancellationToken);
        var delivered = await _db.DeliveryNotes.Where(d => d.ProductionOrderId == orderId)
            .SumAsync(d => d.Qty, cancellationToken);
        // الأمر المقفول تكلفته الفعلية مثبّتة وقت الإغلاق — التقرير مايعيدش حسابها بأثر رجعي.
        var closed = string.Equals(order.Status, ProductionService.ClosedStatus, StringComparison.OrdinalIgnoreCase);
        // نفس تعريف تقرير الربح بالحرف: الإيراد على المسلّم، والمقفول يقرا ActualCost،
        // والمفتوح يقرا المكوّنات المرحّلة. من غير التوحيد ده كان نفس الأمر المقفول
        // بيطلع رقمين (الكارت ActualCost والتقرير مجموع المكوّنات).
        // مكوّنات الأمر من المصدر الواحد (خامات + عمالة + هالك + حصة الطباعة) — نفس اللي
        // الملخص والتقرير بيقروا منه، مش خياطة + طباعة المحليين.
        var components = await OrderCostComponentsQuery.ComputeAsync(_db, new[] { order.Id }, cancellationToken);
        var componentsCost = components.TryGetValue(order.Id, out var computed)
            ? computed.Total
            : RoundingPolicy.Money(sewingCost + linkedPrintingCost);
        var figure = ProfitMath.ForOrder(order.SalePrice, delivered, order.Qty,
            RoundingPolicy.Money(componentsCost), order.ActualCost, closed, order.EstimatedCost);
        var revenue = RoundingPolicy.Money(figure.Revenue);
        var totalCost = RoundingPolicy.Money(figure.Cost);

        return new OrderProfit(order.Id, order.OrderNumber, revenue, sewingCost, linkedPrintingCost,
            totalCost, RoundingPolicy.Money(figure.Profit), figure.MarginPct,
            figure.Basis switch
            {
                ProfitBasis.Unrecorded => "unrecorded",
                ProfitBasis.Estimated => "estimated",
                _ => "actual"
            }, RoundingPolicy.Money(figure.Undelivered), RoundingPolicy.Money(figure.CostAfterClose),
            figure.InProgress);
    }

    public async Task<PrintingProfit?> JobProfitAsync(int jobId, CancellationToken cancellationToken = default)
    {
        var job = await _db.PrintingJobs.AsNoTracking().Include(j => j.CostLines)
            .FirstOrDefaultAsync(j => j.Id == jobId, cancellationToken);
        if (job is null) return null;

        var revenue = PrintingCostingService.AmountDue(job.SalePricePerPiece, job.QtyRequired, job.QtyPrinted);
        // تكلفة الشغلانة من التعريف الواحد — نفس اللي شاشة ربحية السلك وملخص القسم والتقرير الشهري
        // بيقروا منه. الخامات جواه بتيجي من PrintingMaterialCost (المصدر الوحيد لخامات الطباعة).
        var costs = await new PrintingJobCostService(_db).ComputeAsync(new[] { jobId }, cancellationToken);
        var cost = costs.TryGetValue(jobId, out var figures) ? figures.Total : 0m;

        return new PrintingProfit(job.Id, job.JobNumber, job.ProductionOrderId is not null, revenue, cost,
            RoundingPolicy.Money(revenue - cost));
    }

    /// <summary>
    /// إيراد وتكلفة أوامر الطباعة المستقلة اللي تدخل التقرير المالي — بقاعدة FIN-02 بالحرف.
    /// </summary>
    public async Task<StandaloneFinancial> StandaloneFinancialAsync(DateOnly fromDate, DateOnly toDate,
        CancellationToken cancellationToken = default)
    {
        var utcRange1 = LocalDayRange.StartUtc(fromDate);
        var utcRange2 = LocalDayRange.EndUtcInclusive(toDate);
        var jobs = await _db.PrintingJobs.AsNoTracking()
            .Where(j => j.CreatedAt >= utcRange1
                        && j.CreatedAt <= utcRange2)
            .Select(j => new
            {
                Linked = j.ProductionOrderId != null,
                j.Status,
                j.IsSettled,
                j.IsDeleted,
                j.QtyRequired,
                j.QtyPrinted,
                j.SalePricePerPiece,
                j.CostPerPiece
            })
            .ToListAsync(cancellationToken);

        var counted = jobs.Where(j => SilkFinancialRule.Counts(j.Linked, j.Status, j.IsSettled, j.IsDeleted)).ToList();

        var revenue = RoundingPolicy.Money(counted.Sum(j =>
            SilkFinancialRule.Revenue(j.SalePricePerPiece, j.QtyRequired, j.QtyPrinted)));
        var cost = RoundingPolicy.Money(counted.Sum(j =>
            SilkFinancialRule.Cost(j.CostPerPiece, j.QtyRequired, j.QtyPrinted)));

        return new StandaloneFinancial(revenue, cost, counted.Count);
    }

    /// <summary>Department summary for a period. Linked printing jobs never add revenue or cost twice.</summary>
    public async Task<DepartmentSummary> SummaryAsync(DateOnly fromDate, DateOnly toDate,
        CancellationToken cancellationToken = default)
    {
        var utcRange3 = LocalDayRange.StartUtc(fromDate);
        var utcRange4 = LocalDayRange.EndUtcInclusive(toDate);
        var orders = await _db.ProductionOrders.AsNoTracking()
            .Where(o => o.OrderDate >= fromDate && o.OrderDate <= toDate && !o.IsDeleted)
            .ToListAsync(cancellationToken);

        var jobs = await _db.PrintingJobs.AsNoTracking()
            .Where(j => !j.IsDeleted && j.CreatedAt >= utcRange3
                        && j.CreatedAt <= utcRange4)
            .ToListAsync(cancellationToken);

        // تحميل جماعي بمجموعة المعرفات بدل استعلامات لكل أمر/شغلانة (N+1) —
        // نفس المكونات ونفس التقريب اللي OrderProfitAsync/JobProfitAsync بيحسبوها بالحرف.
        var orderIds = orders.Select(o => o.Id).ToList();
        var jobIds = jobs.Select(j => j.Id).ToList();

        // شغلانات الطباعة المرتبطة بأوامر الفترة (أيًا كان تاريخ إنشائها) عشان تكلفتها تدخل جوه الأمر.
        var linkedJobs = orderIds.Count == 0
            ? new List<(int JobId, int OrderId)>()
            : (await _db.PrintingJobs.AsNoTracking()
                .Where(j => !j.IsDeleted && j.ProductionOrderId != null
                            && orderIds.Contains(j.ProductionOrderId.Value))
                .Select(j => new { j.Id, OrderId = j.ProductionOrderId!.Value })
                .ToListAsync(cancellationToken))
            .Select(j => (JobId: j.Id, j.OrderId)).ToList();

        var allJobIds = jobIds.Concat(linkedJobs.Select(j => j.JobId)).Distinct().ToList();

        var sewingMaterials = await MaterialCostByOrderAsync(orderIds, cancellationToken);
        var sewingWages = await SumByKeyAsync(
            _db.ProductionLogs.AsNoTracking().Where(l => orderIds.Contains(l.ProductionOrderId))
                .Select(l => new KeyAmount { Key = l.ProductionOrderId, Amount = l.Wage }), cancellationToken);
        var sewingWaste = await SumByKeyAsync(
            _db.WasteLogs.AsNoTracking()
                .Where(w => w.ProductionOrderId != null && orderIds.Contains(w.ProductionOrderId.Value))
                .Select(w => new KeyAmount { Key = w.ProductionOrderId!.Value, Amount = w.CostValue }), cancellationToken);
        var deliveredByOrder = orderIds.Count == 0
            ? new Dictionary<int, int>()
            : (await _db.DeliveryNotes.AsNoTracking().Where(d => orderIds.Contains(d.ProductionOrderId))
                .Select(d => new { d.ProductionOrderId, d.Qty }).ToListAsync(cancellationToken))
            .GroupBy(d => d.ProductionOrderId).ToDictionary(g => g.Key, g => g.Sum(d => d.Qty));

        // تكلفة الشغلانات من التعريف الواحد — نفس اللي التقرير الفردي وشاشة السلك بيقروا منه.
        var jobCosts = await new PrintingJobCostService(_db).ComputeAsync(allJobIds, cancellationToken);

        // حصة الشغلانة جوه أمرها = التعريف الواحد ناقص أجور مراحل أمر الإنتاج (بتتحسب مرة واحدة
        // على جانب الأمر في SewingCost) — نفس اللي LinkedPrintingCostAsync بترجعه.
        var linkedCostByOrder = linkedJobs
            .GroupBy(j => j.OrderId)
            .ToDictionary(g => g.Key, g => RoundingPolicy.Money(g.Sum(j =>
                jobCosts.TryGetValue(j.JobId, out var linkedFigures)
                    ? PrintingJobCostService.OrderShare(linkedFigures)
                    : 0m)));

        // العمالة اللي اتنسبت لشغلانة طباعة بتتحسب في تكلفة الشغلانة — فبتتشال من أجر الأمر
        // نفسه عشان مفيش سجل يتعدّد مرتين.
        var jobLabourByOrder = linkedJobs
            .GroupBy(j => j.OrderId)
            .ToDictionary(g => g.Key, g => g.Sum(j => jobCosts.TryGetValue(j.JobId, out var jc)
                ? jc.Labour - jc.LinkedOrderLabour
                : 0m));

        var orderProfits = new List<OrderProfit>(orders.Count);
        foreach (var order in orders)
        {
            var ownWages = Math.Max(0m, sewingWages.GetValueOrDefault(order.Id)
                                        - jobLabourByOrder.GetValueOrDefault(order.Id));
            var actual = RoundingPolicy.Money(sewingMaterials.GetValueOrDefault(order.Id)
                                              + ownWages
                                              + sewingWaste.GetValueOrDefault(order.Id));
            var (orderSewingCost, basis) = actual > 0m
                ? (actual, "actual")
                : order.EstimatedCost > 0m
                    ? (RoundingPolicy.Money(order.EstimatedCost), "estimated")
                    : (actual, "actual");
            var linkedPrintingCost = linkedCostByOrder.GetValueOrDefault(order.Id);
            var delivered = deliveredByOrder.GetValueOrDefault(order.Id);
            // نفس تعريف الكارت والتقرير: الإيراد على المسلّم، والمقفول ActualCost، والأساس مع الرقم.
            var closed = string.Equals(order.Status, ProductionService.ClosedStatus, StringComparison.OrdinalIgnoreCase);
            // المكوّنات الخام (من غير بديل التكلفة التقديرية) — البديل بيتطبق جوه ForOrder
            // زي الكارت بالحرف، وإلا الملخص بيعتبر التقديرية «مكوّن مسجّل» والكارت لأ.
            var figure = ProfitMath.ForOrder(order.SalePrice, delivered, order.Qty,
                RoundingPolicy.Money(actual + linkedPrintingCost), order.ActualCost, closed,
                order.EstimatedCost);
            var revenue = RoundingPolicy.Money(figure.Revenue);
            var totalCost = RoundingPolicy.Money(figure.Cost);

            orderProfits.Add(new OrderProfit(order.Id, order.OrderNumber, revenue, orderSewingCost,
                linkedPrintingCost, totalCost, RoundingPolicy.Money(figure.Profit), figure.MarginPct,
                figure.Basis switch
                {
                    ProfitBasis.Unrecorded => "unrecorded",
                    ProfitBasis.Estimated => "estimated",
                    _ => basis
                }, RoundingPolicy.Money(figure.Undelivered), RoundingPolicy.Money(figure.CostAfterClose),
                figure.InProgress));
        }

        // صفوف الشغلانات بتقرا التعريف الواحد (PrintingJobCostService) — نفس اللي التقرير الفردي
        // وشاشة ربحية السلك بيقروا منه. قبل كده كان هنا جمع تاني (بنود + خامات + أجور)، فطلع
        // رقمين لنفس الشغلانة: ٣٤٠ في الملخص و٥٨٠ في التقرير الفردي.
        // أمر الطباعة المربوط بأمر إنتاج: أجور مراحله بتتحسب هنا في تكلفة الشغلانة، وبتتحسب مرة
        // واحدة على جانب الأمر جوه SewingCost — عشان كده LinkedPrintingCostAsync بتفضل على
        // مكونات الشغلانة المباشرة من غير أجور أمر الإنتاج (مافيش ازدواج).
        var jobProfits = new List<PrintingProfit>(jobs.Count);
        foreach (var job in jobs)
        {
            var revenue = PrintingCostingService.AmountDue(job.SalePricePerPiece, job.QtyRequired, job.QtyPrinted);
            var cost = jobCosts.TryGetValue(job.Id, out var figures) ? figures.Total : 0m;
            jobProfits.Add(new PrintingProfit(job.Id, job.JobNumber, job.ProductionOrderId is not null,
                revenue, cost, RoundingPolicy.Money(revenue - cost)));
        }

        var sewingRevenue = RoundingPolicy.Money(orderProfits.Sum(o => o.Revenue));
        var printingRevenue = RoundingPolicy.Money(jobProfits.Where(j => !j.LinkedToOrder).Sum(j => j.Revenue));
        var sewingCost = RoundingPolicy.Money(orderProfits.Sum(o => o.SewingCost));
        var linkedPrintingTotal = RoundingPolicy.Money(orderProfits.Sum(o => o.LinkedPrintingCost));
        var printingCost = RoundingPolicy.Money(jobProfits.Where(j => !j.LinkedToOrder).Sum(j => j.Cost));

        var invoiced = await _db.Invoices.AsNoTracking()
            .Where(i => i.InvoiceDate >= fromDate && i.InvoiceDate <= toDate && !i.IsDeleted
                        && i.Status != "cancelled")
            .SumAsync(i => i.Total, cancellationToken);

        var profit = RoundingPolicy.Money(sewingRevenue + printingRevenue - sewingCost - linkedPrintingTotal
                                          - printingCost);

        // إيراد تكلفته مش مسجّلة: أمر تكلفته صفر أو أساسها تقديري، وشغلانة تكلفتها صفر.
        // الرقم ده إضافة — مابيغيّرش أي حساب فوقه، بيخلي الشاشة تقدر تقول «نسبة من الإيراد
        // تكلفتها مجهولة» بدل ما تعرض هامش مضخّم كأنه حقيقي.
        var sewingUnknown = RoundingPolicy.Money(orderProfits
            .Where(o => o.TotalCost <= 0m || !string.Equals(o.CostBasis, "actual", StringComparison.OrdinalIgnoreCase))
            .Sum(o => o.Revenue));
        var printingUnknown = RoundingPolicy.Money(jobProfits.Where(j => j.Cost <= 0m).Sum(j => j.Revenue));

        return new DepartmentSummary(fromDate, toDate, sewingRevenue, printingRevenue,
            RoundingPolicy.Money(invoiced), sewingCost, printingCost, profit, orderProfits, jobProfits,
            linkedPrintingTotal, sewingUnknown, printingUnknown);
    }

    /// <summary>
    /// تكلفة أمر الخياطة ومصدرها: الفعلي من الحركات (صرف · أجور مسجّلة · هالك)، ولو مفيش أي حركة
    /// بنرجع للتكلفة التقديرية اللي محرك القسم حسبها وقت الأمر — عشان الأمر اللي لسه ماتنفذش
    /// مايطلعش بربح ١٠٠٪ في تقرير «مين بيكسب ومين بيخسر».
    /// </summary>
    private async Task<(decimal Cost, string Basis)> SewingCostAsync(int orderId,
        CancellationToken cancellationToken)
    {
        var materials = await _db.MaterialIssueLines
            .Where(l => _db.MaterialIssues.Any(m => m.Id == l.IssueId && m.ProductionOrderId == orderId))
            .SumAsync(l => l.TotalCost, cancellationToken);

        // أجر الأمر نفسه = كل سجلاته ناقص اللي اتنسب لشغلانة طباعة مربوطة (بيتحسب في تكلفة الشغلانة).
        var wages = await PrintingJobLabour.OrderOwnLabourAsync(_db, orderId, cancellationToken);

        var waste = await _db.WasteLogs.Where(w => w.ProductionOrderId == orderId)
            .SumAsync(w => w.CostValue, cancellationToken);

        var actual = RoundingPolicy.Money(materials + wages + waste);
        if (actual > 0m) return (actual, "actual");

        var estimated = await _db.ProductionOrders.AsNoTracking()
            .Where(o => o.Id == orderId).Select(o => o.EstimatedCost).FirstOrDefaultAsync(cancellationToken);
        return estimated > 0m ? (RoundingPolicy.Money(estimated), "estimated") : (actual, "actual");
    }

    private async Task<decimal> LinkedPrintingCostAsync(int orderId, CancellationToken cancellationToken)
    {
        var jobIds = await _db.PrintingJobs.Where(j => j.ProductionOrderId == orderId && !j.IsDeleted)
            .Select(j => j.Id).ToListAsync(cancellationToken);
        if (jobIds.Count == 0) return 0m;

        var costLines = await _db.PrintingCostLines.Where(c => jobIds.Contains(c.JobId))
            .SumAsync(c => c.Amount, cancellationToken);
        var materials = (await PrintingMaterialCost.ByJobAsync(_db, jobIds, cancellationToken)).Values.Sum();
        // أجور الشغلانة من المصدر الواحد (ProductionLogs) بقاعدة PrintingJobLabour.
        // اللي اتنسب للشغلانة هنا، واللي فضل بيتحسب على الأمر في SewingCostAsync — مفيش سجل مرتين.
        var jobLabour = (await PrintingJobLabour.ByJobAsync(_db, jobIds, cancellationToken)).Values.Sum(v => v.Labour);
        return RoundingPolicy.Money(costLines + materials + jobLabour);
    }

    private sealed class KeyAmount
    {
        public int Key { get; set; }
        public decimal Amount { get; set; }
    }

    /// <summary>تجميع مبالغ حسب المعرف باستعلام واحد — الجمع decimal في الذاكرة عشان يفضل مضبوط.</summary>
    private static async Task<Dictionary<int, decimal>> SumByKeyAsync(IQueryable<KeyAmount> query,
        CancellationToken cancellationToken)
    {
        var rows = await query.ToListAsync(cancellationToken);
        return rows.GroupBy(r => r.Key).ToDictionary(g => g.Key, g => g.Sum(r => r.Amount));
    }

    private async Task<Dictionary<int, decimal>> MaterialCostByOrderAsync(IReadOnlyList<int> orderIds,
        CancellationToken cancellationToken)
    {
        if (orderIds.Count == 0) return new Dictionary<int, decimal>();

        var rows = await (from line in _db.MaterialIssueLines.AsNoTracking()
                          join issue in _db.MaterialIssues.AsNoTracking() on line.IssueId equals issue.Id
                          where orderIds.Contains(issue.ProductionOrderId)
                          select new KeyAmount { Key = issue.ProductionOrderId, Amount = line.TotalCost })
            .ToListAsync(cancellationToken);
        return rows.GroupBy(r => r.Key).ToDictionary(g => g.Key, g => g.Sum(r => r.Amount));
    }

    private Task<Dictionary<int, decimal>> MaterialCostByJobAsync(IReadOnlyList<int> jobIds,
        CancellationToken cancellationToken) =>
        PrintingMaterialCost.ByJobAsync(_db, jobIds, cancellationToken);
}
