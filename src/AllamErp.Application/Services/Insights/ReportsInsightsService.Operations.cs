using AllamErp.Shared;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services.Insights;

/// <summary>باقي تقارير القسم ٩: التشغيل والجودة والربحية (بنود ١٥٨ إلى ١٦٩).</summary>
public sealed partial class ReportsInsightsService
{
    // ================= بند ١٥٨: تكلفة القطعة الفعلية لكل أمر =================

    public async Task<OrderActualCostReport> OrderActualCostAsync(DateOnly from, DateOnly to,
        CancellationToken cancellationToken = default)
    {
        // projection: التقرير بيستخدم ٨ أعمدة بس، فمش محتاج يحمّل كيان الأمر كامل
        // (٦٠ ألف صف × كل الأعمدة على ١٠٠×) — ده اللي كان بيخلي التقرير ٤.٢ ثانية.
        var orders = await _db.ProductionOrders.AsNoTracking()
            .Where(o => !o.IsDeleted && o.OrderDate >= from && o.OrderDate <= to)
            .OrderBy(o => o.OrderDate)
            .Select(o => new
            {
                o.Id, o.CustomerId, o.OrderNumber, o.ProductName, o.Qty, o.DeliveredQty,
                o.EstimatedCost, o.SalePrice, o.PrintingCostPerPiece
            })
            .ToListAsync(cancellationToken);
        if (orders.Count == 0)
            return new OrderActualCostReport(from, to, Array.Empty<OrderActualCostRow>());

        // الفلتر بيفضل SQL: قائمة ٦٠ ألف أمر جوه Contains بتتحوّل لـ٦٠ ألف باراميتر وSQLite
        // بيرفضها (too many SQL variables). الاستعلام الفرعي بيتحوّل لـIN (SELECT ...).
        var ordersInRange = _db.ProductionOrders
            .Where(o => !o.IsDeleted && o.OrderDate >= from && o.OrderDate <= to)
            .Select(o => o.Id);
        var jobsInRange = _db.PrintingJobs
            .Where(j => j.ProductionOrderId != null && ordersInRange.Contains(j.ProductionOrderId.Value))
            .Select(j => j.Id);
        var customerIds = orders.Select(o => o.CustomerId).Distinct().ToList();
        var customers = await _db.Customers.Where(c => customerIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);

        var issueLines = await (from issue in _db.MaterialIssues
                                join line in _db.MaterialIssueLines on issue.Id equals line.IssueId
                                where ordersInRange.Contains(issue.ProductionOrderId) && issue.Status == "posted"
                                select new { issue.ProductionOrderId, line.TotalCost }).ToListAsync(cancellationToken);

        var wages = await _db.ProductionLogs.Where(l => ordersInRange.Contains(l.ProductionOrderId))
            .GroupBy(l => l.ProductionOrderId)
            .Select(g => new { OrderId = g.Key, Wage = g.Sum(x => x.Wage) }).ToListAsync(cancellationToken);

        var jobs = await _db.PrintingJobs.Where(j => jobsInRange.Contains(j.Id))
            .Select(j => new { j.Id, OrderId = j.ProductionOrderId!.Value, j.QtyPrinted, j.CostPerPiece,
                j.MaterialActualCost }).ToListAsync(cancellationToken);
        var jobCostLines = await _db.PrintingCostLines.Where(c => jobsInRange.Contains(c.JobId))
            .GroupBy(c => c.JobId).Select(g => new { JobId = g.Key, Amount = g.Sum(x => x.Amount) })
            .ToListAsync(cancellationToken);

        var waste = await _db.WasteLogs.Where(w => w.ProductionOrderId != null
                                                   && ordersInRange.Contains(w.ProductionOrderId.Value))
            .GroupBy(w => w.ProductionOrderId!.Value)
            .Select(g => new { OrderId = g.Key, Value = g.Sum(x => x.CostValue) }).ToListAsync(cancellationToken);

        var deliveries = await _db.DeliveryNotes.Where(d => ordersInRange.Contains(d.ProductionOrderId))
            .GroupBy(d => d.ProductionOrderId)
            .Select(g => new { OrderId = g.Key, Qty = g.Sum(x => x.Qty) }).ToListAsync(cancellationToken);

        // كل تجميع مرة واحدة في قاموس: على ١٠٠× (٦٠ ألف أمر) اللف بيدوّر على كل أمر في كل
        // سطر خامات وعمالة وهالك — O(أوامر × سطور) وده اللي كان بيخلي التقرير يعدّي ٢٢ ثانية.
        var materialByOrder = issueLines.GroupBy(i => i.ProductionOrderId)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.TotalCost));
        var wageByOrder = wages.ToDictionary(w => w.OrderId, w => w.Wage);
        var costByJob = jobCostLines.ToDictionary(c => c.JobId, c => c.Amount);
        var printingByOrder = jobs.GroupBy(j => j.OrderId).ToDictionary(g => g.Key,
            g => g.Sum(j => j.MaterialActualCost) + g.Sum(j => costByJob.GetValueOrDefault(j.Id)));
        var wasteByOrder = waste.ToDictionary(w => w.OrderId, w => w.Value);
        var deliveredByOrder = deliveries.ToDictionary(d => d.OrderId, d => d.Qty);

        var rows = new List<OrderActualCostRow>();
        foreach (var order in orders)
        {
            var material = materialByOrder.GetValueOrDefault(order.Id);
            var labour = wageByOrder.GetValueOrDefault(order.Id);
            var printing = printingByOrder.GetValueOrDefault(order.Id);
            if (printing == 0m && order.PrintingCostPerPiece > 0m) printing = order.PrintingCostPerPiece * order.Qty;
            var wasteCost = wasteByOrder.GetValueOrDefault(order.Id);

            var total = material + labour + printing + wasteCost;
            var delivered = deliveredByOrder.GetValueOrDefault(order.Id);
            var denominator = delivered > 0 ? delivered : order.Qty;
            var perPiece = denominator > 0 ? RoundingPolicy.Money(total / denominator) : 0m;
            var estimated = order.Qty > 0 ? RoundingPolicy.Money(order.EstimatedCost / order.Qty) : 0m;
            var margin = order.SalePrice > 0m
                ? RoundingPolicy.Percent((order.SalePrice - perPiece) / order.SalePrice * 100m)
                : 0m;

            rows.Add(new OrderActualCostRow(order.OrderNumber,
                customers.TryGetValue(order.CustomerId, out var name) ? name : "—", order.ProductName, order.Qty,
                delivered, RoundingPolicy.Money(material), RoundingPolicy.Money(labour), RoundingPolicy.Money(printing),
                RoundingPolicy.Money(wasteCost), RoundingPolicy.Money(total), perPiece, estimated, order.SalePrice, margin));
        }

        return new OrderActualCostReport(from, to, rows.OrderByDescending(r => r.VariancePct).ToList());
    }

    // ================= بند ١٥٩: الالتزام بالتسليم في الوقت =================

    public async Task<OnTimeDeliveryReport> OnTimeDeliveryAsync(DateOnly from, DateOnly to,
        CancellationToken cancellationToken = default)
    {
        var orders = await _db.ProductionOrders
            .Where(o => !o.IsDeleted && o.DeliveryDate != null && o.DeliveryDate >= from && o.DeliveryDate <= to)
            .ToListAsync(cancellationToken);

        var culture = System.Globalization.CultureInfo.InvariantCulture;
        var months = new List<OnTimeMonthRow>();
        var departments = new List<OnTimeDepartmentRow>();
        var reasons = new List<OnTimeReasonRow>();

        if (orders.Count == 0)
            return new OnTimeDeliveryReport(from, to, 0, 0, 0m, 0m, 0, months, departments, reasons);

        int DelayDays(ProductionOrder o) => o.DeliveryDate is { } d ? d.DayNumber - o.DueDate.DayNumber : 0;

        var onTime = orders.Count(o => DelayDays(o) <= 0);
        var avgDelay = Math.Round((decimal)orders.Average(o => Math.Max(0, DelayDays(o))), 1, MidpointRounding.AwayFromZero);
        var worst = orders.Max(o => DelayDays(o));

        foreach (var group in orders.GroupBy(o => new DateOnly(o.DeliveryDate!.Value.Year, o.DeliveryDate.Value.Month, 1))
                     .OrderBy(g => g.Key))
        {
            var count = group.Count();
            var ok = group.Count(o => DelayDays(o) <= 0);
            months.Add(new OnTimeMonthRow(group.Key.ToString("MMMM yyyy", culture), count, ok,
                RoundingPolicy.Percent(count == 0 ? 0m : ok * 100m / count),
                Math.Round((decimal)group.Average(o => Math.Max(0, DelayDays(o))), 1, MidpointRounding.AwayFromZero)));
        }

        foreach (var group in orders.GroupBy(o => o.Department))
        {
            var count = group.Count();
            var ok = group.Count(o => DelayDays(o) <= 0);
            departments.Add(new OnTimeDepartmentRow(DepartmentTitle(group.Key), count, ok,
                RoundingPolicy.Percent(count == 0 ? 0m : ok * 100m / count),
                Math.Round((decimal)group.Average(o => Math.Max(0, DelayDays(o))), 1, MidpointRounding.AwayFromZero)));
        }

        // أسباب التأخير: آخر مرحلة اتأخرت في الأمر — من تواريخ المراحل الفعلية.
        var lateOrders = orders.Where(o => DelayDays(o) > 0).ToList();
        if (lateOrders.Count > 0)
        {
            var ids = lateOrders.Select(o => o.Id).ToList();
            var stages = await (from progress in _db.OrderStageProgress
                                join stage in _db.ProductionStages on progress.StageId equals stage.Id
                                where ids.Contains(progress.ProductionOrderId) && progress.EndDate != null
                                select new { progress.ProductionOrderId, stage.Name, progress.EndDate })
                .ToListAsync(cancellationToken);

            var reasonMap = new Dictionary<string, (int Count, int Days)>(StringComparer.Ordinal);
            foreach (var order in lateOrders)
            {
                var due = order.DueDate;
                var lastLate = stages.Where(s => s.ProductionOrderId == order.Id && s.EndDate > due)
                    .OrderByDescending(s => s.EndDate).FirstOrDefault();
                var reason = lastLate is null ? "بدون مرحلة مسجلة (أو تأخير في التسليم نفسه)" : $"مرحلة {lastLate.Name}";
                var current = reasonMap.TryGetValue(reason, out var value) ? value : (0, 0);
                reasonMap[reason] = (current.Item1 + 1, current.Item2 + DelayDays(order));
            }

            reasons.AddRange(reasonMap.OrderByDescending(kv => kv.Value.Item1)
                .Select(kv => new OnTimeReasonRow(kv.Key, kv.Value.Item1, kv.Value.Item2)));
        }

        return new OnTimeDeliveryReport(from, to, orders.Count, onTime,
            RoundingPolicy.Percent(orders.Count == 0 ? 0m : onTime * 100m / orders.Count), avgDelay, worst, months,
            departments, reasons);
    }

    internal static string DepartmentTitle(string department) => department switch
    {
        "sewing" => "الخياطة",
        "printing" => "الطباعة",
        "cutting" => "القص",
        "laser" => "الليزر",
        "dtf" => "DTF",
        "embroidery" => "التطريز",
        _ => string.IsNullOrWhiteSpace(department) ? "غير محدد" : department
    };

    // ================= بند ١٦٠: استهلاك الخامات لكل أمر =================

    public async Task<MaterialConsumptionReport> MaterialConsumptionAsync(DateOnly from, DateOnly to,
        CancellationToken cancellationToken = default)
    {
        var issues = await _db.MaterialIssues
            .Where(i => i.Status == "posted" && i.IssueDate >= from && i.IssueDate <= to)
            .Select(i => new { i.Id, i.ProductionOrderId, i.PrintingJobId }).ToListAsync(cancellationToken);
        if (issues.Count == 0)
            return new MaterialConsumptionReport(from, to, Array.Empty<OrderMaterialRow>(), Array.Empty<MaterialUseRow>());

        // نفس السبب: أوامر الصرف ممكن توصل ٦٠ ألف، فالقائمة بتتحوّل لاستعلام فرعي.
        var issuesInRange = _db.MaterialIssues
            .Where(i => i.Status == "posted" && i.IssueDate >= from && i.IssueDate <= to)
            .Select(i => i.Id);
        var lines = await (from line in _db.MaterialIssueLines
                           join item in _db.Items on line.ItemId equals item.Id
                           where issuesInRange.Contains(line.IssueId)
                           select new { line.IssueId, line.ItemId, item.Name, item.BaseUnit, line.Qty, line.TotalCost })
            .ToListAsync(cancellationToken);

        var orderIdsInIssues = _db.MaterialIssues
            .Where(i => i.Status == "posted" && i.IssueDate >= from && i.IssueDate <= to && i.ProductionOrderId > 0)
            .Select(i => i.ProductionOrderId);
        var orders = await _db.ProductionOrders.Where(o => orderIdsInIssues.Contains(o.Id))
            .Select(o => new { o.Id, o.OrderNumber, o.CustomerId, o.Qty }).ToListAsync(cancellationToken);
        var customers = await _db.Customers
            .Where(c => _db.ProductionOrders.Where(o => orderIdsInIssues.Contains(o.Id))
                .Select(o => o.CustomerId).Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);

        var jobIdsInIssues = _db.MaterialIssues
            .Where(i => i.Status == "posted" && i.IssueDate >= from && i.IssueDate <= to && i.PrintingJobId != null)
            .Select(i => i.PrintingJobId!.Value);
        var jobs = await _db.PrintingJobs.Where(j => jobIdsInIssues.Contains(j.Id))
            .Select(j => new { j.Id, j.ProductionOrderId, j.QtyPrinted }).ToListAsync(cancellationToken);
        var colorAreas = await _db.PrintingJobColors.Where(c => jobIdsInIssues.Contains(c.JobId))
            .Select(c => new { c.JobId, c.PrintAreaCm2 }).ToListAsync(cancellationToken);

        // المساحة المطبوعة لكل أمر (م²): مساحة الطباعة × الكمية المطبوعة لكل لون.
        var printedM2ByOrder = new Dictionary<int, decimal>();
        foreach (var job in jobs)
        {
            var areaCm2 = colorAreas.Where(c => c.JobId == job.Id).Sum(c => c.PrintAreaCm2);
            var m2 = areaCm2 > 0m ? areaCm2 * job.QtyPrinted / 10000m : 0m;
            if (job.ProductionOrderId is not { } orderId) continue;
            printedM2ByOrder[orderId] = printedM2ByOrder.GetValueOrDefault(orderId) + m2;
        }

        // نفس السبب: سطور الصرف بتتجمّع مرة واحدة لكل أمر بدل ما كل أمر يلف على كل السطور.
        var issueIdsByOrder = issues.Where(i => i.ProductionOrderId > 0)
            .GroupBy(i => i.ProductionOrderId)
            .ToDictionary(g => g.Key, g => g.Select(i => i.Id).ToList());
        var linesByIssue = lines.GroupBy(l => l.IssueId).ToDictionary(g => g.Key, g => g.ToList());

        var rows = new List<OrderMaterialRow>();
        foreach (var order in orders)
        {
            var orderIssueIds = issueIdsByOrder.GetValueOrDefault(order.Id) ?? new List<int>();
            var orderLines = orderIssueIds.Where(linesByIssue.ContainsKey).SelectMany(id => linesByIssue[id]).ToList();
            var m2 = printedM2ByOrder.GetValueOrDefault(order.Id);

            var materials = orderLines
                .GroupBy(l => new { l.ItemId, l.Name, l.BaseUnit })
                .Select(g =>
                {
                    var qty = g.Sum(x => x.Qty);
                    var value = g.Sum(x => x.TotalCost);
                    decimal? perM2 = m2 > 0m ? Math.Round(qty / m2, 3, MidpointRounding.AwayFromZero) : null;
                    return new MaterialUseRow(g.Key.Name, g.Key.BaseUnit ?? "—", qty, RoundingPolicy.Money(value), null,
                        Math.Round(m2, 2, MidpointRounding.AwayFromZero), perM2);
                })
                .OrderByDescending(m => m.IssuedValue)
                .ToList();

            var totalValue = materials.Sum(m => m.IssuedValue);
            rows.Add(new OrderMaterialRow(order.OrderNumber,
                customers.TryGetValue(order.CustomerId, out var customer) ? customer : "—", order.Qty,
                Math.Round(m2, 2, MidpointRounding.AwayFromZero), materials, RoundingPolicy.Money(totalValue),
                order.Qty > 0 ? RoundingPolicy.Money(totalValue / order.Qty) : 0m));
        }

        var totals = lines.GroupBy(l => new { l.ItemId, l.Name, l.BaseUnit })
            .Select(g => new MaterialUseRow(g.Key.Name, g.Key.BaseUnit ?? "—", g.Sum(x => x.Qty),
                RoundingPolicy.Money(g.Sum(x => x.TotalCost)), null, 0m, null))
            .OrderByDescending(m => m.IssuedValue)
            .ToList();

        return new MaterialConsumptionReport(from, to, rows.OrderByDescending(r => r.IssuedValue).ToList(), totals);
    }

    // ================= بند ١٦١: مقارنة الخطط بالتنفيذ =================

    public async Task<PlanVsActualReport> PlanVsActualAsync(DateOnly from, DateOnly to,
        CancellationToken cancellationToken = default)
    {
        var stages = await _db.ProductionStages.Where(s => s.IsActive).OrderBy(s => s.SortOrder).ToListAsync(cancellationToken);

        // المخطط: كمية الأوامر اللي كان المفروض تعدّي المرحلة في الفترة (الأمر جوه أو متداخل مع الفترة).
        var plannedOrders = await _db.ProductionOrders
            .Where(o => !o.IsDeleted && o.Status != "cancelled" && o.OrderDate <= to && o.DueDate >= from)
            .Select(o => new { o.Id, o.Qty }).ToListAsync(cancellationToken);

        var plannedIds = _db.ProductionOrders
            .Where(o => !o.IsDeleted && o.Status != "cancelled" && o.OrderDate <= to && o.DueDate >= from)
            .Select(o => o.Id);
        var progress = await _db.OrderStageProgress
            .Where(p => plannedIds.Contains(p.ProductionOrderId))
            .Select(p => new { p.StageId, p.ProductionOrderId, p.QtyCompleted }).ToListAsync(cancellationToken);

        var actual = await _db.ProductionLogs
            .Where(l => l.WorkDate >= from && l.WorkDate <= to && l.StageId != null)
            .GroupBy(l => l.StageId!.Value)
            .Select(g => new { StageId = g.Key, Qty = g.Sum(x => (long)x.QtyGood) }).ToListAsync(cancellationToken);

        // المراحل بتتجمّع بالاسم: ممكن يتسجل نفس المرحلة أكتر من مرة (اسم متكرر) فالخطة متتحسبش مرتين.
        var rows = new List<PlanVsActualRow>();
        foreach (var group in stages.GroupBy(s => s.Name))
        {
            var stageIds = group.Select(s => s.Id).ToHashSet();
            var stageOrders = progress.Where(p => stageIds.Contains(p.StageId))
                .Select(p => p.ProductionOrderId).Distinct().ToList();
            // الجمع بـlong: مجموع كميات ١٥٠ ألف أمر بيعدّي حد الـint بسهولة.
            var planned = plannedOrders.Where(o => stageOrders.Contains(o.Id)).Sum(o => (long)o.Qty);
            if (stageOrders.Count == 0) planned = plannedOrders.Sum(o => (long)o.Qty);
            var done = actual.Where(a => stageIds.Contains(a.StageId)).Sum(a => a.Qty);
            if (planned == 0 && done == 0) continue;

            rows.Add(new PlanVsActualRow(group.Key, planned, done, stageOrders.Count,
                RoundingPolicy.Percent(planned == 0 ? 0m : Math.Min(100m, done * 100m / planned))));
        }

        var totalPlanned = rows.Sum(r => r.PlannedQty);
        var totalActual = rows.Sum(r => r.ActualQty);
        return new PlanVsActualReport(from, to, rows,
            RoundingPolicy.Percent(totalPlanned == 0 ? 0m : Math.Min(100m, totalActual * 100m / totalPlanned)));
    }

    // ================= بند ١٦٢: أداء الأقسام جنب بعض =================

    public async Task<DepartmentsReport> DepartmentsAsync(DateOnly from, DateOnly to,
        CancellationToken cancellationToken = default)
    {
        // فترة طويلة + فيه ملخصات مبنية: بنقرا الملخص (صفوف قليلة) بدل ٤٠٠ ألف سطر إنتاج وهالك.
        // الفترة القصيرة (شهرين أو أقل) بتفضل على التفصيلي عشان الدقة اللحظية.
        if (to.DayNumber - from.DayNumber >= 62)
        {
            var months = new List<string>();
            for (var month = new DateOnly(from.Year, from.Month, 1); month <= to; month = month.AddMonths(1))
                months.Add(month.ToString("yyyy-MM"));

            var summaries = await _db.MonthlyDepartmentSummaries.AsNoTracking()
                .Where(s => months.Contains(s.Month)).ToListAsync(cancellationToken);
            if (summaries.Count > 0)
            {
                var summaryToday = _clock.Today;
                var lateOrders = await _db.ProductionOrders.AsNoTracking()
                    .Where(o => !o.IsDeleted && o.DueDate < summaryToday && !ClosedOrderStatuses.Contains(o.Status)
                                && o.OrderDate >= from && o.OrderDate <= to)
                    .GroupBy(o => o.Department)
                    .Select(g => new { Department = g.Key, Count = g.Count() })
                    .ToListAsync(cancellationToken);

                var summaryRows = summaries
                    .GroupBy(s => s.Department)
                    .Select(g =>
                    {
                        var orders = g.Sum(x => x.Orders);
                        var qty = g.Sum(x => x.Qty);
                        var cost = g.Sum(x => x.Cost);
                        var revenue = g.Sum(x => x.Revenue);
                        var good = g.Sum(x => x.GoodQty);
                        var defect = g.Sum(x => x.DefectQty);
                        var wasteQty = g.Sum(x => x.WasteQty);
                        var wastePct = good + defect + wasteQty == 0
                            ? 0m
                            : RoundingPolicy.Percent((defect + wasteQty) * 100m / (good + defect + wasteQty));
                        var efficiency = good + defect == 0 ? 0m : RoundingPolicy.Percent(good * 100m / (good + defect));
                        var margin = revenue == 0m ? 0m : RoundingPolicy.Percent((revenue - cost) / revenue * 100m);
                        var late = lateOrders.FirstOrDefault(x => x.Department == g.Key)?.Count ?? 0;
                        return new DepartmentScoreRow(g.Key, DepartmentTitle(g.Key), orders, qty,
                            qty > 0 ? RoundingPolicy.Money(cost / qty) : 0m, wastePct, efficiency, late,
                            RoundingPolicy.Money(revenue), margin);
                    })
                    .ToList();

                return new DepartmentsReport(from, to, summaryRows.OrderByDescending(r => r.Revenue).ToList());
            }
        }

        var orders = await _db.ProductionOrders
            .Where(o => !o.IsDeleted && o.OrderDate >= from && o.OrderDate <= to && o.Status != "cancelled")
            .ToListAsync(cancellationToken);
        var today = _clock.Today;

        var logs = await _db.ProductionLogs.Where(l => l.WorkDate >= from && l.WorkDate <= to)
            .Select(l => new { l.ProductionOrderId, l.QtyGood, l.QtyDefect, l.Wage }).ToListAsync(cancellationToken);
        var waste = await _db.WasteLogs.Where(w => w.WorkDate >= from && w.WorkDate <= to)
            .Select(w => new { w.ProductionOrderId, w.PrintingJobId, w.Qty, w.CostValue }).ToListAsync(cancellationToken);

        // أوامر الطباعة (سلك سكرين/DTF/سبليميشن) تكلفتها وإنتاجها وهالكها متسجلين عليها،
        // مش على أمر الإنتاج. من غير السطور دي القسم بيطلع هامش ١٠٠٪ وتكلفة صفر.
        var jobsFromUtc = LocalDayRange.StartUtc(from);
        var jobsToUtc = LocalDayRange.StartUtc(to.AddDays(1));
        var orderIdsInRange = _db.ProductionOrders
            .Where(o => !o.IsDeleted && o.OrderDate >= from && o.OrderDate <= to && o.Status != "cancelled")
            .Select(o => o.Id);
        // أمر الطباعة بيتاخد لو تاريخه في الفترة، أو لو مربوط بأمر إنتاج في الفترة
        // (أوامر الطباعة القديمة ساعات بتتسجل بتاريخ فاضي).
        var jobs = await _db.PrintingJobs.AsNoTracking()
            .Where(j => !j.IsDeleted
                        && ((j.CreatedAt >= jobsFromUtc && j.CreatedAt < jobsToUtc)
                            || (j.ProductionOrderId != null && orderIdsInRange.Contains(j.ProductionOrderId.Value))))
            .Select(j => new { j.Id, j.ProductionOrderId, j.Department, j.QtyPrinted, j.DefectQty, j.ActualCost })
            .ToListAsync(cancellationToken);

        var rows = new List<DepartmentScoreRow>();
        foreach (var group in orders.GroupBy(o => o.Department))
        {
            var ids = group.Select(o => o.Id).ToList();
            var deptLogs = logs.Where(l => ids.Contains(l.ProductionOrderId)).ToList();
            var groupJobs = jobs.Where(j => j.Department == group.Key
                                            || (j.ProductionOrderId is { } linked && ids.Contains(linked))).ToList();
            var jobIds = groupJobs.Select(j => j.Id).ToHashSet();
            var good = deptLogs.Sum(l => l.QtyGood) + groupJobs.Sum(j => j.QtyPrinted);
            // لو الـjob له سطر هالك مسجل، بناخد الهالك من السطر ومنعدّش DefectQty تاني (ما يتعدّش مرتين).
            var jobsWithWaste = waste.Where(w => w.PrintingJobId is { } jid && jobIds.Contains(jid))
                .Select(w => w.PrintingJobId!.Value).ToHashSet();
            var defect = deptLogs.Sum(l => l.QtyDefect)
                         + groupJobs.Where(j => !jobsWithWaste.Contains(j.Id)).Sum(j => j.DefectQty);
            var qty = group.Sum(o => o.Qty);
            var cost = group.Sum(o => o.ActualCost > 0m ? o.ActualCost : o.EstimatedCost)
                       + groupJobs.Sum(j => j.ActualCost);
            var revenue = group.Sum(o => o.SalePrice * o.Qty);
            var deptWaste = waste.Where(w => (w.ProductionOrderId is { } id && ids.Contains(id))
                                             || (w.PrintingJobId is { } jid && jobIds.Contains(jid)))
                .Sum(w => w.Qty);
            var wastePct = good + defect + deptWaste == 0
                ? 0m
                : RoundingPolicy.Percent((defect + deptWaste) * 100m / (good + defect + deptWaste));
            var efficiency = good + defect == 0 ? 0m : RoundingPolicy.Percent(good * 100m / (good + defect));
            var late = group.Count(o => o.DueDate < today && !ClosedOrderStatuses.Contains(o.Status));
            var margin = revenue == 0m ? 0m : RoundingPolicy.Percent((revenue - cost) / revenue * 100m);

            rows.Add(new DepartmentScoreRow(group.Key, DepartmentTitle(group.Key), group.Count(), qty,
                qty > 0 ? RoundingPolicy.Money(cost / qty) : 0m, wastePct, efficiency, late,
                RoundingPolicy.Money(revenue), margin));
        }

        return new DepartmentsReport(from, to, rows.OrderByDescending(r => r.Revenue).ToList());
    }

    // ================= بند ١٦٣: الأصناف الأكثر ربحًا =================

    public async Task<ProfitableItemsReport> TopItemsAsync(DateOnly from, DateOnly to, int take = 50,
        CancellationToken cancellationToken = default)
    {
        var fromDate = from;
        var toDate = to;
        var lines = await (from line in _db.InvoiceLines
                           join invoice in _db.Invoices on line.InvoiceId equals invoice.Id
                           join item in _db.Items on line.ItemId equals item.Id
                           where !invoice.IsDeleted && invoice.Status != "cancelled"
                                 && invoice.InvoiceDate >= fromDate && invoice.InvoiceDate <= toDate
                                 && line.ItemId != null
                           select new { line.ItemId, item.Sku, item.Name, line.Qty, line.Net, item.AvgCost })
            .ToListAsync(cancellationToken);

        if (lines.Count == 0)
            return new ProfitableItemsReport(from, to, Array.Empty<ProfitableItemRow>(), 0m, 0m);

        var maxQty = lines.GroupBy(l => l.ItemId).Max(g => g.Sum(x => x.Qty));
        var rows = lines.GroupBy(l => new { l.ItemId, l.Sku, l.Name })
            .Select(g =>
            {
                var qty = g.Sum(x => x.Qty);
                var revenue = RoundingPolicy.Money(g.Sum(x => x.Net));
                var cost = RoundingPolicy.Money(g.Sum(x => x.Qty * x.AvgCost));
                var profit = RoundingPolicy.Money(revenue - cost);
                var margin = revenue == 0m ? 0m : RoundingPolicy.Percent(profit / revenue * 100m);
                var sellsWell = maxQty > 0m && qty >= maxQty * 0.4m;
                return new ProfitableItemRow(g.Key.Sku, g.Key.Name, qty, revenue, cost, profit, margin,
                    sellsWell && margin < 15m);
            })
            .OrderByDescending(r => r.Profit)
            .Take(take)
            .ToList();

        return new ProfitableItemsReport(from, to, rows, RoundingPolicy.Money(rows.Sum(r => r.Revenue)),
            RoundingPolicy.Money(rows.Sum(r => r.Profit)));
    }

    // ================= بند ١٦٤: تحليل أسباب فقد المبيعات =================

    public async Task<LostSalesReport> LostSalesAsync(DateOnly from, DateOnly to,
        CancellationToken cancellationToken = default)
    {
        var rows = new List<LostSaleRow>();

        var fromDate = from;
        var toDate = to;
        var quotes = await (from quote in _db.Quotes
                            join customer in _db.Customers on quote.CustomerId equals customer.Id
                            where !quote.IsDeleted && quote.QuoteDate >= fromDate && quote.QuoteDate <= toDate
                                  && (quote.Status == "rejected" || quote.Status == "expired")
                            select new { quote.QuoteNumber, customer.Name, quote.Status, quote.Total, quote.QuoteDate })
            .ToListAsync(cancellationToken);
        rows.AddRange(quotes.Select(q => new LostSaleRow(
            q.Status == "expired" ? "عرض سعر منتهي" : "عرض سعر مرفوض", q.QuoteNumber, q.Name,
            q.Status == "expired" ? "انتهت صلاحية العرض" : "العميل رفض العرض", RoundingPolicy.Money(q.Total), q.QuoteDate)));

        var cancelled = await (from invoice in _db.Invoices
                               join customer in _db.Customers on invoice.CustomerId equals customer.Id
                               where !invoice.IsDeleted && invoice.Status == "cancelled"
                                     && invoice.InvoiceDate >= fromDate && invoice.InvoiceDate <= toDate
                               select new { invoice.InvoiceNumber, customer.Name, invoice.Total, invoice.InvoiceDate })
            .ToListAsync(cancellationToken);
        rows.AddRange(cancelled.Select(c => new LostSaleRow("فاتورة ملغية", c.InvoiceNumber, c.Name,
            "إلغاء بعد الإصدار", RoundingPolicy.Money(c.Total), c.InvoiceDate)));

        // أصناف مطلوبة في أوامر مفتوحة ومخزونها صفر أو أقل من الحد الأدنى.
        var shortages = await (from item in _db.Items
                               join balance in _db.StockBalances on item.Id equals balance.ItemId
                               where !item.IsDeleted && item.IsActive && balance.Qty <= 0m
                               select new { item.Sku, item.Name, item.SalePrice }).ToListAsync(cancellationToken);
        foreach (var shortage in shortages)
        {
            rows.Add(new LostSaleRow("صنف مطلوب مش متوفر", shortage.Sku, "—", shortage.Name,
                RoundingPolicy.Money(shortage.SalePrice), to));
        }

        var byKind = rows.GroupBy(r => r.Kind)
            .ToDictionary(g => g.Key, g => RoundingPolicy.Money(g.Sum(r => r.Value)));
        return new LostSalesReport(from, to, rows.OrderByDescending(r => r.Value).ToList(), byKind,
            RoundingPolicy.Money(rows.Sum(r => r.Value)));
    }

    // ================= بند ١٦٥: الشراء مقابل الاستهلاك =================

    public async Task<PurchaseConsumptionReport> PurchaseVsConsumptionAsync(DateOnly from, DateOnly to,
        CancellationToken cancellationToken = default)
    {
        var fromStamp = LocalDayRange.StartUtc(from);
        var toStamp = LocalDayRange.EndUtcInclusive(to);
        var movements = await (from movement in _db.StockMovements
                               join item in _db.Items on movement.ItemId equals item.Id
                               where movement.CreatedAt >= fromStamp
                                     && movement.CreatedAt <= toStamp
                               select new
                               {
                                   item.Sku, item.Name, item.BaseUnit, movement.MovementType, movement.Qty,
                                   movement.TotalCost
                               }).ToListAsync(cancellationToken);

        if (movements.Count == 0)
            return new PurchaseConsumptionReport(from, to, Array.Empty<PurchaseConsumptionRow>(), 0m, 0m);

        var rows = movements.GroupBy(m => new { m.Sku, m.Name, m.BaseUnit })
            .Select(g =>
            {
                var purchased = g.Where(m => m.MovementType == "in").Sum(m => Math.Abs(m.Qty));
                var consumed = g.Where(m => m.MovementType == "out").Sum(m => Math.Abs(m.Qty));
                var difference = purchased - consumed;
                var pct = purchased == 0m ? 0m : RoundingPolicy.Percent(difference * 100m / purchased);
                var value = RoundingPolicy.Money(g.Where(m => m.MovementType == "in").Sum(m => m.TotalCost)
                                                 - g.Where(m => m.MovementType == "out").Sum(m => m.TotalCost));
                return new PurchaseConsumptionRow(g.Key.Sku, g.Key.Name, g.Key.BaseUnit, purchased, consumed, difference,
                    pct, value);
            })
            .Where(r => r.Purchased > 0m || r.Consumed > 0m)
            .OrderByDescending(r => r.Purchased)
            .ToList();

        return new PurchaseConsumptionReport(from, to, rows,
            RoundingPolicy.Money(rows.Sum(r => r.Purchased)), RoundingPolicy.Money(rows.Sum(r => r.Consumed)));
    }

    // ================= بند ١٦٨: مقارنة سنة بسنة =================

    public async Task<YearOverYearReport> YearOverYearAsync(int? year = null, int? month = null,
        CancellationToken cancellationToken = default)
    {
        var today = _clock.Today;
        var y = year ?? today.Year;
        var m = month ?? today.Month;
        var from = new DateOnly(y, m, 1);
        var to = from.AddMonths(1).AddDays(-1);
        var prevFrom = from.AddYears(-1);
        var prevTo = to.AddYears(-1);

        async Task<decimal> RevenueAsync(DateOnly a, DateOnly b) => await SumInvoicesAsync(a, b, cancellationToken);
        async Task<decimal> CollectedAsync(DateOnly a, DateOnly b) => await SumCollectionsAsync(a, b, cancellationToken);

        var rows = new List<YearCompareRow>
        {
            BuildRow("المبيعات", await RevenueAsync(from, to), await RevenueAsync(prevFrom, prevTo)),
            BuildRow("التحصيل", await CollectedAsync(from, to), await CollectedAsync(prevFrom, prevTo)),
            BuildRow("الربح الإجمالي", await GrossProfitAsync(from, to, cancellationToken),
                await GrossProfitAsync(prevFrom, prevTo, cancellationToken))
        };

        var trend = new List<MonthlyTrendPoint>();
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        for (var i = 11; i >= 0; i--)
        {
            var point = new DateOnly(y, m, 1).AddMonths(-i);
            var pointFrom = point;
            var pointTo = point.AddMonths(1).AddDays(-1);
            trend.Add(new MonthlyTrendPoint(point.ToString("MMM yy", culture),
                await RevenueAsync(pointFrom, pointTo),
                await RevenueAsync(pointFrom.AddYears(-1), pointTo.AddYears(-1))));
        }

        return new YearOverYearReport(y, y - 1, from.ToString("MMMM", culture), from, to, rows, trend);
    }

    private static YearCompareRow BuildRow(string label, decimal current, decimal previous)
    {
        var diff = current - previous;
        var pct = previous == 0m
            ? (current == 0m ? 0m : 100m)
            : Math.Round(diff / Math.Abs(previous) * 100m, 1, MidpointRounding.AwayFromZero);
        return new YearCompareRow(label, RoundingPolicy.Money(current), RoundingPolicy.Money(previous),
            RoundingPolicy.Money(diff), pct);
    }

    // ================= بند ١٦٩: مؤشرات تشغيل الورشة اليومية =================

    public async Task<DailyOpsSnapshot> DailyOpsAsync(DateOnly? today = null,
        CancellationToken cancellationToken = default)
    {
        var day = today ?? _clock.Today;

        var stagesById = await _db.ProductionStages.ToDictionaryAsync(s => s.Id, s => s.Name, cancellationToken);
        var logs = (await _db.ProductionLogs.Where(l => l.WorkDate == day)
                .Select(l => new { l.StageId, l.QtyGood, l.QtyDefect, l.MinutesWorked, l.EmployeeId })
                .ToListAsync(cancellationToken))
            .Select(l => new
            {
                Name = l.StageId is { } id && stagesById.TryGetValue(id, out var name) ? name : "بدون مرحلة",
                l.QtyGood, l.QtyDefect, l.MinutesWorked, l.EmployeeId
            }).ToList();

        var entered = logs.Sum(l => l.QtyGood + l.QtyDefect);
        var exited = await _db.DeliveryNotes.Where(d => d.DeliveryDate == day)
            .SumAsync(d => (int?)d.Qty, cancellationToken) ?? 0;
        var printed = await _db.PrintingStageLogs.Where(s => s.WorkDate == day)
            .SumAsync(s => (int?)s.QtyOut, cancellationToken) ?? 0;
        var minutes = logs.Sum(l => l.MinutesWorked);
        var pieces = logs.Sum(l => l.QtyGood);
        var avgMinutes = pieces > 0 ? Math.Round((decimal)minutes / pieces, 1, MidpointRounding.AwayFromZero) : 0m;

        var present = await _db.Attendance.CountAsync(a => a.WorkDate == day
                                                           && (a.Status == "present" || a.Status == "late"),
            cancellationToken);
        var totalEmployees = await _db.Employees.CountAsync(e => !e.IsDeleted && e.Status == "active", cancellationToken);

        var late = await _db.ProductionOrders.CountAsync(o => !o.IsDeleted && o.DueDate < day
                                                              && !ClosedOrderStatuses.Contains(o.Status),
            cancellationToken);
        var dueToday = await _db.ProductionOrders.CountAsync(o => !o.IsDeleted && o.DueDate == day
                                                                  && !ClosedOrderStatuses.Contains(o.Status),
            cancellationToken);
        var sales = await SumInvoicesAsync(day, day, cancellationToken);
        var collections = await SumCollectionsAsync(day, day, cancellationToken);

        var stages = logs.GroupBy(l => l.Name)
            .Select(g =>
            {
                var good = g.Sum(x => x.QtyGood);
                var stageMinutes = g.Sum(x => x.MinutesWorked);
                return new DailyOpsStageRow(g.Key, g.Sum(x => x.QtyGood + x.QtyDefect), good,
                    good > 0 ? Math.Round((decimal)stageMinutes / good, 1, MidpointRounding.AwayFromZero) : 0m,
                    g.Select(x => x.EmployeeId).Where(id => id != null).Distinct().Count());
            })
            .OrderByDescending(s => s.OutQty)
            .ToList();

        return new DailyOpsSnapshot(day, entered, exited + printed, avgMinutes, present, totalEmployees, late,
            dueToday, RoundingPolicy.Money(sales), RoundingPolicy.Money(collections), stages);
    }
}
