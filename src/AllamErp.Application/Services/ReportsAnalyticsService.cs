using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Entities;
using AllamErp.Domain.Common;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>سطر ربحية أمر: إيراد ناقص خامات وعمالة وهالك، والربح ونسبته، وربح القطعة.</summary>
public sealed record ProfitRow(int OrderId, string OrderNumber, string Customer, string Product, int Qty, decimal Revenue,
    decimal Materials, decimal Labor, decimal Waste, decimal Cost, decimal Profit, decimal? MarginPct,
    decimal ProfitPerPiece, decimal CostPerPiece, string Status, string CostBasis = "actual",
    decimal Undelivered = 0m, decimal CostAfterClose = 0m)
{
    /// <summary>التكلفة مش مسجّلة — الشاشة والتصدير بيعرضوا «غير مسجّلة» بدل صفر.</summary>
    public bool CostUnrecorded => CostBasis == "unrecorded";

    /// <summary>التكلفة فيها جزء تقديري — مش علم تاني، نفس <see cref="CostBasis"/> مقروء بالاسم.</summary>
    public bool CostIncomplete => CostBasis is "estimated" or "unrecorded";
}

public sealed record ProfitabilityReport(DateOnly From, DateOnly To, IReadOnlyList<ProfitRow> Rows,
    decimal Revenue, decimal Cost, decimal Profit, decimal MarginPct,
    // أقسام مربحة موجودة في البرنامج ومش داخلة التقرير — الرقم مايدّعيش الكمال وهو ناقص قسم.
    IReadOnlyList<string>? MissingDepartments = null)
{
    /// <summary>أقسام مش داخلة التقرير — فاضية يعني كل الأقسام داخلة، والشاشة بتسكت ساعتها.</summary>
    public IReadOnlyList<string> Missing => MissingDepartments ?? Array.Empty<string>();
    /// <summary>الصفوف اللي تكلفتها فيها جزء تقديري — الأرقام دي مش نهائية.</summary>
    public IReadOnlyList<ProfitRow> EstimatedCostRows => Rows.Where(r => r.CostIncomplete).ToList();
}

/// <summary>قطعة في اليوم لكل مرحلة، ومقارنتها بالفترة اللي قبلها.</summary>
public sealed record StageProductivityRow(string Stage, int Qty, int Defect, decimal PerDay, decimal PrevPerDay,
    decimal DeltaPct)
{
    public bool IsUp => PerDay >= PrevPerDay;
}

public sealed record WorkerProductivityRow(string Worker, int Qty, int Defect, int Days, decimal PerDay, decimal Wage);

public sealed record ProductivityReport(DateOnly From, DateOnly To, int Days, IReadOnlyList<StageProductivityRow> Stages,
    IReadOnlyList<WorkerProductivityRow> Workers, decimal TotalPerDay, decimal PreviousPerDay, string PreviousLabel);

/// <summary>الهالك: كمية وقيمة وسبب لكل مرحلة، والأسباب اللي بتخسر أكتر مرتبة.</summary>
public sealed record WasteStageRow(string Stage, int Qty, decimal Value);

public sealed record WasteReasonRow(string Reason, string Stage, int Qty, decimal Value, decimal Share);

public sealed record WasteReport(DateOnly From, DateOnly To, IReadOnlyList<WasteStageRow> Stages,
    IReadOnlyList<WasteReasonRow> Reasons, int TotalQty, decimal TotalValue);

/// <summary>صنف راكد مالوش حركة، وسرعة حركة الأصناف التانية.</summary>
public sealed record IdleItemRow(string Sku, string Name, decimal Qty, decimal UnitCost, decimal Value,
    string LastMovement, int DaysIdle);

public sealed record FastItemRow(string Sku, string Name, decimal QtyOut, decimal Value, int Movements);

/// <summary>نقطة في اتجاه الهالك الشهري.</summary>
public sealed record WasteTrendPoint(string MonthLabel, decimal Value, int Qty);

/// <summary>
/// تقرير المخزون الراكد. الحقول الأخيرة حقائق عن الحركة نفسها، مش أرقام تقرير:
/// من غيرها الشاشتين الفاضيتين بيقولوا سببين متناقضين في نفس اللحظة.
/// </summary>
public sealed record IdleStockReport(DateOnly Today, IReadOnlyList<IdleItemRow> Idle60, IReadOnlyList<IdleItemRow> Idle90,
    decimal IdleValue, IReadOnlyList<FastItemRow> Fast,
    int ItemsWithStock = 0, DateOnly? LastMovement = null, DateOnly? LastOutMovement = null)
{
    /// <summary>آخر حركة على أي صنف كانت قبل ٣٠ يوم — يعني «مفيش سريع» مش معناه «مفيش حركة».</summary>
    public bool NoMovementInLast30Days =>
        LastMovement is null || Today.DayNumber - LastMovement.Value.DayNumber > 30;
}

/// <summary>سطر مقارنة فترتين على نفس البند.</summary>
public sealed record ComparisonRow(string Label, decimal First, decimal Second, decimal Diff, decimal DiffPct);

public sealed record PeriodComparison(string Level, DateOnly FirstFrom, DateOnly FirstTo, DateOnly SecondFrom,
    DateOnly SecondTo, IReadOnlyList<ComparisonRow> Rows, decimal FirstTotal, decimal SecondTotal);

/// <summary>مشكلة طباعة أو مرتجع لعميل وتصميم، ومعدل التكرار.</summary>
public sealed record QualityIssueRow(DateOnly Date, string Customer, string Design, string IssueType, int Qty,
    decimal Cost, string Reason);

public sealed record QualityCustomerRow(string Customer, int Issues, int Qty, decimal Cost, decimal Invoiced,
    decimal Returned, decimal ReturnRate);

public sealed record QualityReport(DateOnly From, DateOnly To, IReadOnlyList<QualityIssueRow> Issues,
    IReadOnlyList<QualityCustomerRow> Customers, int TotalIssues, int TotalQty, decimal TotalCost, int ProducedQty)
{
    /// <summary>بند ١٨٣: مؤشر موحد — كام قطعة عيب لكل ١٠٠٠ قطعة منتجة في الفترة.</summary>
    public decimal DefectsPer1000 => ProducedQty > 0 ? RoundingPolicy.Percent(TotalQty * 1000m / ProducedQty) : 0m;
}

public sealed record CustomerStatementRow(DateOnly Date, string Document, string Kind, decimal Debit, decimal Credit,
    decimal Balance);

/// <summary>رصيد شهر واحد في كشف العميل: أول الشهر، حركته، وآخر الشهر.</summary>
public sealed record CustomerMonthlyBalance(string Month, decimal Opening, decimal Invoiced, decimal Collected,
    decimal Credited, decimal Closing)
{
    /// <summary>فرق الشهر = آخر الشهر − أول الشهر.</summary>
    public decimal Change => Closing - Opening;
}

/// <summary>أرصدة العميل شهر بشهر + هل الملخص الشهري مبني (لو لأ، الأرقام محسوبة من التفصيلي).</summary>
public sealed record CustomerMonthlyBalances(IReadOnlyList<CustomerMonthlyBalance> Rows, bool SummaryBuilt);

public sealed record CustomerStatement(int CustomerId, string Customer, string Phone, string Address,
    decimal Balance, decimal CreditBalance, DateOnly From, DateOnly To, IReadOnlyList<CustomerStatementRow> Rows,
    decimal TotalDebit, decimal TotalCredit);

/// <summary>تقرير واحد جاهز للتصدير: أعمدة وصفوف وملخص.</summary>
public sealed record ReportTable(string Title, string Subtitle, IReadOnlyList<string> Columns,
    IReadOnlyList<IReadOnlyList<string>> Rows, IReadOnlyList<string> Summary);

/// <summary>
/// تقارير التحليل: الربحية، إنتاجية الورشة، الهالك، المخزون الراكد، مقارنة الفترات،
/// الجودة والمرتجعات، وكشف حساب العميل. كل رقم بيتحسب من قاعدة البيانات نفسها.
/// </summary>
public sealed class ReportsAnalyticsService
{
    private readonly IInsightsDbContext _db;
    private readonly IClock _clock;

    public ReportsAnalyticsService(IInsightsDbContext db, IClock clock)
    {
        _db = db;
        _clock = clock;
    }

