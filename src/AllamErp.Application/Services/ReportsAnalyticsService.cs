using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>سطر ربحية أمر: إيراد ناقص خامات وعمالة وهالك، والربح ونسبته، وربح القطعة.</summary>
public sealed record ProfitRow(int OrderId, string OrderNumber, string Customer, string Product, int Qty, decimal Revenue,
    decimal Materials, decimal Labor, decimal Waste, decimal Cost, decimal Profit, decimal MarginPct,
    decimal ProfitPerPiece, decimal CostPerPiece, string Status);

public sealed record ProfitabilityReport(DateOnly From, DateOnly To, IReadOnlyList<ProfitRow> Rows,
    decimal Revenue, decimal Cost, decimal Profit, decimal MarginPct);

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

public sealed record IdleStockReport(DateOnly Today, IReadOnlyList<IdleItemRow> Idle60, IReadOnlyList<IdleItemRow> Idle90,
    decimal IdleValue, IReadOnlyList<FastItemRow> Fast);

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
    private static readonly string[] ClosedStatuses = { "completed", "delivered", "cancelled" };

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
        var orders = await _db.ProductionOrders.AsNoTracking()
            .Where(o => !o.IsDeleted && o.OrderDate >= from && o.OrderDate <= to)
            .Select(o => new { o.Id, o.OrderNumber, o.CustomerId, o.ProductName, o.Qty, o.SalePrice, o.Status, o.Department })
            .ToListAsync(cancellationToken);

        var orderIds = orders.Select(o => o.Id).ToList();
        var customers = await _db.Customers.ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);

        var issues = await _db.MaterialIssueLines
            .Where(l => _db.MaterialIssues.Any(m => m.Id == l.IssueId && orderIds.Contains(m.ProductionOrderId)))
            .Select(l => new { l.IssueId, l.TotalCost }).ToListAsync(cancellationToken);
        var issueToOrder = await _db.MaterialIssues
            .Where(m => orderIds.Contains(m.ProductionOrderId))
            .Select(m => new { m.Id, OrderId = m.ProductionOrderId })
            .ToDictionaryAsync(m => m.Id, m => m.OrderId, cancellationToken);

        var labor = await _db.ProductionLogs
            .Where(l => orderIds.Contains(l.ProductionOrderId))
            .Select(l => new { l.ProductionOrderId, l.Wage }).ToListAsync(cancellationToken);

        var waste = await _db.WasteLogs
            .Where(w => w.ProductionOrderId != null && orderIds.Contains(w.ProductionOrderId.Value))
            .Select(w => new { OrderId = w.ProductionOrderId!.Value, w.CostValue }).ToListAsync(cancellationToken);

        var delivered = await _db.DeliveryNotes
            .Where(d => orderIds.Contains(d.ProductionOrderId))
            .Select(d => new { d.ProductionOrderId, d.Qty }).ToListAsync(cancellationToken);

        var rows = new List<ProfitRow>();
        foreach (var order in orders)
        {
            var qty = delivered.Where(d => d.ProductionOrderId == order.Id).Sum(d => d.Qty);
            var billedQty = qty > 0 ? qty : order.Qty;
            var revenue = RoundingPolicy.Money(billedQty * order.SalePrice);
            var materials = RoundingPolicy.Money(issues
                .Where(i => issueToOrder.TryGetValue(i.IssueId, out var orderId) && orderId == order.Id)
                .Sum(i => i.TotalCost));
            var laborCost = RoundingPolicy.Money(labor.Where(l => l.ProductionOrderId == order.Id).Sum(l => l.Wage));
            var wasteCost = RoundingPolicy.Money(waste.Where(w => w.OrderId == order.Id).Sum(w => w.CostValue));
            var cost = RoundingPolicy.Money(materials + laborCost + wasteCost);
            var profit = RoundingPolicy.Money(revenue - cost);
            var margin = revenue > 0m ? RoundingPolicy.Percent(profit / revenue * 100m) : 0m;
            var pieces = Math.Max(1, billedQty);

            rows.Add(new ProfitRow(order.Id, order.OrderNumber,
                customers.TryGetValue(order.CustomerId, out var name) ? name : "عميل",
                string.IsNullOrWhiteSpace(order.ProductName) ? "بدون صنف" : order.ProductName!,
                billedQty, revenue, materials, laborCost, wasteCost, cost, profit, margin,
                RoundingPolicy.Money(profit / pieces), RoundingPolicy.Money(cost / pieces), order.Status));
        }

        var totalRevenue = RoundingPolicy.Money(rows.Sum(r => r.Revenue));
        var totalCost = RoundingPolicy.Money(rows.Sum(r => r.Cost));
        var totalProfit = RoundingPolicy.Money(totalRevenue - totalCost);
        return new ProfitabilityReport(from, to, rows.OrderBy(r => r.MarginPct).ToList(), totalRevenue, totalCost,
            totalProfit, totalRevenue > 0m ? RoundingPolicy.Percent(totalProfit / totalRevenue * 100m) : 0m);
    }

    /// <summary>إنتاجية الورشة: قطعة في اليوم لكل مرحلة وعامل، والمقارنة بالفترة اللي قبلها.</summary>
    public async Task<ProductivityReport> ProductivityAsync(DateOnly from, DateOnly to,
        CancellationToken cancellationToken = default)
    {
        var days = Math.Max(1, to.DayNumber - from.DayNumber + 1);
        var previousTo = from.AddDays(-1);
        var previousFrom = previousTo.AddDays(-(days - 1));

        var logs = await _db.ProductionLogs
            .Where(l => l.WorkDate >= from && l.WorkDate <= to)
            .Select(l => new { l.StageId, l.EmployeeId, l.QtyGood, l.QtyDefect, l.Wage, l.WorkDate })
            .ToListAsync(cancellationToken);

        var previous = await _db.ProductionLogs
            .Where(l => l.WorkDate >= previousFrom && l.WorkDate <= previousTo)
            .Select(l => new { l.StageId, l.QtyGood })
            .ToListAsync(cancellationToken);

        var stages = await _db.ProductionStages.ToDictionaryAsync(s => s.Id, s => s.Name, cancellationToken);
        var employees = await _db.Employees.ToDictionaryAsync(e => e.Id, e => e.FullName, cancellationToken);

        var stageRows = logs
            .GroupBy(l => l.StageId)
            .Select(g =>
            {
                var qty = g.Sum(x => x.QtyGood);
                var prevQty = previous.Where(p => p.StageId == g.Key).Sum(p => p.QtyGood);
                var perDay = Math.Round((decimal)qty / days, 1, MidpointRounding.AwayFromZero);
                var prevPerDay = Math.Round((decimal)prevQty / days, 1, MidpointRounding.AwayFromZero);
                var delta = prevPerDay > 0m
                    ? Math.Round((perDay - prevPerDay) / prevPerDay * 100m, 1, MidpointRounding.AwayFromZero)
                    : perDay > 0m ? 100m : 0m;
                var name = g.Key is { } id && stages.TryGetValue(id, out var stage) ? stage : "بدون مرحلة";
                return new StageProductivityRow(name, qty, g.Sum(x => x.QtyDefect), perDay, prevPerDay, delta);
            })
            .OrderByDescending(r => r.PerDay)
            .ToList();

        var workerRows = logs
            .GroupBy(l => l.EmployeeId)
            .Select(g =>
            {
                var qty = g.Sum(x => x.QtyGood);
                var worked = g.Select(x => x.WorkDate).Distinct().Count();
                var name = g.Key is { } id && employees.TryGetValue(id, out var worker) ? worker : "بدون عامل";
                return new WorkerProductivityRow(name, qty, g.Sum(x => x.QtyDefect), worked,
                    Math.Round((decimal)qty / Math.Max(1, worked), 1, MidpointRounding.AwayFromZero),
                    RoundingPolicy.Money(g.Sum(x => x.Wage)));
            })
            .OrderByDescending(r => r.PerDay)
            .ToList();

        var totalPerDay = Math.Round((decimal)logs.Sum(l => l.QtyGood) / days, 1, MidpointRounding.AwayFromZero);
        var previousPerDay = Math.Round((decimal)previous.Sum(l => l.QtyGood) / days, 1, MidpointRounding.AwayFromZero);

        return new ProductivityReport(from, to, days, stageRows, workerRows, totalPerDay, previousPerDay,
            $"{previousFrom:dd/MM} — {previousTo:dd/MM}");
    }

    /// <summary>تقرير الهالك: الكمية والقيمة والسبب لكل مرحلة.</summary>
    public async Task<WasteReport> WasteAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken = default)
    {
        var waste = await _db.WasteLogs
            .Where(w => w.WorkDate >= from && w.WorkDate <= to)
            .Select(w => new { w.StageId, w.Qty, w.CostValue, w.Reason })
            .ToListAsync(cancellationToken);

        var defects = await _db.ProductionLogs
            .Where(l => l.WorkDate >= from && l.WorkDate <= to && l.QtyDefect > 0)
            .Select(l => new { l.StageId, l.QtyDefect, l.DefectReason, l.PieceRate })
            .ToListAsync(cancellationToken);

        var stages = await _db.ProductionStages.ToDictionaryAsync(s => s.Id, s => s.Name, cancellationToken);
        string StageName(int? id) => id is { } value && stages.TryGetValue(value, out var name) ? name : "بدون مرحلة";

        var byStage = waste
            .GroupBy(w => StageName(w.StageId))
            .Select(g => new WasteStageRow(g.Key, g.Sum(x => x.Qty), RoundingPolicy.Money(g.Sum(x => x.CostValue))))
            .Concat(defects
                .GroupBy(d => StageName(d.StageId))
                .Where(g => waste.All(w => StageName(w.StageId) != g.Key))
                .Select(g => new WasteStageRow(g.Key, g.Sum(x => x.QtyDefect),
                    RoundingPolicy.Money(g.Sum(x => x.QtyDefect * x.PieceRate)))))
            .OrderByDescending(r => r.Value)
            .ToList();

        var totalQty = byStage.Sum(r => r.Qty);
        var totalValue = byStage.Sum(r => r.Value);

        var reasons = waste
            .Where(w => !string.IsNullOrWhiteSpace(w.Reason))
            .GroupBy(w => new { Reason = w.Reason!, Stage = StageName(w.StageId) })
            .Select(g =>
            {
                var value = RoundingPolicy.Money(g.Sum(x => x.CostValue));
                return new WasteReasonRow(g.Key.Reason, g.Key.Stage, g.Sum(x => x.Qty), value,
                    totalValue > 0m ? RoundingPolicy.Percent(value / totalValue * 100m) : 0m);
            })
            .Concat(defects
                .Where(d => !string.IsNullOrWhiteSpace(d.DefectReason))
                .GroupBy(d => new { Reason = d.DefectReason!, Stage = StageName(d.StageId) })
                .Select(g =>
                {
                    var value = RoundingPolicy.Money(g.Sum(x => x.QtyDefect * x.PieceRate));
                    return new WasteReasonRow(g.Key.Reason, g.Key.Stage, g.Sum(x => x.QtyDefect), value,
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
        var items = await _db.Items.AsNoTracking()
            .Where(i => !i.IsDeleted)
            .Select(i => new { i.Id, i.Sku, i.Name, i.AvgCost })
            .ToListAsync(cancellationToken);

        var balances = await _db.StockBalances
            .Select(b => new { b.ItemId, b.Qty }).ToListAsync(cancellationToken);

        var movements = await _db.StockMovements
            .Select(m => new { m.ItemId, m.MovementType, m.Qty, m.TotalCost, m.CreatedAt })
            .ToListAsync(cancellationToken);

        var idle60 = new List<IdleItemRow>();
        var idle90 = new List<IdleItemRow>();

        foreach (var item in items)
        {
            var qty = balances.Where(b => b.ItemId == item.Id).Sum(b => b.Qty);
            if (qty <= 0m) continue;

            var last = movements.Where(m => m.ItemId == item.Id)
                .OrderByDescending(m => m.CreatedAt).FirstOrDefault();
            var lastDate = last is null ? (DateOnly?)null : DateOnly.FromDateTime(last.CreatedAt);
            var daysIdle = lastDate is null ? 999 : today.DayNumber - lastDate.Value.DayNumber;
            var value = RoundingPolicy.Money(qty * item.AvgCost);
            var row = new IdleItemRow(item.Sku, item.Name, qty, item.AvgCost, value,
                lastDate is null ? "مفيش حركة" : lastDate.Value.ToString("dd/MM/yyyy"), daysIdle);

            if (daysIdle >= 90) idle90.Add(row);
            else if (daysIdle >= 60) idle60.Add(row);
        }

        var since = LocalDayRange.StartUtc(today.AddDays(-30));
        var fast = movements
            .Where(m => string.Equals(m.MovementType, "out", StringComparison.OrdinalIgnoreCase)
                        && m.CreatedAt >= since)
            .GroupBy(m => m.ItemId)
            .Select(g => new { ItemId = g.Key, Qty = g.Sum(x => x.Qty), Value = g.Sum(x => x.TotalCost), Count = g.Count() })
            .OrderByDescending(g => g.Qty)
            .Take(10)
            .Select(g =>
            {
                var item = items.FirstOrDefault(i => i.Id == g.ItemId);
                return new FastItemRow(item?.Sku ?? "—", item?.Name ?? $"صنف #{g.ItemId}", g.Qty,
                    RoundingPolicy.Money(g.Value), g.Count);
            })
            .ToList();

        return new IdleStockReport(today,
            idle60.OrderByDescending(r => r.Value).ToList(),
            idle90.OrderByDescending(r => r.Value).ToList(),
            RoundingPolicy.Money(idle60.Sum(r => r.Value) + idle90.Sum(r => r.Value)),
            fast);
    }

    /// <summary>مقارنة فترتين على نفس البنود: قسم، عميل، أو صنف.</summary>
    public async Task<PeriodComparison> CompareAsync(DateOnly firstFrom, DateOnly firstTo, DateOnly secondFrom,
        DateOnly secondTo, string level, CancellationToken cancellationToken = default)
    {
        level = string.IsNullOrWhiteSpace(level) ? "department" : level;

        var invoices = await _db.Invoices
            .Where(i => !i.IsDeleted && i.Status != "cancelled"
                        && ((i.InvoiceDate >= firstFrom && i.InvoiceDate <= firstTo)
                            || (i.InvoiceDate >= secondFrom && i.InvoiceDate <= secondTo)))
            .Select(i => new { i.Id, i.CustomerId, i.InvoiceDate, i.Total, i.ProductionOrderId, i.PrintingJobId })
            .ToListAsync(cancellationToken);

        var invoiceIds = invoices.Select(i => i.Id).ToList();
        var orderIds = invoices.Where(i => i.ProductionOrderId != null).Select(i => i.ProductionOrderId!.Value)
            .Distinct().ToList();
        var orderDepartments = await _db.ProductionOrders
            .Where(o => orderIds.Contains(o.Id))
            .Select(o => new { o.Id, o.Department }).ToDictionaryAsync(o => o.Id, o => o.Department, cancellationToken);

        var customers = await _db.Customers.ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);

        var first = invoices.Where(i => i.InvoiceDate >= firstFrom && i.InvoiceDate <= firstTo).ToList();
        var second = invoices.Where(i => i.InvoiceDate >= secondFrom && i.InvoiceDate <= secondTo).ToList();

        var rows = new List<ComparisonRow>();

        if (level == "item")
        {
            var lines = await _db.InvoiceLines
                .Where(l => invoiceIds.Contains(l.InvoiceId))
                .Select(l => new { l.InvoiceId, l.ItemId, l.Description, l.Total })
                .ToListAsync(cancellationToken);
            var items = await _db.Items.Select(i => new { i.Id, i.Name }).ToListAsync(cancellationToken);

            string ItemName(int? itemId, string? description) => itemId is { } id
                ? items.FirstOrDefault(i => i.Id == id)?.Name ?? $"صنف #{id}"
                : string.IsNullOrWhiteSpace(description) ? "بدون صنف" : description!;

            var firstIds = first.Select(i => i.Id).ToHashSet();
            var secondIds = second.Select(i => i.Id).ToHashSet();
            var keys = lines.Select(l => ItemName(l.ItemId, l.Description)).Distinct().ToList();

            foreach (var key in keys)
            {
                var a = lines.Where(l => firstIds.Contains(l.InvoiceId) && ItemName(l.ItemId, l.Description) == key)
                    .Sum(l => l.Total);
                var b = lines.Where(l => secondIds.Contains(l.InvoiceId) && ItemName(l.ItemId, l.Description) == key)
                    .Sum(l => l.Total);
                rows.Add(BuildRow(key, a, b));
            }
        }
        else if (level == "customer")
        {
            var keys = first.Select(i => i.CustomerId).Concat(second.Select(i => i.CustomerId)).Distinct().ToList();
            foreach (var key in keys)
            {
                var a = first.Where(i => i.CustomerId == key).Sum(i => i.Total);
                var b = second.Where(i => i.CustomerId == key).Sum(i => i.Total);
                rows.Add(BuildRow(customers.TryGetValue(key, out var name) ? name : $"عميل #{key}", a, b));
            }
        }
        else
        {
            string DepartmentOf(int? orderId, int? jobId) => orderId is { } id
                ? orderDepartments.TryGetValue(id, out var department) ? department : "sewing"
                : jobId is not null ? "printing" : "other";

            var keys = first.Select(i => DepartmentOf(i.ProductionOrderId, i.PrintingJobId))
                .Concat(second.Select(i => DepartmentOf(i.ProductionOrderId, i.PrintingJobId)))
                .Distinct().ToList();

            foreach (var key in keys)
            {
                var a = first.Where(i => DepartmentOf(i.ProductionOrderId, i.PrintingJobId) == key).Sum(i => i.Total);
                var b = second.Where(i => DepartmentOf(i.ProductionOrderId, i.PrintingJobId) == key).Sum(i => i.Total);
                var label = key switch
                {
                    "printing" => "الطباعة",
                    "sewing" => "الخياطة",
                    _ => "بدون قسم"
                };
                rows.Add(BuildRow(label, a, b));
            }
        }

        return new PeriodComparison(level, firstFrom, firstTo, secondFrom, secondTo,
            rows.OrderByDescending(r => Math.Abs(r.Diff)).ToList(),
            // الإجمالي بيتجمع من الصفوف نفسها. على مستوى «الصنف» الصفوف بتتجمع من بنود الفاتورة
            // بينما الإجمالي كان بيتجمع من إجمالي الفاتورة (بالضريبة والخصم والإضافة)، فالمجموع
            // ماكانش بيساوي الإجمالي في أي فاتورة عليها خصم أو إضافة على مستوى الفاتورة.
            RoundingPolicy.Money(rows.Sum(r => r.First)), RoundingPolicy.Money(rows.Sum(r => r.Second)));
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
        var issues = await _db.PrintingQualityIssues
            .Where(i => i.IssueDate >= from && i.IssueDate <= to)
            .Select(i => new { i.JobId, i.IssueDate, i.IssueType, i.Qty, i.Cost, i.Reason })
            .ToListAsync(cancellationToken);

        var jobs = await _db.PrintingJobs
            .Select(j => new { j.Id, j.JobNumber, j.CustomerId, j.DesignName }).ToListAsync(cancellationToken);

        var customers = await _db.Customers.ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);

        var rows = new List<QualityIssueRow>();
        foreach (var issue in issues)
        {
            var job = jobs.FirstOrDefault(j => j.Id == issue.JobId);
            var customerName = job is not null && customers.TryGetValue(job.CustomerId, out var name) ? name : "عميل";
            rows.Add(new QualityIssueRow(issue.IssueDate, customerName,
                string.IsNullOrWhiteSpace(job?.DesignName) ? job?.JobNumber ?? "—" : job!.DesignName!,
                TranslateIssueType(issue.IssueType), issue.Qty, RoundingPolicy.Money(issue.Cost),
                issue.Reason ?? "—"));
        }

        var returns = await _db.CreditNotes
            .Where(n => n.IssueDate >= from && n.IssueDate <= to)
            .Select(n => new { n.CustomerId, n.Total })
            .ToListAsync(cancellationToken);

        var invoiced = await _db.Invoices
            .Where(i => !i.IsDeleted && i.Status != "cancelled" && i.InvoiceDate >= from && i.InvoiceDate <= to)
            .Select(i => new { i.CustomerId, i.Total }).ToListAsync(cancellationToken);

        var customerRows = rows
            .GroupBy(r => r.Customer)
            .Select(g =>
            {
                var customerId = customers.FirstOrDefault(c => c.Value == g.Key).Key;
                var billed = invoiced.Where(i => i.CustomerId == customerId).Sum(i => i.Total);
                var returned = returns.Where(r => r.CustomerId == customerId).Sum(r => r.Total);
                return new QualityCustomerRow(g.Key, g.Count(), g.Sum(r => r.Qty), RoundingPolicy.Money(g.Sum(r => r.Cost)),
                    RoundingPolicy.Money(billed), RoundingPolicy.Money(returned),
                    billed > 0m ? RoundingPolicy.Percent(returned / billed * 100m) : 0m);
            })
            .OrderByDescending(r => r.Cost)
            .ToList();

        var produced = await _db.ProductionLogs
            .Where(l => l.WorkDate >= from && l.WorkDate <= to)
            .Select(l => l.QtyGood + l.QtyDefect)
            .ToListAsync(cancellationToken);

        return new QualityReport(from, to, rows.OrderByDescending(r => r.Date).ToList(), customerRows,
            rows.Count, rows.Sum(r => r.Qty), RoundingPolicy.Money(rows.Sum(r => r.Cost)), produced.Sum());
    }

    private static string TranslateIssueType(string type) => type switch
    {
        "print" or "printing" => "مشكلة طباعة",
        "color" or "colour" => "اختلاف لون",
        "fabric" => "عيب قماش",
        "size" => "مقاس",
        _ => type
    };

    /// <summary>كشف حساب عميل: الفواتير والتحصيلات والمرتجعات والرصيد.</summary>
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
            .Select(i => i.Total)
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
                                                  + priorInvoices.Sum()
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

    public async Task<IReadOnlyList<(int Id, string Name)>> CustomerListAsync(CancellationToken cancellationToken = default)
    {
        var rows = await _db.Customers.Where(c => !c.IsDeleted)
            .OrderBy(c => c.Name)
            .Select(c => new { c.Id, c.Name })
            .ToListAsync(cancellationToken);
        return rows.Select(r => (r.Id, r.Name)).ToList();
    }
}