    /// <summary>ربحية الأمر والقطعة: إيراد ناقص خامات وعمالة وهالك.</summary>
    public async Task<ProfitabilityReport> ProfitabilityAsync(DateOnly from, DateOnly to,
        CancellationToken cancellationToken = default)
    {
        // اسم «from» محجوز في صيغة الاستعلام (query syntax) فبنستخدم أسماء محلية جواها.
        var start = from;
        var end = to;
        var orders = await _db.ProductionOrders.AsNoTracking()
            .Where(o => !o.IsDeleted && o.OrderDate >= start && o.OrderDate <= end)
            .Select(o => new { o.Id, o.OrderNumber, o.CustomerId, o.ProductName, o.Qty, o.SalePrice, o.Status,
                o.Department, o.ActualCost })
            .ToListAsync(cancellationToken);

        // كل التجميعات بقت في قاعدة البيانات. قبل كده كانت كل خامات الفترة وكل سجل الإنتاج
        // بتتحمّل في الذاكرة، وبعدها لكل أمر بنلف على القايمة كلها (O(أوامر × سطور)):
        // ١٢ ألف أمر = ١٣.٥ ثانية، و٦٠ ألف أمر = ساعات. دلوقتي أربع استعلامات مجمّعة ولف واحد.
        var delivered = await (
            from d in _db.DeliveryNotes
            join o in _db.ProductionOrders on d.ProductionOrderId equals o.Id
            where !o.IsDeleted && o.OrderDate >= start && o.OrderDate <= end
            group d.Qty by d.ProductionOrderId into g
            select new { OrderId = g.Key, Qty = g.Sum() }).ToDictionaryAsync(x => x.OrderId, x => x.Qty, cancellationToken);

        var materials = await (
            from m in _db.MaterialIssues
            join l in _db.MaterialIssueLines on m.Id equals l.IssueId
            join o in _db.ProductionOrders on m.ProductionOrderId equals o.Id
            where !o.IsDeleted && o.OrderDate >= start && o.OrderDate <= end
            group l.TotalCost by m.ProductionOrderId into g
            select new { OrderId = g.Key, Cost = g.Sum() }).ToDictionaryAsync(x => x.OrderId, x => x.Cost, cancellationToken);

        var labor = await (
            from l in _db.ProductionLogs
            join o in _db.ProductionOrders on l.ProductionOrderId equals o.Id
            where !o.IsDeleted && o.OrderDate >= start && o.OrderDate <= end
            group l.Wage by l.ProductionOrderId into g
            select new { OrderId = g.Key, Wage = g.Sum() }).ToDictionaryAsync(x => x.OrderId, x => x.Wage, cancellationToken);

        var waste = await _db.WasteLogs
            .Where(w => w.ProductionOrderId != null && _db.ProductionOrders.Any(o =>
                o.Id == w.ProductionOrderId && !o.IsDeleted && o.OrderDate >= start && o.OrderDate <= end))
            .GroupBy(w => w.ProductionOrderId)
            .Select(g => new { OrderId = g.Key, Cost = g.Sum(x => x.CostValue) })
            .ToDictionaryAsync(x => x.OrderId ?? 0, x => x.Cost, cancellationToken);

        var customers = await _db.Customers.AsNoTracking()
            .ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);

        // أوامر الطباعة في الفترة: المربوطة بأمر إنتاج بتتجمّع على أمرها (FIN-02: التكلفة مرة واحدة)،
        // والمستقلة بتظهر في التقرير كصفوف لوحدها — قبل كده مكانت بتظهر خالص والرقم الشهري ناقصها.
        var utcFrom = LocalDayRange.StartUtc(start);
        var utcTo = LocalDayRange.EndUtcInclusive(end);
        var printingJobs = await _db.PrintingJobs.AsNoTracking()
            .Where(j => !j.IsDeleted && j.CreatedAt >= utcFrom && j.CreatedAt <= utcTo)
            .Select(j => new
            {
                j.Id, j.JobNumber, j.DesignName, j.CustomerId, j.QtyRequired, j.QtyPrinted,
                j.SalePricePerPiece, j.ProductionOrderId, j.Status, j.Department
            })
            .ToListAsync(cancellationToken);

        // التعريف الواحد للتكلفة — نفس اللي شاشة ربحية الأمر وتقرير ربحية السلك بيقراوا منه.
        var jobCosts = await new PrintingJobCostService(_db)
            .ComputeAsync(printingJobs.Select(j => j.Id).ToList(), cancellationToken);

        // أوامر DTF في جدولها المستقل — مالهاش أمر إنتاج ولا PrintingJob، فكانت غايبة عن التقرير
        // بالكامل: إيرادها وتكلفتها الاتنين. الرقم كان بيدّعي إنه ربح الفترة وهو ناقص قسم.
        var dtfOrders = await _db.DtfOrders.AsNoTracking()
            .Where(o => !o.IsDeleted && o.OrderDate >= start && o.OrderDate <= end
                        && o.Status != DtfStatus.Cancelled && o.Status != DtfStatus.Draft)
            .Select(o => new
            {
                o.Id, o.OrderNumber, o.CustomerId, o.JobName, o.QtyRequired, o.QtyProduced,
                o.SellingPriceTotal, o.Status, o.ProductionOrderId
            })
            .ToListAsync(cancellationToken);

        // أمر DTF بيبقى له أمر إنتاج مربوط لما الأجر بيتسجل (DtfProductionOrderLinker). أمر الإنتاج
        // ده بيظهر لوحده في التقرير من ProductionOrders بإيراد = سعر الأمر — فلو صف أمر DTF اتضاف
        // من غير ما نستبعد المربوط، إيراد DTF وتكلفته بيتحسبوا مرتين. صف أمر DTF هو المصدر الوحيد.
        var dtfLinkedOrderIds = dtfOrders.Where(o => o.ProductionOrderId is not null)
            .Select(o => o.ProductionOrderId!.Value)
            .Distinct()
            .ToList();
        if (dtfLinkedOrderIds.Count > 0)
            orders = orders.Where(o => !dtfLinkedOrderIds.Contains(o.Id)).ToList();

        // السبليميشن نفس الحكاية: جدول مستقل، ونفس خطر الحساب المزدوج لو الأمر اتعمله أمر إنتاج مربوط.
        var subOrders = await _db.SublimationOrders.AsNoTracking()
            .Where(o => !o.IsDeleted && o.OrderDate >= start && o.OrderDate <= end
                        && o.Status != SublimationStatus.Cancelled && o.Status != SublimationStatus.Draft)
            .Select(o => new
            {
                o.Id, o.OrderNumber, o.CustomerId, o.DesignName, o.FabricMetres, o.Revenue,
                o.MaterialsCost, o.LabourCost, o.WasteCost, o.ExpensesCost, o.Status, o.ProductionOrderId
            })
            .ToListAsync(cancellationToken);

        var subLinkedOrderIds = subOrders.Where(o => o.ProductionOrderId is not null)
            .Select(o => o.ProductionOrderId!.Value)
            .Distinct()
            .ToList();
        if (subLinkedOrderIds.Count > 0)
            orders = orders.Where(o => !subLinkedOrderIds.Contains(o.Id)).ToList();

        var dtfCostLines = await (from line in _db.DtfOrderCostLines
                                  join o in _db.DtfOrders on line.OrderId equals o.Id
                                  where !o.IsDeleted && o.OrderDate >= start && o.OrderDate <= end
                                        && o.Status != DtfStatus.Cancelled && o.Status != DtfStatus.Draft
                                  select new { line.OrderId, line.Category, line.Amount })
            .ToListAsync(cancellationToken);

        // الأقسام اللي التقرير شافها فعلًا — اللي مش هنا بيتكتب على الشاشة بدل ما الرقم يدّعي الكمال.
        var coveredDepartments = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var order in orders) coveredDepartments.Add(Departments.Normalize(order.Department));

        var rows = new List<ProfitRow>(orders.Count);
        foreach (var order in orders)
        {
            var deliveredQty = delivered.TryGetValue(order.Id, out var shipped) ? shipped : 0;
            // الإيراد على المسلّم بس: أمر لسه ما اتسلّمش إيراده صفر، والفرق بيظهر في «لسه ما اتسلّمش».
            var billedQty = deliveredQty;
            var materialsCost = RoundingPolicy.Money(materials.TryGetValue(order.Id, out var material) ? material : 0m);
            var laborCost = RoundingPolicy.Money(labor.TryGetValue(order.Id, out var wage) ? wage : 0m);
            var wasteCost = RoundingPolicy.Money(waste.TryGetValue(order.Id, out var lost) ? lost : 0m);
            var linkedJobs = printingJobs.Where(j => j.ProductionOrderId == order.Id && jobCosts.ContainsKey(j.Id)).ToList();
            // العمالة اللي اتنسبت لشغلانة طباعة بتتحسب في حصتها (linkedCost تحت) — فبتتشال من
            // أجر الأمر نفسه عشان مفيش سجل يتعدّد مرتين.
            var jobLabour = RoundingPolicy.Money(linkedJobs.Sum(j =>
                jobCosts[j.Id].Labour - jobCosts[j.Id].LinkedOrderLabour));
            laborCost = Math.Max(0m, laborCost - jobLabour);
            // حصة الشغلانة المربوطة = التعريف الواحد ناقص أجور مراحل أمر الإنتاج، لأن الأجور دي
            // داخلة أصلاً في laborCost فوق — جمع الاتنين كان بيضخّم التكلفة ٣٠٠ على كل أمر مربوط.
            var linkedCost = RoundingPolicy.Money(linkedJobs.Sum(j =>
                PrintingJobCostService.OrderShare(jobCosts[j.Id])));
            var incomplete = linkedJobs.Any(j =>
                !jobCosts[j.Id].MaterialsActual || !jobCosts[j.Id].LaborRecorded);
            var componentsCost = RoundingPolicy.Money(materialsCost + laborCost + wasteCost + linkedCost);
            // التعريف الواحد: المقفول يقرا ActualCost، والمفتوح يقرا المكوّنات — نفس اللي الكارت بيقراه.
            var figure = ProfitMath.ForOrder(order.SalePrice, deliveredQty, order.Qty, componentsCost,
                order.ActualCost, string.Equals(order.Status, ProductionService.ClosedStatus,
                    StringComparison.OrdinalIgnoreCase));
            var revenue = RoundingPolicy.Money(figure.Revenue);
            var cost = RoundingPolicy.Money(figure.Cost);
            var profit = RoundingPolicy.Money(figure.Profit);
            // تكلفة مش مسجّلة = هامش مش معروف («—»)، مش ١٠٠٪. نفس قاعدة DepartmentOrderSources.
            var margin = figure.MarginPct;
            var pieces = Math.Max(1, billedQty);

            // تكلفة صفر على أمر ليه إيراد مش تكلفة حقيقية: مفيش صرف خامات ولا أجور ولا هالك مسجّلين،
            // فالهامش بيطلع ١٠٠٪ والربح = الإيراد. بنعلّم الصف «unrecorded» عشان الشاشة والتصدير
            // ينبّهوا بدل ما يعرضوا رقم نهائي مضلّل (نفس قاعدة التكلفة التقديرية في أوامر الأقسام).
            // الأساس من التعريف الواحد: صفر تكلفة = غير مسجّل، وأمر لسه شغال = تقديري.
            // قبل كده الأمر المفتوح كان بيتعرض «فعلي» وهو لسه ما اتقفلش.
            var costBasis = figure.Basis switch
            {
                ProfitBasis.Unrecorded => "unrecorded",
                ProfitBasis.Estimated => "estimated",
                _ => "actual"
            };
            // صف من غير إيراد ومن غير تكلفة مش بيع ومش أمر شغال: بيشوّش التقرير بصفر.
            if (revenue == 0m && cost == 0m) continue;

            rows.Add(new ProfitRow(order.Id, order.OrderNumber,
                customers.TryGetValue(order.CustomerId, out var name) ? name : "عميل",
                string.IsNullOrWhiteSpace(order.ProductName) ? "بدون صنف" : order.ProductName!,
                billedQty, revenue, materialsCost, laborCost, wasteCost, cost, profit, margin,
                RoundingPolicy.Money(profit / pieces), RoundingPolicy.Money(cost / pieces), order.Status, costBasis,
                RoundingPolicy.Money(figure.Undelivered), RoundingPolicy.Money(figure.CostAfterClose)));
        }

        // أوامر DTF: نفس تعريف OrderActualCostAsync — الصرف الفعلي لو موجود وإلا التقديري،
        // والعمالة والمصاريف المباشرة والهالك من بنود التكلفة.
        // العمالة من نفس دالة أرباح الأقسام (DtfLabour): أجر مسجّل → الفعلي، مفيش → التقديري.
        var dtfLabourFigures = await DtfLabour.ByOrderAsync(_db,
            dtfOrders.Select(o => (o.Id, o.ProductionOrderId)).ToList(), start, end, cancellationToken);

        foreach (var order in dtfOrders)
        {
            var orderLines = dtfCostLines.Where(l => l.OrderId == order.Id).ToList();
            decimal SumOf(params string[] categories)
            {
                var set = categories.ToHashSet(StringComparer.Ordinal);
                return orderLines.Where(l => set.Contains(l.Category)).Sum(l => l.Amount);
            }

            var actualMaterials = SumOf(DtfCostCategory.MaterialIssue);
            var estimatedMaterials = SumOf(DtfCostCategory.Materials);
            var dtfMaterials = RoundingPolicy.Money(actualMaterials > 0m ? actualMaterials : estimatedMaterials);
            var labourFigure = dtfLabourFigures.TryGetValue(order.Id, out var figure)
                ? figure
                : new DtfLabourFigure(0m, DtfLabourFigure.None);
            var dtfLabor = RoundingPolicy.Money(labourFigure.Amount);
            var dtfWaste = RoundingPolicy.Money(SumOf(DtfCostCategory.Waste));
            var dtfExpenses = RoundingPolicy.Money(SumOf(DtfCostCategory.Electricity, DtfCostCategory.Maintenance,
                DtfCostCategory.Machine, DtfCostCategory.Rent));
            var dtfCost = RoundingPolicy.Money(dtfMaterials + dtfLabor + dtfWaste + dtfExpenses);
            var dtfQty = order.QtyProduced > 0 ? order.QtyProduced : order.QtyRequired;
            var dtfRevenue = RoundingPolicy.Money(order.SellingPriceTotal);
            var dtfProfit = RoundingPolicy.Money(dtfRevenue - dtfCost);
            var dtfMargin = MarginMath.MarginPct(dtfRevenue, dtfCost, costRecorded: dtfCost > 0m);
            var dtfPieces = Math.Max(1, dtfQty);
            // «تقديري» مش «فعلي»: الصرف التقديري بيتعلّم عشان الشاشة تنبّه زي أي تكلفة ناقصة.
            var dtfBasis = dtfRevenue > 0m && dtfCost == 0m
                ? "unrecorded"
                : actualMaterials <= 0m && estimatedMaterials > 0m
                  || labourFigure.Source == DtfLabourFigure.Estimated
                    ? "estimated"
                    : "actual";

            rows.Add(new ProfitRow(order.Id, order.OrderNumber,
                customers.TryGetValue(order.CustomerId, out var dtfCustomer) ? dtfCustomer : "عميل",
                string.IsNullOrWhiteSpace(order.JobName) ? "DTF" : order.JobName!,
                dtfQty, dtfRevenue, dtfMaterials, dtfLabor, dtfWaste, dtfCost, dtfProfit, dtfMargin,
                RoundingPolicy.Money(dtfProfit / dtfPieces), RoundingPolicy.Money(dtfCost / dtfPieces),
                order.Status, dtfBasis));
            coveredDepartments.Add(Departments.Dtf);
        }

        // أوامر السبليميشن: الأرقام من الأمر نفسه (مواد/عمالة/هالك/مصاريف محفوظة عليه).
        foreach (var order in subOrders)
        {
            var subMaterials = RoundingPolicy.Money(order.MaterialsCost);
            var subLabour = RoundingPolicy.Money(order.LabourCost);
            var subWaste = RoundingPolicy.Money(order.WasteCost);
            var subExpenses = RoundingPolicy.Money(order.ExpensesCost);
            var subCost = RoundingPolicy.Money(subMaterials + subLabour + subWaste + subExpenses);
            var subRevenue = RoundingPolicy.Money(order.Revenue);
            var subProfit = RoundingPolicy.Money(subRevenue - subCost);
            var subMargin = MarginMath.MarginPct(subRevenue, subCost, costRecorded: subCost > 0m);
            // الوحدة في السبليميشن متر مش قطعة — بنعرض الأمتار زي ما الشاشة بتعمل.
            var subMetres = Math.Max(1m, order.FabricMetres);
            var subBasis = subRevenue > 0m && subCost == 0m ? "unrecorded" : "actual";

            rows.Add(new ProfitRow(order.Id, order.OrderNumber,
                customers.TryGetValue(order.CustomerId, out var subCustomer) ? subCustomer : "عميل",
                string.IsNullOrWhiteSpace(order.DesignName) ? "سبليميشن" : order.DesignName!,
                (int)Math.Round(subMetres), subRevenue, subMaterials, subLabour, subWaste, subCost, subProfit,
                subMargin, RoundingPolicy.Money(subProfit / subMetres), RoundingPolicy.Money(subCost / subMetres),
                order.Status, subBasis));
            coveredDepartments.Add(Departments.Sub);
        }

        // أوامر الطباعة المستقلة (مالهاش أمر إنتاج) بقت صفوف لوحدها — كانت مش ظاهرة في التقرير خالص.
        foreach (var job in printingJobs.Where(j => j.ProductionOrderId is null))
        {
            if (!jobCosts.TryGetValue(job.Id, out var jobCost)) continue;

            var effective = job.QtyPrinted > 0 ? job.QtyPrinted : job.QtyRequired;
            var revenue = PrintingCostingService.AmountDue(job.SalePricePerPiece, job.QtyRequired, job.QtyPrinted);
            var profit = RoundingPolicy.Money(revenue - jobCost.Total);
            var margin = MarginMath.MarginPct(revenue, jobCost.Total, costRecorded: jobCost.Total > 0m);
            var pieces = Math.Max(1, effective);

            rows.Add(new ProfitRow(job.Id, job.JobNumber,
                customers.TryGetValue(job.CustomerId, out var jobCustomer) ? jobCustomer : "عميل",
                string.IsNullOrWhiteSpace(job.DesignName) ? "طباعة" : job.DesignName!,
                effective, revenue, jobCost.Materials, jobCost.Labour, jobCost.Waste, jobCost.Total, profit, margin,
                RoundingPolicy.Money(profit / pieces), RoundingPolicy.Money(jobCost.Total / pieces), job.Status,
                !jobCost.MaterialsActual || !jobCost.LaborRecorded ? "estimated" : "actual"));
        }

        var totalRevenue = RoundingPolicy.Money(rows.Sum(r => r.Revenue));
        var totalCost = RoundingPolicy.Money(rows.Sum(r => r.Cost));
        var totalProfit = RoundingPolicy.Money(totalRevenue - totalCost);
        foreach (var job in printingJobs) coveredDepartments.Add(Departments.Normalize(job.Department));

        // الأقسام اللي مالهاش ولا صف في التقرير — بتتكتب على الشاشة، وبتختفي لوحدها لما كل
        // الأقسام تدخل. صف بيقول «مفيش ناقص» للأبد بيبقى ضوضاء والناس بتتعلم تتجاهله.
        var missingDepartments = Departments.ProfitCenters
            .Where(d => !coveredDepartments.Contains(d))
            .Select(Departments.TitleAr)
            .ToList();

        return new ProfitabilityReport(from, to, rows.OrderBy(r => r.MarginPct).ToList(), totalRevenue, totalCost,
            totalProfit, totalRevenue > 0m ? RoundingPolicy.Percent(totalProfit / totalRevenue * 100m) : 0m,
            missingDepartments);
    }

    /// <summary>إنتاجية الورشة: قطعة في اليوم لكل مرحلة وعامل، والمقارنة بالفترة اللي قبلها.</summary>
    public async Task<ProductivityReport> ProductivityAsync(DateOnly from, DateOnly to,
        CancellationToken cancellationToken = default)
    {
        var days = Math.Max(1, to.DayNumber - from.DayNumber + 1);
        var previousTo = from.AddDays(-1);
        var previousFrom = previousTo.AddDays(-(days - 1));

        // التجميع في قاعدة البيانات: قبل كده كل سجلات الفترة والفترة السابقة كانت بتتحمّل
        // في الذاكرة وبعدها بتتجمّع باللف — على ٦٠٠ ألف سجل كانت بتاخد ثواني وذاكرة كبيرة.
        var stages = await _db.ProductionLogs.AsNoTracking()
            .Where(l => l.WorkDate >= from && l.WorkDate <= to)
            .GroupBy(l => l.StageId)
            .Select(g => new
            {
                StageId = g.Key,
                Qty = g.Sum(x => x.QtyGood),
                Defect = g.Sum(x => x.QtyDefect)
            })
            .ToListAsync(cancellationToken);

        var previous = await _db.ProductionLogs.AsNoTracking()
            .Where(l => l.WorkDate >= previousFrom && l.WorkDate <= previousTo)
            .GroupBy(l => l.StageId)
            .Select(g => new { StageId = g.Key, Qty = g.Sum(x => x.QtyGood) })
            .ToDictionaryAsync(x => x.StageId ?? 0, x => x.Qty, cancellationToken);

        var workers = await _db.ProductionLogs.AsNoTracking()
            .Where(l => l.WorkDate >= from && l.WorkDate <= to)
            .GroupBy(l => l.EmployeeId)
            .Select(g => new
            {
                EmployeeId = g.Key,
                Qty = g.Sum(x => x.QtyGood),
                Defect = g.Sum(x => x.QtyDefect),
                Days = g.Select(x => x.WorkDate).Distinct().Count(),
                Wage = g.Sum(x => x.Wage)
            })
            .ToListAsync(cancellationToken);

        var stageNames = await _db.ProductionStages.AsNoTracking()
            .ToDictionaryAsync(s => s.Id, s => s.Name, cancellationToken);
        var employees = await _db.Employees.AsNoTracking()
            .ToDictionaryAsync(e => e.Id, e => e.FullName, cancellationToken);

        var stageRows = stages
            .Select(row =>
            {
                var prevQty = previous.TryGetValue(row.StageId ?? 0, out var value) ? value : 0;
                var perDay = Math.Round((decimal)row.Qty / days, 1, MidpointRounding.AwayFromZero);
                var prevPerDay = Math.Round((decimal)prevQty / days, 1, MidpointRounding.AwayFromZero);
                var delta = prevPerDay > 0m
                    ? Math.Round((perDay - prevPerDay) / prevPerDay * 100m, 1, MidpointRounding.AwayFromZero)
                    : perDay > 0m ? 100m : 0m;
                var name = row.StageId is { } id && stageNames.TryGetValue(id, out var stage) ? stage : "بدون مرحلة";
                return new StageProductivityRow(name, row.Qty, row.Defect, perDay, prevPerDay, delta);
            })
            .OrderByDescending(r => r.PerDay)
            .ToList();

        var workerRows = workers
            .Select(row =>
            {
                var name = row.EmployeeId is { } id && employees.TryGetValue(id, out var worker) ? worker : "بدون عامل";
                return new WorkerProductivityRow(name, row.Qty, row.Defect, row.Days,
                    Math.Round((decimal)row.Qty / Math.Max(1, row.Days), 1, MidpointRounding.AwayFromZero),
                    RoundingPolicy.Money(row.Wage));
            })
            .OrderByDescending(r => r.PerDay)
            .ToList();

        var totalGood = stages.Sum(x => x.Qty);
        var previousGood = previous.Values.Sum();
        var totalPerDay = Math.Round((decimal)totalGood / days, 1, MidpointRounding.AwayFromZero);
        var previousPerDay = Math.Round((decimal)previousGood / days, 1, MidpointRounding.AwayFromZero);

        return new ProductivityReport(from, to, days, stageRows, workerRows, totalPerDay, previousPerDay,
            $"{previousFrom:dd/MM} — {previousTo:dd/MM}");
    }

    /// <summary>تقرير الهالك: الكمية والقيمة والسبب لكل مرحلة.</summary>
    public async Task<WasteReport> WasteAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken = default)
    {
        // التجميع في قاعدة البيانات بدل تحميل كل سطور الهالك والعيوب في الذاكرة.
        var waste = await _db.WasteLogs.AsNoTracking()
            .Where(w => w.WorkDate >= from && w.WorkDate <= to)
            .GroupBy(w => new { w.StageId, w.Reason })
            .Select(g => new
            {
                g.Key.StageId,
                g.Key.Reason,
                Qty = g.Sum(x => x.Qty),
                Value = g.Sum(x => x.CostValue)
            })
            .ToListAsync(cancellationToken);

        var defects = await _db.ProductionLogs.AsNoTracking()
            .Where(l => l.WorkDate >= from && l.WorkDate <= to && l.QtyDefect > 0)
            .GroupBy(l => new { l.StageId, l.DefectReason })
            .Select(g => new
            {
                g.Key.StageId,
                g.Key.DefectReason,
                Qty = g.Sum(x => x.QtyDefect),
                Value = g.Sum(x => x.QtyDefect * x.PieceRate / 1m)
            })
            .ToListAsync(cancellationToken);

        var stages = await _db.ProductionStages.AsNoTracking()
            .ToDictionaryAsync(s => s.Id, s => s.Name, cancellationToken);
        string StageName(int? id) => id is { } value && stages.TryGetValue(value, out var name) ? name : "بدون مرحلة";

        var byStage = waste
            .GroupBy(w => StageName(w.StageId))
            .Select(g => new WasteStageRow(g.Key, g.Sum(x => x.Qty), RoundingPolicy.Money(g.Sum(x => x.Value))))
            .Concat(defects
                .GroupBy(d => StageName(d.StageId))
                .Where(g => waste.All(w => StageName(w.StageId) != g.Key))
                .Select(g => new WasteStageRow(g.Key, g.Sum(x => x.Qty), RoundingPolicy.Money(g.Sum(x => x.Value)))))
            .OrderByDescending(r => r.Value)
            .ToList();

        var totalQty = byStage.Sum(r => r.Qty);
        var totalValue = byStage.Sum(r => r.Value);

        var reasons = waste
            .Where(w => !string.IsNullOrWhiteSpace(w.Reason))
            .GroupBy(w => new { Reason = w.Reason!, Stage = StageName(w.StageId) })
            .Select(g =>
            {
                var value = RoundingPolicy.Money(g.Sum(x => x.Value));
                return new WasteReasonRow(g.Key.Reason, g.Key.Stage, g.Sum(x => x.Qty), value,
                    totalValue > 0m ? RoundingPolicy.Percent(value / totalValue * 100m) : 0m);
            })
            .Concat(defects
                .Where(d => !string.IsNullOrWhiteSpace(d.DefectReason))
                .GroupBy(d => new { Reason = d.DefectReason!, Stage = StageName(d.StageId) })
                .Select(g =>
                {
                    var value = RoundingPolicy.Money(g.Sum(x => x.Value));
                    return new WasteReasonRow(g.Key.Reason, g.Key.Stage, g.Sum(x => x.Qty), value,
                        totalValue > 0m ? RoundingPolicy.Percent(value / totalValue * 100m) : 0m);
                }))
            .OrderByDescending(r => r.Value)
            .ToList();

        // الجدول بيعرض ٢٠ سطر كحد أقصى. قبل كده كان بياخد أكبر ٢٠ سبب ويسيب الباقي،
        // فمجموع الأسباب كان أقل من إجمالي الهالك ومحدش يقدر يفسّر الفرق. دلوقتي أكبر ١٩
        // سبب + سطر «أسباب أخرى» بالباقي، فالمجموع بيساوي الإجمالي مهما كان عدد الأسباب.
        if (reasons.Count > 20)
        {
            var head = reasons.Take(19).ToList();
            var rest = reasons.Skip(19).ToList();
            var restValue = RoundingPolicy.Money(rest.Sum(r => r.Value));
            head.Add(new WasteReasonRow("أسباب أخرى", "متفرقة", rest.Sum(r => r.Qty), restValue,
                totalValue > 0m ? RoundingPolicy.Percent(restValue / totalValue * 100m) : 0m));
            reasons = head;
        }

        return new WasteReport(from, to, byStage, reasons, totalQty, RoundingPolicy.Money(totalValue));
    }

    /// <summary>بند ١٨١: اتجاه الهالك شهريًا — آخر كام شهر لحد الشهر الحالي.</summary>
    public async Task<IReadOnlyList<WasteTrendPoint>> WasteTrendAsync(int months = 6,
        CancellationToken cancellationToken = default)
    {
        months = Math.Clamp(months, 3, 12);
        var today = _clock.Today;
        var start = new DateOnly(today.Year, today.Month, 1).AddMonths(-(months - 1));

        var waste = await _db.WasteLogs
            .Where(w => w.WorkDate >= start && w.WorkDate <= today)
            .Select(w => new { w.WorkDate, w.Qty, w.CostValue })
            .ToListAsync(cancellationToken);

        var defects = await _db.ProductionLogs
            .Where(l => l.WorkDate >= start && l.WorkDate <= today && l.QtyDefect > 0)
            .Select(l => new { l.WorkDate, l.QtyDefect, l.PieceRate })
            .ToListAsync(cancellationToken);

        var points = new List<WasteTrendPoint>();
        for (var i = 0; i < months; i++)
        {
            var monthStart = start.AddMonths(i);
            var monthEnd = monthStart.AddMonths(1).AddDays(-1);
            var value = waste.Where(w => w.WorkDate >= monthStart && w.WorkDate <= monthEnd).Sum(w => w.CostValue)
                        + defects.Where(d => d.WorkDate >= monthStart && d.WorkDate <= monthEnd)
                            .Sum(d => d.QtyDefect * d.PieceRate);
            var qty = waste.Where(w => w.WorkDate >= monthStart && w.WorkDate <= monthEnd).Sum(w => w.Qty)
                      + defects.Where(d => d.WorkDate >= monthStart && d.WorkDate <= monthEnd).Sum(d => d.QtyDefect);

            points.Add(new WasteTrendPoint(monthStart.ToString("MM/yyyy", CultureInfo.InvariantCulture),
                RoundingPolicy.Money(value), qty));
        }

        return points;
    }

    /// <summary>المخزون الراكد: أصناف مالهاش حركة ٦٠ أو ٩٠ يوم وقيمتها، وأسرع الأصناف حركة.</summary>
    public async Task<IdleStockReport> IdleStockAsync(CancellationToken cancellationToken = default)
    {
        var today = _clock.Today;

        // قبل كده كان بيحمّل كل حركات المخزون (مليون صف وزيادة) في الذاكرة ويلف على كل صنف
        // ليدوّر على آخر حركة بتاعته. دلوقتي آخر حركة والرصيد بيتحسبوا في قاعدة البيانات مرة واحدة.
        var balances = await _db.StockBalances.AsNoTracking()
            .GroupBy(b => b.ItemId)
            .Select(g => new { ItemId = g.Key, Qty = g.Sum(x => x.Qty) })
            .ToDictionaryAsync(x => x.ItemId, x => x.Qty, cancellationToken);

        // «راكد» = مفيش **صرف** (حركة بكمية سالبة). التعريف ده هو نفسه اللي في StockAgingAsync
        // و DeadAndFastAsync — قبل كده كل واحد كان بيقيس حاجة تانية، فطلعت ٣ إجابات
        // لنفس السؤال على نفس اليوم: 930,037.50 / 0 / 0. استلام مخزون مش حركة صنف.
        var lastMovement = await _db.StockMovements.AsNoTracking()
            .Where(m => m.Qty < 0m)
            .GroupBy(m => m.ItemId)
            .Select(g => new { ItemId = g.Key, Last = g.Max(x => x.CreatedAt) })
            .ToDictionaryAsync(x => x.ItemId, x => x.Last, cancellationToken);

        var items = await _db.Items.AsNoTracking()
            .Where(i => !i.IsDeleted)
            .Select(i => new { i.Id, i.Sku, i.Name, i.AvgCost })
            .ToListAsync(cancellationToken);

        var idle60 = new List<IdleItemRow>();
        var idle90 = new List<IdleItemRow>();

        foreach (var item in items)
        {
            var qty = balances.TryGetValue(item.Id, out var balance) ? balance : 0m;
            if (qty <= 0m) continue;

            var lastDate = lastMovement.TryGetValue(item.Id, out var last)
                ? DateOnly.FromDateTime(last)
                : (DateOnly?)null;
            var daysIdle = lastDate is null ? 999 : today.DayNumber - lastDate.Value.DayNumber;
            var value = RoundingPolicy.Money(qty * item.AvgCost);
            var row = new IdleItemRow(item.Sku, item.Name, qty, item.AvgCost, value,
                lastDate is null ? "ماصرفش" : lastDate.Value.ToString("dd/MM/yyyy"), daysIdle);

            if (daysIdle >= 90) idle90.Add(row);
            else if (daysIdle >= 60) idle60.Add(row);
        }

        var since = LocalDayRange.StartUtc(today.AddDays(-30));
        var fastRows = await _db.StockMovements.AsNoTracking()
            // نفس تعريف الصرف المستخدم في StockAging و StockReports: كمية سالبة، مش نص النوع.
            .Where(m => m.Qty < 0m && m.CreatedAt >= since)
            .GroupBy(m => m.ItemId)
            .Select(g => new
            {
                ItemId = g.Key,
                Qty = g.Sum(x => x.Qty),
                Value = g.Sum(x => x.TotalCost),
                Count = g.Count()
            })
            // الترتيب في الذاكرة: مجموع الكميات decimal بيتخزّن نص على SQLite.
            .ToListAsync(cancellationToken);
        fastRows = fastRows.OrderByDescending(g => g.Qty).Take(10).ToList();

        var byId = items.ToDictionary(i => i.Id);
        var fast = fastRows.Select(row =>
        {
            var item = byId.TryGetValue(row.ItemId, out var found) ? found : null;
            return new FastItemRow(item?.Sku ?? "—", item?.Name ?? $"صنف #{row.ItemId}", row.Qty,
                RoundingPolicy.Money(row.Value), row.Count);
        }).ToList();

        // حقائق الحركة: الشاشتين الفاضيتين محتاجين يعرفوا الفرق بين «مفيش أصناف راكدة» و«مفيش حركة خالص».
        var lastMovementDate = lastMovement.Count == 0
            ? (DateOnly?)null
            : DateOnly.FromDateTime(lastMovement.Values.Max());
        var lastOutUtc = await _db.StockMovements.AsNoTracking()
            .Where(m => m.Qty < 0m)
            .OrderByDescending(m => m.CreatedAt)
            .Select(m => (DateTime?)m.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);
        var lastOutDate = lastOutUtc is { } lastOut ? DateOnly.FromDateTime(lastOut) : (DateOnly?)null;
        var itemsWithStock = balances.Count(b => b.Value > 0m);

        return new IdleStockReport(today,
            idle60.OrderByDescending(r => r.Value).ToList(),
            idle90.OrderByDescending(r => r.Value).ToList(),
            RoundingPolicy.Money(idle60.Sum(r => r.Value) + idle90.Sum(r => r.Value)),
            fast, itemsWithStock, lastMovementDate, lastOutDate);
    }

    /// <summary>مقارنة فترتين على نفس البنود: قسم، عميل، أو صنف.</summary>
    public async Task<PeriodComparison> CompareAsync(DateOnly firstFrom, DateOnly firstTo, DateOnly secondFrom,
        DateOnly secondTo, string level, CancellationToken cancellationToken = default)
    {
        var levels = await CompareLevelsAsync(firstFrom, firstTo, secondFrom, secondTo,
            new[] { string.IsNullOrWhiteSpace(level) ? "department" : level }, cancellationToken);
        return levels.Values.First();
    }

    /// <summary>
    /// مقارنة فترة بفترة على أكتر من مستوى في نفس التحميل: تقرير «مقارنة الفترات» بيطلب
    /// الأقسام والعملاء مع بعض، وقبل كده كان كل مستوى بيحمّل الـ150 ألف فاتورة من جديد
    /// ويلف على العملاء واحد واحد (O(عملاء × فواتير)) — ١٥.٩ ثانية على ١٠٠×.
    /// </summary>
    public async Task<Dictionary<string, PeriodComparison>> CompareLevelsAsync(DateOnly firstFrom, DateOnly firstTo,
        DateOnly secondFrom, DateOnly secondTo, IReadOnlyCollection<string> requested,
        CancellationToken cancellationToken = default)
    {
        var levels = requested.Select(l => string.IsNullOrWhiteSpace(l) ? "department" : l).Distinct().ToList();

        var invoices = await _db.Invoices.AsNoTracking()
            .Where(i => !i.IsDeleted && i.Status != "cancelled"
                        && ((i.InvoiceDate >= firstFrom && i.InvoiceDate <= firstTo)
                            || (i.InvoiceDate >= secondFrom && i.InvoiceDate <= secondTo)))
            .Select(i => new
            {
                i.Id, i.CustomerId, i.InvoiceDate, i.Total, i.ProductionOrderId, i.PrintingJobId, i.FxRate
            })
            .ToListAsync(cancellationToken);

        var first = invoices.Where(i => i.InvoiceDate >= firstFrom && i.InvoiceDate <= firstTo).ToList();
        var second = invoices.Where(i => i.InvoiceDate >= secondFrom && i.InvoiceDate <= secondTo).ToList();
        var result = new Dictionary<string, PeriodComparison>(StringComparer.Ordinal);

        PeriodComparison Make(string level, List<ComparisonRow> rows) => new(level, firstFrom, firstTo, secondFrom,
            secondTo, rows.OrderByDescending(r => Math.Abs(r.Diff)).ToList(),
            // الإجمالي بيتجمع من الصفوف نفسها. على مستوى «الصنف» الصفوف بتتجمع من بنود الفاتورة
            // بينما الإجمالي كان بيتجمع من إجمالي الفاتورة (بالضريبة والخصم والإضافة)، فالمجموع
            // ماكانش بيساوي الإجمالي في أي فاتورة عليها خصم أو إضافة على مستوى الفاتورة.
            RoundingPolicy.Money(rows.Sum(r => r.First)), RoundingPolicy.Money(rows.Sum(r => r.Second)));

        if (levels.Contains("item"))
        {
            // التجميع في قاعدة البيانات: قبل كده كان لكل صنف بيلف على كل سطور الفواتير مرتين
            // (O(أصناف × سطور))، فمقارنة فترة كبيرة كانت بتقف. دلوقتي استعلامين مجمّعين ودمج في الذاكرة.
            var firstGroups = await (
                from l in _db.InvoiceLines
                join i in _db.Invoices on l.InvoiceId equals i.Id
                where !i.IsDeleted && i.Status != "cancelled"
                      && i.InvoiceDate >= firstFrom && i.InvoiceDate <= firstTo
                group l.Total * (i.FxRate <= 0m ? 1m : i.FxRate) / 1m by new { l.ItemId, l.Description } into g
                select new { g.Key.ItemId, g.Key.Description, Total = g.Sum() }).ToListAsync(cancellationToken);

            var secondGroups = await (
                from l in _db.InvoiceLines
                join i in _db.Invoices on l.InvoiceId equals i.Id
                where !i.IsDeleted && i.Status != "cancelled"
                      && i.InvoiceDate >= secondFrom && i.InvoiceDate <= secondTo
                group l.Total * (i.FxRate <= 0m ? 1m : i.FxRate) / 1m by new { l.ItemId, l.Description } into g
                select new { g.Key.ItemId, g.Key.Description, Total = g.Sum() }).ToListAsync(cancellationToken);

            var itemNames = await _db.Items.AsNoTracking()
                .ToDictionaryAsync(i => i.Id, i => i.Name, cancellationToken);

            string ItemKey(int? itemId, string? description) => itemId is { } id
                ? itemNames.TryGetValue(id, out var name) ? name : $"صنف #{id}"
                : string.IsNullOrWhiteSpace(description) ? "بدون صنف" : description!;

            var totals = new Dictionary<string, decimal[]>(StringComparer.Ordinal);
            foreach (var group in firstGroups)
                totals[ItemKey(group.ItemId, group.Description)] = new[] { group.Total, 0m };

            foreach (var group in secondGroups)
            {
                var key = ItemKey(group.ItemId, group.Description);
                if (totals.TryGetValue(key, out var existing)) existing[1] = group.Total;
                else totals[key] = new[] { 0m, group.Total };
            }

            var rows = new List<ComparisonRow>();
            foreach (var pair in totals.OrderBy(p => p.Key, StringComparer.Ordinal))
                rows.Add(BuildRow(pair.Key, pair.Value[0], pair.Value[1]));
            result["item"] = Make("item", rows);
        }

        if (levels.Contains("customer"))
        {
            var customers = await _db.Customers.AsNoTracking()
                .ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);
            // العملة الأساسية: إجمالي الفاتورة × سعر الصرف. قبل كده فاتورة دولار كانت بتتجمع
            // كأنها جنيه، فمقارنة العملاء بتطلع أرقام مش قابلة للمقارنة.
            var firstByCustomer = first.GroupBy(i => i.CustomerId)
                .ToDictionary(g => g.Key, g => g.Sum(x => x.Total * BaseFx(x.FxRate)));
            var secondByCustomer = second.GroupBy(i => i.CustomerId)
                .ToDictionary(g => g.Key, g => g.Sum(x => x.Total * BaseFx(x.FxRate)));

            var rows = new List<ComparisonRow>();
            foreach (var key in firstByCustomer.Keys.Concat(secondByCustomer.Keys).Distinct())
            {
                rows.Add(BuildRow(customers.TryGetValue(key, out var name) ? name : $"عميل #{key}",
                    firstByCustomer.GetValueOrDefault(key), secondByCustomer.GetValueOrDefault(key)));
            }

            result["customer"] = Make("customer", rows);
        }

        if (levels.Contains("department"))
        {
            // قسم كل أمر: جدول الأوامر نفسه صغير (٦٠ ألف) فبنقراه مرة واحدة. الاستعلام المترابط
            // على الفواتير كان بيلف ٦٠ ألف × ١٥٠ ألف وبيبطّأ التقرير أكتر من الأول.
            var orderDepartments = await _db.ProductionOrders.AsNoTracking()
                .Select(o => new { o.Id, o.Department })
                .ToDictionaryAsync(o => o.Id, o => o.Department, cancellationToken);

            string DepartmentOf(int? orderId, int? jobId) => orderId is { } id
                ? orderDepartments.TryGetValue(id, out var department) ? department : "sewing"
                : jobId is not null ? "printing" : "other";

            var firstByDepartment = first.GroupBy(i => DepartmentOf(i.ProductionOrderId, i.PrintingJobId))
                .ToDictionary(g => g.Key, g => g.Sum(x => x.Total * BaseFx(x.FxRate)));
            var secondByDepartment = second.GroupBy(i => DepartmentOf(i.ProductionOrderId, i.PrintingJobId))
                .ToDictionary(g => g.Key, g => g.Sum(x => x.Total * BaseFx(x.FxRate)));

            var rows = new List<ComparisonRow>();
            foreach (var key in firstByDepartment.Keys.Concat(secondByDepartment.Keys).Distinct())
            {
                var label = key switch
                {
                    "printing" => "الطباعة",
                    "sewing" => "الخياطة",
                    _ => "بدون قسم"
                };
                rows.Add(BuildRow(label, firstByDepartment.GetValueOrDefault(key), secondByDepartment.GetValueOrDefault(key)));
            }

            result["department"] = Make("department", rows);
        }

        return result;
    }

    private static ComparisonRow BuildRow(string label, decimal a, decimal b)
    {
        var diff = RoundingPolicy.Money(a - b);
        var pct = b != 0m ? RoundingPolicy.Percent((a - b) / Math.Abs(b) * 100m) : a != 0m ? 100m : 0m;
        return new ComparisonRow(label, RoundingPolicy.Money(a), RoundingPolicy.Money(b), diff, pct);
    }

    /// <summary>الجودة والمرتجعات: كل مشكلة ومرتجع لكل عميل وتصميم، ومعدل التكرار.</summary>
    public async Task<QualityReport> QualityAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken = default)
    {
        var start = from;
        var end = to;
        var issues = await _db.PrintingQualityIssues.AsNoTracking()
            .Where(i => i.IssueDate >= from && i.IssueDate <= to)
            .Select(i => new { i.JobId, i.IssueDate, i.IssueType, i.Qty, i.Cost, i.Reason })
            .ToListAsync(cancellationToken);

        // الأوامر والعملاء الخاصين بالمشاكل بس. قبل كده كان الاستعلام فيه EXISTS مترابطة على
        // جدول أوامر الطباعة كله (١٥٠ ألف أمر على ١٠٠×) — مقيس: ١٨٬٦٤٩ مللي من أصل ١٨٬٧٠٠
        // زمن التقرير كله. دلوقتي بناخد أرقام الأوامر اللي في المشاكل ونجيبها بمفاتيحها الأساسية
        // على دفعات (حد متغيّرات SQLite ٩٩٩)، فالتكلفة بتبقى بعدد المشاكل مش بعدد الأوامر.
        var issueJobIds = issues.Select(i => i.JobId).Distinct().ToList();
        var jobs = new Dictionary<int, JobLookup>();
        foreach (var chunk in issueJobIds.Chunk(400))
        {
            var ids = chunk.ToList();
            var part = await (
                from j in _db.PrintingJobs.AsNoTracking()
                join c in _db.Customers.AsNoTracking() on j.CustomerId equals c.Id into customers
                from c in customers.DefaultIfEmpty()
                where ids.Contains(j.Id)
                select new JobLookup(j.Id, j.JobNumber, j.DesignName, c == null ? null : c.Name))
                .ToListAsync(cancellationToken);

            foreach (var job in part) jobs[job.Id] = job;
        }

        var customersByName = await _db.Customers.AsNoTracking()
            .Select(c => new { c.Id, c.Name })
            .ToListAsync(cancellationToken);
        var customerIdByName = customersByName
            .GroupBy(c => c.Name)
            .ToDictionary(g => g.Key, g => g.First().Id);

        var rows = new List<QualityIssueRow>(issues.Count);
        foreach (var issue in issues)
        {
            jobs.TryGetValue(issue.JobId, out var job);
            var customerName = job?.CustomerName ?? "عميل";
            rows.Add(new QualityIssueRow(issue.IssueDate, customerName,
                string.IsNullOrWhiteSpace(job?.DesignName) ? job?.JobNumber ?? "—" : job!.DesignName!,
                TranslateIssueType(issue.IssueType), issue.Qty, RoundingPolicy.Money(issue.Cost),
                issue.Reason ?? "—"));
        }

        // طريقة الدوال مش query syntax: `from` و`to` أسماء بارامترات هنا، وجوّه query expression
        // الكلمة `from` محجوزة (CS1525).
        var returns = await _db.CreditNotes.AsNoTracking()
            .Join(_db.Invoices.AsNoTracking(), n => n.InvoiceId, i => i.Id, (n, i) => new { n, i })
            .Where(x => x.n.IssueDate >= from && x.n.IssueDate <= to)
            .GroupBy(x => x.n.CustomerId)
            .Select(g => new
            {
                CustomerId = g.Key,
                Total = g.Sum(x => x.n.Total * (x.i.FxRate <= 0m ? 1m : x.i.FxRate) / 1m)
            })
            .ToDictionaryAsync(x => x.CustomerId, x => x.Total, cancellationToken);

        var invoiced = await _db.Invoices.AsNoTracking()
            .Where(i => !i.IsDeleted && i.Status != "cancelled" && i.InvoiceDate >= from && i.InvoiceDate <= to)
            .GroupBy(i => i.CustomerId)
            .Select(g => new { CustomerId = g.Key, Total = g.Sum(x => x.Total * (x.FxRate <= 0m ? 1m : x.FxRate) / 1m) })
            .ToDictionaryAsync(x => x.CustomerId, x => x.Total, cancellationToken);

        var customerRows = rows
            .GroupBy(r => r.Customer)
            .Select(g =>
            {
                var customerId = customerIdByName.TryGetValue(g.Key, out var id) ? id : 0;
                var billed = invoiced.TryGetValue(customerId, out var invoicedTotal) ? invoicedTotal : 0m;
                var returned = returns.TryGetValue(customerId, out var returnedTotal) ? returnedTotal : 0m;
                return new QualityCustomerRow(g.Key, g.Count(), g.Sum(r => r.Qty), RoundingPolicy.Money(g.Sum(r => r.Cost)),
                    RoundingPolicy.Money(billed), RoundingPolicy.Money(returned),
                    billed > 0m ? RoundingPolicy.Percent(returned / billed * 100m) : 0m);
            })
            .OrderByDescending(r => r.Cost)
            .ToList();

        var produced = await _db.ProductionLogs.AsNoTracking()
            .Where(l => l.WorkDate >= from && l.WorkDate <= to)
            .SumAsync(l => (int?)(l.QtyGood + l.QtyDefect), cancellationToken) ?? 0;

        return new QualityReport(from, to, rows.OrderByDescending(r => r.Date).ToList(), customerRows,
            rows.Count, rows.Sum(r => r.Qty), RoundingPolicy.Money(rows.Sum(r => r.Cost)), produced);
    }

    /// <summary>البيانات اللي تقرير الجودة محتاجها من أمر الطباعة — بتتجاب بمفاتيح الأوامر اللي فيها مشاكل.</summary>
    private sealed record JobLookup(int Id, string JobNumber, string? DesignName, string? CustomerName);

    private static string TranslateIssueType(string type) => type switch
    {
        "print" or "printing" => "مشكلة طباعة",
        "color" or "colour" => "اختلاف لون",
        "fabric" => "عيب قماش",
        "size" => "مقاس",
        _ => type
    };

    /// <summary>كشف حساب عميل: الفواتير والتحصيلات والمرتجعات والرصيد.</summary>
    /// <summary>سعر الصرف المستخدم في القيد: صفر أو أقل معناه عملة أساسية.</summary>
    private static decimal BaseFx(decimal fxRate) => fxRate <= 0m ? 1m : fxRate;

    public async Task<CustomerStatement?> StatementAsync(int customerId, DateOnly from, DateOnly to,
        CancellationToken cancellationToken = default)
    {
        var customer = await _db.Customers.FirstOrDefaultAsync(c => c.Id == customerId, cancellationToken);
        if (customer is null) return null;

        // مراجعة ٢٧/١٢: الرصيد اللي داخل من قبل الفترة لازم يتحسب من حركة ما قبل «من»،
        // مش من الرصيد الافتتاحي الأصلي بس. قبل كده كشف ديسمبر كان بيتجاهل فواتير نوفمبر،
        // وكشف لعميل مالوش رصيد افتتاحي كان بيطلع فاضي خالص رغم إن عليه مديونية.
        var priorInvoices = await _db.Invoices
            .Where(i => !i.IsDeleted && i.Status != "cancelled" && i.CustomerId == customerId
                        && i.InvoiceDate < from)
            .Select(i => new { i.Total, i.FxRate })
            .ToListAsync(cancellationToken);
        var priorPayments = await _db.Vouchers
            .Where(v => v.PartyType == "customer" && v.PartyId == customerId
                        && v.VoucherDate < from && v.VoucherType == "receipt" && v.Status != "cancelled")
            .Select(v => v.Amount)
            .ToListAsync(cancellationToken);
        var priorCredits = await _db.CreditNotes
            .Where(n => n.CustomerId == customerId && n.IssueDate < from && n.Status != "cancelled")
            .Select(n => n.Total)
            .ToListAsync(cancellationToken);

        var broughtForward = RoundingPolicy.Money(customer.OpeningBalance
                                                  + priorInvoices.Sum(i => i.Total * BaseFx(i.FxRate))
                                                  - priorPayments.Sum()
                                                  - priorCredits.Sum());

        var invoices = await _db.Invoices
            .Where(i => !i.IsDeleted && i.Status != "cancelled" && i.CustomerId == customerId
                        && i.InvoiceDate >= from && i.InvoiceDate <= to)
            .Select(i => new { i.InvoiceNumber, i.InvoiceDate, i.Total })
            .ToListAsync(cancellationToken);

        var payments = await _db.Vouchers
            .Where(v => v.PartyType == "customer" && v.PartyId == customerId
                        && v.VoucherDate >= from && v.VoucherDate <= to
                        && v.VoucherType == "receipt" && v.Status != "cancelled")
            .Select(v => new { v.VoucherNumber, v.VoucherDate, v.Amount })
            .ToListAsync(cancellationToken);

        // تحصيلات شاشة الفاتورة (InvoicePayment) مش بتتعمل عليها سندات قبض، فكانت مش ظاهرة في
        // الكشف خالص: العميل يدفع ويبقى رصيده في الكشف زي ما هو. بندخلها كتحصيل بتاريخها.
        var invoicePayments = await _db.InvoicePayments.AsNoTracking()
            .Join(_db.Invoices.AsNoTracking(), payment => payment.InvoiceId, invoice => invoice.Id,
                (payment, invoice) => new { payment, invoice })
            .Where(row => row.invoice.CustomerId == customerId && !row.invoice.IsDeleted
                          && row.payment.PaymentDate >= from && row.payment.PaymentDate <= to)
            .Select(row => new { row.payment.PaymentDate, row.payment.Amount, row.invoice.InvoiceNumber })
            .ToListAsync(cancellationToken);

        var credits = await _db.CreditNotes
            .Where(n => n.CustomerId == customerId && n.IssueDate >= from && n.IssueDate <= to
                        && n.Status != "cancelled")
            .Select(n => new { n.NoteNumber, n.IssueDate, n.Total })
            .ToListAsync(cancellationToken);

        var events = new List<(DateOnly Date, string Document, string Kind, decimal Debit, decimal Credit)>();
        foreach (var invoice in invoices)
            events.Add((invoice.InvoiceDate, invoice.InvoiceNumber, "فاتورة", invoice.Total, 0m));
        foreach (var payment in payments)
            events.Add((payment.VoucherDate, payment.VoucherNumber, "تحصيل", 0m, payment.Amount));
        foreach (var credit in credits)
            events.Add((credit.IssueDate, credit.NoteNumber, "مرتجع", 0m, credit.Total));
        foreach (var payment in invoicePayments)
            events.Add((payment.PaymentDate, payment.InvoiceNumber, "تحصيل", 0m, payment.Amount));

        var ordered = events.OrderBy(e => e.Date).ThenBy(e => e.Document).ToList();
        var rows = new List<CustomerStatementRow>();
        var running = broughtForward;
        if (broughtForward != 0m)
        {
            rows.Add(new CustomerStatementRow(from, "رصيد ما قبل الفترة", "افتتاحي",
                broughtForward > 0m ? broughtForward : 0m, broughtForward < 0m ? -broughtForward : 0m,
                RoundingPolicy.Money(broughtForward)));
        }

        foreach (var item in ordered)
        {
            running += item.Debit - item.Credit;
            rows.Add(new CustomerStatementRow(item.Date, item.Document, item.Kind, item.Debit, item.Credit,
                RoundingPolicy.Money(running)));
        }

        // الرصيد في الترويسة = رصيد آخر الفترة المطلوبة، مش رصيد العميل النهاردة،
        // عشان الكشف يعبّر عن الفترة اللي هو فيها.
        return new CustomerStatement(customer.Id, customer.Name, customer.Phone ?? "—", customer.Address ?? "—",
            RoundingPolicy.Money(running), RoundingPolicy.Money(customer.CreditBalance), from, to, rows,
            RoundingPolicy.Money(ordered.Sum(e => e.Debit)), RoundingPolicy.Money(ordered.Sum(e => e.Credit)));
    }

    /// <summary>
    /// أعمار ديون عميل واحد **بتاريخ محدد**: كل فاتورة بتتحسب بالمتبقي وقتها، مش بالمتبقي النهاردة.
    /// <para>
    /// عيب حقيقي اتصلح: كان بيتحسب من <c>Invoice.PaidAmount</c> وهو رقم جاري بيتحدث لحظة التحصيل
    /// بغض النظر عن تاريخ الدفعة. فدفعة بتاريخ بعد آخر الفترة كانت بتقلّل «المتأخر» في كشف شهر قديم،
    /// والمجموع ماكانش بيساوي رصيد الكشف (فرق ٣٢٬٢٤٠ ج.م في كشف حقيقي).
    /// </para>
    /// <para>
    /// الإشعارات الدائنة بتقلّل المتبقي كمان (بنفس تاريخ إصدارها)، فالنتيجة بتساوي رصيد الكشف
    /// بنفس تعريفه: فواتير − تحصيلات − مرتجعات، لحد التاريخ.
    /// </para>
    /// </summary>
    public async Task<CustomerAgingResult> CustomerAgingAsync(int customerId, DateOnly asOf,
        CancellationToken cancellationToken = default)
    {
        var customer = await _db.Customers.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == customerId, cancellationToken);
        if (customer is null) return CustomerAgingResult.Empty;

        var invoices = await _db.Invoices.AsNoTracking()
            .Where(i => !i.IsDeleted && i.Status != "cancelled" && i.CustomerId == customerId
                        && i.InvoiceDate <= asOf)
            .Select(i => new { i.Id, i.InvoiceNumber, i.InvoiceDate, i.DueDate, i.Total, i.PaidAmount,
                i.BaseTotal, i.FxRate })
            .ToListAsync(cancellationToken);

        var ids = invoices.Select(i => i.Id).ToList();
        var (paidByInvoice, hasPayments) = await InvoicePaymentLedger.ForInvoicesAsync(_db, ids, asOf, cancellationToken);

        var creditedByInvoice = await _db.CreditNotes.AsNoTracking()
            .Where(c => c.CustomerId == customerId && c.Status != "cancelled" && c.IssueDate <= asOf)
            .GroupBy(c => c.InvoiceId)
            .Select(g => new { InvoiceId = g.Key, Total = g.Sum(x => x.Total) })
            .ToDictionaryAsync(x => x.InvoiceId, x => x.Total, cancellationToken);

        var lines = new List<CustomerAgingLine>();
        decimal current = 0m, d30 = 0m, d60 = 0m, d90 = 0m, over = 0m;

        foreach (var invoice in invoices.OrderBy(i => i.InvoiceDate).ThenBy(i => i.Id))
        {
            var paid = InvoicePaymentLedger.PaidFor(invoice.Id, paidByInvoice);
            var credited = creditedByInvoice.TryGetValue(invoice.Id, out var c) ? c : 0m;
            // المتبقي بالعملة الأساسية: التحصيل جاي من الدفاتر بالجنيه، والفاتورة والإشعار
            // ممكن يكونوا بعملة أجنبية — الخلط كان بيطلّع متأخرات غلط.
            var invoiceBase = CurrencyService.BaseOf(invoice.BaseTotal, invoice.Total, invoice.FxRate);
            var creditedBase = CurrencyService.ToBase(credited, invoice.FxRate);
            var remaining = RoundingPolicy.Money(invoiceBase - paid - creditedBase);
            var due = invoice.DueDate ?? invoice.InvoiceDate.AddDays(customer.PaymentTermsDays);
            var days = asOf.DayNumber - due.DayNumber;

            var bucket = days <= 0 ? "current" : days <= 30 ? "d1_30" : days <= 60 ? "d31_60" : days <= 90 ? "d61_90" : "over90";
            switch (bucket)
            {
                case "current": current += remaining; break;
                case "d1_30": d30 += remaining; break;
                case "d31_60": d60 += remaining; break;
                case "d61_90": d90 += remaining; break;
                default: over += remaining; break;
            }

            lines.Add(new CustomerAgingLine(invoice.InvoiceNumber, invoice.InvoiceDate, due,
                RoundingPolicy.Money(invoiceBase), RoundingPolicy.Money(paid), RoundingPolicy.Money(creditedBase),
                remaining, bucket));
        }

        return new CustomerAgingResult(RoundingPolicy.Money(current), RoundingPolicy.Money(d30),
            RoundingPolicy.Money(d60), RoundingPolicy.Money(d90), RoundingPolicy.Money(over), lines);
    }

    /// <summary>
    /// أرصدة العميل شهر بشهر: رصيد أول الشهر، حركة الشهر (فواتير/تحصيل/مرتجعات)، ورصيد آخر الشهر.
    /// بتتقرا من الملخص الشهري (صف واحد لكل شهر) بدل ما تتجمع من كل الفواتير كل مرة.
    /// لو الملخص لسه مااتبناش للعميل، بتحسب من التفصيلي وبترجّع <c>SummaryBuilt = false</c>
    /// عشان الشاشة تقول للمستخدم «اضغط إعادة البناء».
    /// </summary>
    public async Task<CustomerMonthlyBalances> MonthlyBalancesAsync(int customerId, DateOnly from, DateOnly to,
        CancellationToken cancellationToken = default)
    {
        var customer = await _db.Customers.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == customerId, cancellationToken);
        if (customer is null) return new CustomerMonthlyBalances(Array.Empty<CustomerMonthlyBalance>(), true);

        var summary = await _db.MonthlyCustomerBalanceSummaries.AsNoTracking()
            .Where(row => row.CustomerId == customerId)
            .OrderBy(row => row.Month)
            .ToListAsync(cancellationToken);

        var built = summary.Count > 0;
        List<(string Month, decimal Invoiced, decimal Collected, decimal Credited)> months = summary
            .Select(row => (row.Month, row.Invoiced, row.Collected, row.Credited))
            .ToList();

        if (!built)
        {
            var invoices = await _db.Invoices.AsNoTracking()
                .Where(i => !i.IsDeleted && i.Status != "cancelled" && i.CustomerId == customerId)
                .Select(i => new { i.InvoiceDate, i.Total })
                .ToListAsync(cancellationToken);
            var receipts = await _db.Vouchers.AsNoTracking()
                .Where(v => v.PartyType == "customer" && v.PartyId == customerId
                            && v.VoucherType == "receipt" && v.Status != "cancelled")
                .Select(v => new { v.VoucherDate, v.Amount, v.BaseAmount })
                .ToListAsync(cancellationToken);
            var credits = await _db.CreditNotes.AsNoTracking()
                .Where(n => n.CustomerId == customerId && n.Status != "cancelled")
                .Select(n => new { n.IssueDate, n.Total })
                .ToListAsync(cancellationToken);

            var byMonth = new Dictionary<string, (decimal Invoiced, decimal Collected, decimal Credited)>();
            void Add(DateOnly date, decimal invoiced, decimal collected, decimal credited)
            {
                var key = date.ToString("yyyy-MM");
                byMonth.TryGetValue(key, out var current);
                byMonth[key] = (current.Invoiced + invoiced, current.Collected + collected, current.Credited + credited);
            }

            foreach (var invoice in invoices) Add(invoice.InvoiceDate, invoice.Total, 0m, 0m);
            foreach (var receipt in receipts)
                Add(receipt.VoucherDate, 0m, receipt.BaseAmount != 0m ? receipt.BaseAmount : receipt.Amount, 0m);
            foreach (var credit in credits) Add(credit.IssueDate, 0m, 0m, credit.Total);

            months = byMonth.OrderBy(pair => pair.Key)
                .Select(pair => (pair.Key, pair.Value.Invoiced, pair.Value.Collected, pair.Value.Credited))
                .ToList();

        }

        var opening = customer.OpeningBalance;
        var rows = new List<CustomerMonthlyBalance>();
        foreach (var (month, invoiced, collected, credited) in months)
        {
            var closing = RoundingPolicy.Money(opening + invoiced - collected - credited);
            var monthStart = DateOnly.ParseExact(month + "-01", "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            var monthEnd = monthStart.AddMonths(1).AddDays(-1);
            if (monthEnd >= from && monthStart <= to)
                rows.Add(new CustomerMonthlyBalance(month, RoundingPolicy.Money(opening), RoundingPolicy.Money(invoiced),
                    RoundingPolicy.Money(collected), RoundingPolicy.Money(credited), closing));

            opening = closing;
        }

        return new CustomerMonthlyBalances(rows, built);
    }

    public async Task<IReadOnlyList<(int Id, string Name)>> CustomerListAsync(CancellationToken cancellationToken = default)
    {
        var rows = await _db.Customers.Where(c => !c.IsDeleted)
            .OrderBy(c => c.Name)
            .Select(c => new { c.Id, c.Name })
            .ToListAsync(cancellationToken);
        return rows.Select(r => (r.Id, r.Name)).ToList();
    }
}

/// <summary>سطر فاتورة في أعمار الديون: المتبقي وقت التاريخ ومنها في أي خانة.</summary>
public sealed record CustomerAgingLine(string Document, DateOnly InvoiceDate, DateOnly DueDate, decimal Total,
    decimal Paid, decimal Credited, decimal Remaining, string Bucket);

/// <summary>أعمار ديون عميل في تاريخ، ومعاها سطور الفواتير عشان كل رقم يبقى قابل للإثبات.</summary>
public sealed record CustomerAgingResult(decimal Current, decimal Days1To30, decimal Days31To60, decimal Days61To90,
    decimal Over90, IReadOnlyList<CustomerAgingLine> Lines)
{
    public static CustomerAgingResult Empty { get; } =
        new(0m, 0m, 0m, 0m, 0m, Array.Empty<CustomerAgingLine>());

    /// <summary>مجموع الخانات — لازم يساوي رصيد الكشف لحد نفس التاريخ.</summary>
    public decimal Total => RoundingPolicy.Money(Current + Days1To30 + Days31To60 + Days61To90 + Over90);

    /// <summary>مجموع سطور الفواتير — لازم يساوي <see cref="Total"/> (كل فاتورة في خانة واحدة بس).</summary>
    public decimal LinesTotal => RoundingPolicy.Money(Lines.Sum(l => l.Remaining));
}
