using AllamErp.Shared;
using AllamErp.Domain.Calculators;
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
        // أعمدة التقرير بس: ٦٠ ألف أمر بكائنات كاملة كانت بتتصنّع بلا داعي (قياس ٣٠ ديسمبر).
        var orders = await _db.ProductionOrders.AsNoTracking()
            .Where(o => !o.IsDeleted && o.OrderDate >= from && o.OrderDate <= to)
            .OrderBy(o => o.OrderDate)
            .Select(o => new
            {
                o.Id, o.OrderNumber, o.CustomerId, o.ProductName, o.Qty, o.DeliveredQty,
                o.SalePrice, o.EstimatedCost, o.PrintingCostPerPiece
            })
            .ToListAsync(cancellationToken);

        // أوامر DTF مش أوامر تشغيل ولا أوامر طباعة، فالتقرير كان ناقصه قسم كامل — والربح يبان مضخّم.
        // بنقراها من جداولها بنفس أعمدة الصف: مواد (الصرف الفعلي، وإلا التقديري) · عمالة ·
        // مصاريف مباشرة (كهرباء وصيانة وماكينة وإيجار) · هالك.
        var dtfOrders = await _db.DtfOrders.AsNoTracking()
            .Where(o => !o.IsDeleted && o.OrderDate >= from && o.OrderDate <= to
                        && o.Status != DtfStatus.Cancelled && o.Status != DtfStatus.Draft)
            .OrderBy(o => o.OrderDate)
            .Select(o => new
            {
                o.Id, o.OrderNumber, o.CustomerId, o.JobName, o.QtyRequired, o.QtyProduced,
                o.SellingPriceTotal, o.EstimatedCostTotal
            })
            .ToListAsync(cancellationToken);

        if (orders.Count == 0 && dtfOrders.Count == 0)
            return new OrderActualCostReport(from, to, Array.Empty<OrderActualCostRow>());

        // كل الاستعلامات بتوصل لنفس نطاق الأوامر بـjoin مش بقائمة مفاتيح: ٦٠ ألف أمر كانت
        // بتعمل "too many SQL variables" على SQLite (قياس ٣٠ ديسمبر).
        var orderScope = _db.ProductionOrders
            .Where(o => !o.IsDeleted && o.OrderDate >= from && o.OrderDate <= to);

        var customerRows = await (from o in orderScope
                                  join c in _db.Customers on o.CustomerId equals c.Id
                                  select new { c.Id, c.Name })
            .Distinct().ToListAsync(cancellationToken);
        var customers = customerRows.GroupBy(x => x.Id).ToDictionary(g => g.Key, g => g.First().Name);

        // التجميع لكل أمر في SQL بدل سحب ٥٠٠ ألف سطر خامات للذاكرة.
        var issueLines = await (from issue in _db.MaterialIssues
                                join line in _db.MaterialIssueLines on issue.Id equals line.IssueId
                                join o in orderScope on issue.ProductionOrderId equals o.Id
                                where issue.Status == "posted"
                                group line by issue.ProductionOrderId into g
                                select new { OrderId = g.Key, Cost = g.Sum(x => x.TotalCost) })
            .ToListAsync(cancellationToken);

        var wages = await (from l in _db.ProductionLogs
                           join o in orderScope on l.ProductionOrderId equals o.Id
                           group l by l.ProductionOrderId into g
                           select new { OrderId = g.Key, Wage = g.Sum(x => x.Wage) }).ToListAsync(cancellationToken);

        var jobs = await (from j in _db.PrintingJobs
                          join o in orderScope on j.ProductionOrderId!.Value equals o.Id
                          select new { j.Id, OrderId = o.Id, j.QtyPrinted, j.CostPerPiece, j.MaterialActualCost })
            .ToListAsync(cancellationToken);

        var waste = await (from w in _db.WasteLogs
                           join o in orderScope on w.ProductionOrderId!.Value equals o.Id
                           group w by w.ProductionOrderId!.Value into g
                           select new { OrderId = g.Key, Value = g.Sum(x => x.CostValue) }).ToListAsync(cancellationToken);

        var deliveries = await (from d in _db.DeliveryNotes
                                join o in orderScope on d.ProductionOrderId equals o.Id
                                group d by d.ProductionOrderId into g
                                select new { OrderId = g.Key, Qty = g.Sum(x => x.Qty) }).ToListAsync(cancellationToken);

        // تجميع مرة واحدة في ديكشنري: قبل كده كل أمر كان بيدوّر على سطوره في كل قائمة،
        // و٦٠ ألف أمر × ٥٠٠ ألف سطر خامات طلّعوا التقرير ١١٤ ثانية (قياس ٣٠ ديسمبر).
        var materialByOrder = issueLines.ToDictionary(i => i.OrderId, i => i.Cost);
        var wageByOrder = wages.GroupBy(w => w.OrderId).ToDictionary(g => g.Key, g => g.Sum(x => x.Wage));
        var wasteByOrder = waste.GroupBy(w => w.OrderId).ToDictionary(g => g.Key, g => g.Sum(x => x.Value));
        var deliveredByOrder = deliveries.GroupBy(d => d.OrderId).ToDictionary(g => g.Key, g => g.Sum(x => x.Qty));
        var jobsByOrder = jobs.GroupBy(j => j.OrderId).ToDictionary(g => g.Key, g => g.ToList());

        // أساس التكلفة لكل أمر: هل فيه أمر طباعة مربوط بياخد خامات تقديرية أو عمالة مش مسجّلة؟
        var jobIds = jobs.Select(j => j.Id).Distinct().ToList();
        var jobCosts = await new PrintingJobCostService(_db).ComputeAsync(jobIds, cancellationToken);

        var rows = new List<OrderActualCostRow>();
        foreach (var order in orders)
        {
            var material = materialByOrder.TryGetValue(order.Id, out var materialValue) ? materialValue : 0m;
            var labour = wageByOrder.TryGetValue(order.Id, out var wageValue) ? wageValue : 0m;
            var orderJobs = jobsByOrder.TryGetValue(order.Id, out var orderJobList) ? orderJobList : new();
            // الطباعة بتعريف واحد (PrintingJobCostService) ناقص أجور مراحل أمر الإنتاج — نفس حصتها
            // جوه الأمر. قبل كده كان جمع تالت (خامات + بنود) من غير أجور السلك ولا الماكينة ولا الهالك.
            var printing = orderJobs.Sum(j => jobCosts.TryGetValue(j.Id, out var jobCost)
                ? PrintingJobCostService.OrderShare(jobCost)
                : 0m);
            if (printing == 0m && order.PrintingCostPerPiece > 0m) printing = order.PrintingCostPerPiece * order.Qty;
            var wasteCost = wasteByOrder.TryGetValue(order.Id, out var wasteValue) ? wasteValue : 0m;

            var total = material + labour + printing + wasteCost;
            var delivered = deliveredByOrder.TryGetValue(order.Id, out var deliveredValue) ? deliveredValue : 0;
            // «فعلي/قطعة» على المسلَّم بس. مفيش تسليم ⇒ مجهول: القسمة على المطلوب كانت بتعرض
            // تنبؤ («لو سلّمت كله») كأنه تكلفة فعلية، جنب عمود بيقول «المسلّم = 0».
            decimal? perPiece = delivered > 0 ? RoundingPolicy.Money(total / delivered) : null;
            var estimated = order.Qty > 0 ? RoundingPolicy.Money(order.EstimatedCost / order.Qty) : 0m;
            decimal? margin = perPiece is decimal perPieceValue && order.SalePrice > 0m
                ? RoundingPolicy.Percent((order.SalePrice - perPieceValue) / order.SalePrice * 100m)
                : null;

            var incomplete = orderJobs.Any(j => jobCosts.TryGetValue(j.Id, out var jc)
                                               && (!jc.MaterialsActual || !jc.LaborRecorded));
            // مفيش أي مصدر تكلفة على الأمر: الرقم صفر لأن مفيش تكلفة مسجّلة، مش «فعلي».
            var costMissing = material <= 0m && labour <= 0m && printing <= 0m && wasteCost <= 0m;
            rows.Add(new OrderActualCostRow(order.OrderNumber,
                customers.TryGetValue(order.CustomerId, out var name) ? name : "—", order.ProductName, order.Qty,
                delivered, RoundingPolicy.Money(material), RoundingPolicy.Money(labour), RoundingPolicy.Money(printing),
                RoundingPolicy.Money(wasteCost), RoundingPolicy.Money(total), perPiece, estimated, order.SalePrice, margin,
                incomplete, costMissing));
        }

        if (dtfOrders.Count > 0)
        {
            var dtfScope = _db.DtfOrders.Where(o => !o.IsDeleted && o.OrderDate >= from && o.OrderDate <= to
                                                    && o.Status != DtfStatus.Cancelled && o.Status != DtfStatus.Draft);

            // أسماء العملاء بـjoin على نفس نطاق الأوامر — نفس قاعدة باقي الاستعلامات (مفيش قوائم مفاتيح).
            var dtfCustomerRows = await (from o in dtfScope
                                         join c in _db.Customers on o.CustomerId equals c.Id
                                         select new { c.Id, c.Name })
                .Distinct().ToListAsync(cancellationToken);
            var dtfCustomers = dtfCustomerRows.GroupBy(x => x.Id)
                .ToDictionary(g => g.Key, g => g.First().Name);

            var dtfCostLines = await (from line in _db.DtfOrderCostLines
                                      join o in dtfScope on line.OrderId equals o.Id
                                      select new { line.OrderId, line.Category, line.Amount })
                .ToListAsync(cancellationToken);

            foreach (var order in dtfOrders)
            {
                var orderLines = dtfCostLines.Where(l => l.OrderId == order.Id).ToList();
                decimal SumOf(params string[] categories)
                {
                    var set = categories.ToHashSet(StringComparer.Ordinal);
                    return orderLines.Where(l => set.Contains(l.Category)).Sum(l => l.Amount);
                }

                // نفس قاعدة أرباح الأقسام: الصرف الفعلي لو موجود، وإلا التقديري.
                var actualMaterials = SumOf(DtfCostCategory.MaterialIssue);
                var estimatedMaterials = SumOf(DtfCostCategory.Materials);
                var material = actualMaterials > 0m ? actualMaterials : estimatedMaterials;
                var labour = SumOf(DtfCostCategory.Labour);
                var directExpenses = SumOf(DtfCostCategory.Electricity, DtfCostCategory.Maintenance,
                    DtfCostCategory.Machine, DtfCostCategory.Rent);
                var wasteCost = SumOf(DtfCostCategory.Waste);

                var total = material + labour + directExpenses + wasteCost;
                // نفس قاعدة أمر الإنتاج: على **المنتَج** بس، ومفيش إنتاج ⇒ مجهول.
                var produced = order.QtyProduced;
                decimal? perPiece = produced > 0 ? RoundingPolicy.Money(total / produced) : null;
                var estimated = order.QtyRequired > 0
                    ? RoundingPolicy.Money(order.EstimatedCostTotal / order.QtyRequired)
                    : 0m;
                decimal? salePerPiece = produced > 0
                    ? RoundingPolicy.Money(order.SellingPriceTotal / produced)
                    : null;
                decimal? margin = salePerPiece is decimal saleValue and > 0m && perPiece is decimal dtfPerPiece
                    ? RoundingPolicy.Percent((saleValue - dtfPerPiece) / saleValue * 100m)
                    : null;

                // من غير سند صرف فعلي، رقم المواد تقديري — والصف لازم يقول كده.
                var incomplete = actualMaterials == 0m;

                rows.Add(new OrderActualCostRow(order.OrderNumber,
                    dtfCustomers.TryGetValue(order.CustomerId, out var dtfCustomer) ? dtfCustomer : "—",
                    order.JobName, order.QtyRequired, order.QtyProduced,
                    RoundingPolicy.Money(material), RoundingPolicy.Money(labour), RoundingPolicy.Money(directExpenses),
                    RoundingPolicy.Money(wasteCost), RoundingPolicy.Money(total), perPiece, estimated, salePerPiece,
                    margin, incomplete));
            }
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

        var matFrom = from;
        var matTo = to;

        // كل الفلاتر دي كانت بتتبعت كقوائم Contains: أكتر من ٩٩٩ صنف بيرمي
        // "too many SQL variables" ويسقط التقرير بالكامل. بقت استعلامات فرعية.
        var lines = await (from line in _db.MaterialIssueLines
                           join issue in _db.MaterialIssues on line.IssueId equals issue.Id
                           join item in _db.Items on line.ItemId equals item.Id
                           where issue.Status == "posted" && issue.IssueDate >= matFrom && issue.IssueDate <= matTo
                           select new { line.IssueId, line.ItemId, item.Name, item.BaseUnit, line.Qty, line.TotalCost })
            .ToListAsync(cancellationToken);

        var orders = await (from o in _db.ProductionOrders
                            join i in _db.MaterialIssues on o.Id equals i.ProductionOrderId
                            where i.Status == "posted" && i.IssueDate >= matFrom && i.IssueDate <= matTo
                            select new { o.Id, o.OrderNumber, o.CustomerId, o.Qty }).Distinct()
            .ToListAsync(cancellationToken);
        // عملاء أوامر الفترة نفسها كاستعلام — قائمة الأعميل (٣٠ ألف) كانت بتكسر الحد.
        var customers = await (from cst in _db.Customers
                               join o in _db.ProductionOrders on cst.Id equals o.CustomerId
                               join i in _db.MaterialIssues on o.Id equals i.ProductionOrderId
                               where i.Status == "posted" && i.IssueDate >= matFrom && i.IssueDate <= matTo
                               select new { cst.Id, cst.Name }).Distinct()
            .ToDictionaryAsync(x => x.Id, x => x.Name, cancellationToken);

        var jobs = await (from j in _db.PrintingJobs
                          join i in _db.MaterialIssues on j.Id equals i.PrintingJobId
                          where i.Status == "posted" && i.IssueDate >= matFrom && i.IssueDate <= matTo
                          select new { j.Id, j.ProductionOrderId, j.QtyPrinted }).Distinct()
            .ToListAsync(cancellationToken);
        var colorAreas = await (from c in _db.PrintingJobColors
                                join i in _db.MaterialIssues on c.JobId equals i.PrintingJobId
                                where i.Status == "posted" && i.IssueDate >= matFrom && i.IssueDate <= matTo
                                select new { c.JobId, c.PrintAreaCm2 }).Distinct()
            .ToListAsync(cancellationToken);

        // المساحة المطبوعة لكل أمر (م²): مساحة الطباعة × الكمية المطبوعة لكل لون.
        var printedM2ByOrder = new Dictionary<int, decimal>();
        foreach (var job in jobs)
        {
            var areaCm2 = colorAreas.Where(c => c.JobId == job.Id).Sum(c => c.PrintAreaCm2);
            var m2 = areaCm2 > 0m ? areaCm2 * job.QtyPrinted / 10000m : 0m;
            if (job.ProductionOrderId is not { } orderId) continue;
            printedM2ByOrder[orderId] = printedM2ByOrder.GetValueOrDefault(orderId) + m2;
        }

        // فهرسة مرة واحدة: الحلقة القديمة كانت بتلف على كل أمر وتعيد مسح كل السطور
        // (٣٠ ألف أمر × ١٢٠ ألف سطر) فالتقرير كان بيعدّي الدقيقة.
        var issueIdsByOrder = issues.Where(i => i.ProductionOrderId > 0)
            .GroupBy(i => i.ProductionOrderId)
            .ToDictionary(g => g.Key, g => g.Select(x => x.Id).ToList());
        var linesByIssue = lines.ToLookup(l => l.IssueId);

        var rows = new List<OrderMaterialRow>();
        foreach (var order in orders)
        {
            var orderLines = issueIdsByOrder.TryGetValue(order.Id, out var orderIssueIds)
                ? orderIssueIds.SelectMany(id => linesByIssue[id]).ToList()
                : lines.Take(0).ToList();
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

        var finalRows = rows.OrderByDescending(r => r.IssuedValue).ToList();
        return new MaterialConsumptionReport(from, to, finalRows, totals);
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

        // نفس فلتر الأوامر المخططة كاستعلام فرعي — قائمة الأوامر (١٥٠ ألف) كانت بتكسر الاستعلام.
        var plannedFrom = from;
        var plannedTo = to;
        var progress = await (from p in _db.OrderStageProgress
                              join o in _db.ProductionOrders on p.ProductionOrderId equals o.Id
                              where !o.IsDeleted && o.Status != "cancelled" &&
                                    o.OrderDate <= plannedTo && o.DueDate >= plannedFrom
                              select new { p.StageId, p.ProductionOrderId, p.QtyCompleted })
            .ToListAsync(cancellationToken);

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
        // أعمدة التقرير بس: كيانات الأوامر كاملة (٦٠ ألف أمر) كانت بتتصنّع بلا داعي.
        var orders = await _db.ProductionOrders.AsNoTracking()
            .Where(o => !o.IsDeleted && o.OrderDate >= from && o.OrderDate <= to && o.Status != "cancelled")
            .Select(o => new
            {
                o.Id, o.Department, o.Qty, o.ActualCost, o.EstimatedCost, o.SalePrice, o.DueDate, o.Status
            })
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
        // نطاق الأوامر كاستعلام مش كقائمة مفاتيح: ٦٠ ألف أمر في Contains بيعمل
        // "too many SQL variables" على SQLite (حد المتغيرات ٩٩٩)، والتقرير كان بيفشل خالص.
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
            // HashSet مش List: البحث الخطي في قائمة كانت بتخلي الفلترة O(عدد السطور × عدد الأوامر)
            // لكل قسم — ده كان معظم زمن التقرير (٤٠٠ ألف سطر إنتاج × آلاف الأوامر).
            var ids = group.Select(o => o.Id).ToHashSet();
            // الأوامر المقفولة تكلفتها المثبتة بتحتوي تكلفة شغلانات الطباعة المربوطة بيها،
            // فجمعها تاني من groupJobs كان بيضيفها مرتين على القسم.
            var lockedOrderIds = group.Where(o => OrderCostLock.IsLocked(o.Status, o.ActualCost))
                .Select(o => o.Id).ToHashSet();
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
                       + groupJobs
                           .Where(j => j.ProductionOrderId is not { } linked || !lockedOrderIds.Contains(linked))
                           .Sum(j => j.ActualCost);
            var revenue = group.Sum(o => o.SalePrice * o.Qty);
            var deptWaste = waste.Where(w => (w.ProductionOrderId is { } id && ids.Contains(id))
                                             || (w.PrintingJobId is { } jid && jobIds.Contains(jid)))
                .Sum(w => w.Qty);
            var wastePct = good + defect + deptWaste == 0
                ? 0m
                : RoundingPolicy.Percent((defect + deptWaste) * 100m / (good + defect + deptWaste));
            var efficiency = good + defect == 0 ? 0m : RoundingPolicy.Percent(good * 100m / (good + defect));
            var late = group.Count(o => o.DueDate < today && !ProductionDoneStatuses.Contains(o.Status));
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
        // التجميع في قاعدة البيانات: تحميل كل سطور الفواتير في الفترة (٦٠٠ ألف سطر)
        // كان بيكلف ٥ ثواني، والنتيجة ٥٠ صنف بس.
        // تجميع بالصنف بس في SQL (بدون join على الأصناف) — الاسم والتكلفة بيتبنوا في الذاكرة.
        var grouped = await (from line in _db.InvoiceLines
                             join invoice in _db.Invoices on line.InvoiceId equals invoice.Id
                             where !invoice.IsDeleted && invoice.Status != "cancelled"
                                   && invoice.InvoiceDate >= fromDate && invoice.InvoiceDate <= toDate
                                   && line.ItemId != null
                             group new { line.Qty, line.Net } by line.ItemId
                             into g
                             select new
                             {
                                 ItemId = g.Key,
                                 // decimal مش double: الأعمدة مخزّنة INTEGER ×10^4، والتحويل لـdouble
                                 // في SQL بيتخطى محوّل القيمة فيرجّع الأرقام ×10000.
                                 Qty = g.Sum(x => x.Qty),
                                 Revenue = g.Sum(x => x.Net)
                             }).ToListAsync(cancellationToken);

        var itemsById = await _db.Items.AsNoTracking()
            .Select(i => new { i.Id, i.Sku, i.Name, i.AvgCost })
            .ToDictionaryAsync(i => i.Id, cancellationToken);

        // إجمالي سطور الفترة كلها (مربوطة بصنف أو لأ). الفرق بينه وبين اللي اتجمّع فوق هو
        // البنود اللي مش مربوطة بصنف — والطرح ده مايعتمدش على معنى NULL في القاعدة ولا على
        // طريقة تخزين ItemId، فمستحيل يضيّع إيراد.
        var allLines = await (from line in _db.InvoiceLines.AsNoTracking()
                              join invoice in _db.Invoices.AsNoTracking() on line.InvoiceId equals invoice.Id
                              where !invoice.IsDeleted && invoice.Status != "cancelled"
                                    && invoice.InvoiceDate >= fromDate && invoice.InvoiceDate <= toDate
                              select new { line.Qty, line.Net }).ToListAsync(cancellationToken);

        var unlinkedQty = allLines.Sum(l => l.Qty) - grouped.Sum(g => g.Qty);
        var unlinkedRevenue = RoundingPolicy.Money(allLines.Sum(l => l.Net) - grouped.Sum(g => g.Revenue));

        // سطر مربوط بصنف مش موجود في جدول الأصناف (٠ أو صنف محذوف) — مش صنف حقيقي،
        // فبيتجمع مع «بدون صنف» بدل ما يظهر بصف «— —».
        foreach (var dangling in grouped.Where(g => g.ItemId is not int gid || !itemsById.ContainsKey(gid)))
        {
            unlinkedQty += dangling.Qty;
            unlinkedRevenue = RoundingPolicy.Money(unlinkedRevenue + dangling.Revenue);
        }

        // مفيش سطور خالص = تقرير فاضي فعلًا.
        // (لو فيه بنود من غير صنف بس، لازم نكمل عشان الإيراد يظهر بدل ما يختفي.)
        if (grouped.Count == 0 && unlinkedRevenue == 0m)
            return new ProfitableItemsReport(from, to, Array.Empty<ProfitableItemRow>(), 0m, 0m);

        var linkedGroups = grouped.Where(g => g.ItemId is int gid2 && itemsById.ContainsKey(gid2)).ToList();
        var maxQty = linkedGroups.Count == 0 ? 0m : linkedGroups.Max(g => g.Qty);
        var rows = linkedGroups
            .Select(g =>
            {
                var qty = g.Qty;
                var revenue = RoundingPolicy.Money(g.Revenue);
                // التكلفة = متوسط تكلفة الصنف × الكمية (نفس معنى sum(Qty × AvgCost) لأن المتوسط ثابت للصنف).
                var avgCost = g.ItemId is { } id && itemsById.TryGetValue(id, out var it) ? it.AvgCost : 0m;
                var cost = RoundingPolicy.Money(qty * avgCost);
                var profit = RoundingPolicy.Money(revenue - cost);
                var margin = revenue == 0m ? 0m : RoundingPolicy.Percent(profit / revenue * 100m);
                // متوسط تكلفة صفر = تكلفة الصنف مش مسجّلة خالص، مش تكلفة صفر. الربح هنا = الإيراد
                // بالحرف، فالشاشة بتعرض «—» بدل رقم بيدّي هامش ١٠٠٪ على صنف تكلفته مجهولة.
                var costMissing = avgCost <= 0m;
                var sellsWell = maxQty > 0m && qty >= maxQty * 0.4m;
                var sku = g.ItemId is { } sid && itemsById.TryGetValue(sid, out var item) ? item.Sku : "—";
                var name = g.ItemId is { } nid && itemsById.TryGetValue(nid, out var item2) ? item2.Name : "—";
                return new ProfitableItemRow(sku, name, qty, revenue, cost, profit, margin,
                    sellsWell && margin < 15m, costMissing);
            })
            .OrderByDescending(r => r.Profit)
            .Take(take)
            .ToList();

        // تكلفة البند اللي من غير صنف مش معروفة، فمش بننسب له ربح (صفر) — الإيراد بس هو اللي بيتحسب.
        if (unlinkedRevenue != 0m)
            rows.Add(new ProfitableItemRow("—", "بنود من غير صنف (التكلفة مش مسجّلة)", unlinkedQty, unlinkedRevenue,
                0m, 0m, 0m, false, CostMissing: true));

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
        // التجميع في القاعدة بدل تحميل ٤٠٠ ألف حركة مخزون في الذاكرة وتجميعها: النتيجة صف لكل
        // صنف (١٥ ألف) مش صف لكل حركة.
        var grouped = await (from movement in _db.StockMovements
                             join item in _db.Items on movement.ItemId equals item.Id
                             where movement.CreatedAt >= fromStamp
                                   && movement.CreatedAt <= toStamp
                             group movement by new { item.Sku, item.Name, item.BaseUnit } into g
                             select new
                             {
                                 g.Key.Sku,
                                 g.Key.Name,
                                 g.Key.BaseUnit,
                                 InQty = g.Sum(m => m.MovementType == "in" ? m.Qty : 0m),
                                 OutQty = g.Sum(m => m.MovementType == "out" ? m.Qty : 0m),
                                 InValue = g.Sum(m => m.MovementType == "in" ? m.TotalCost : 0m),
                                 OutValue = g.Sum(m => m.MovementType == "out" ? m.TotalCost : 0m)
                             }).ToListAsync(cancellationToken);

        var rowsFinal = grouped
            .Select(g =>
            {
                var purchased = Math.Abs(g.InQty);
                var consumed = Math.Abs(g.OutQty);
                var difference = purchased - consumed;
                return new PurchaseConsumptionRow(g.Sku, g.Name, g.BaseUnit, purchased, consumed, difference,
                    purchased == 0m ? 0m : RoundingPolicy.Percent(difference * 100m / purchased),
                    RoundingPolicy.Money(g.InValue - g.OutValue));
            })
            .Where(r => r.Purchased > 0m || r.Consumed > 0m)
            .OrderByDescending(r => r.Purchased)
            .ToList();

        return new PurchaseConsumptionReport(from, to, rowsFinal,
            RoundingPolicy.Money(rowsFinal.Sum(r => r.Purchased)), RoundingPolicy.Money(rowsFinal.Sum(r => r.Consumed)));
    }

    // ================= بند ١٦٨: مقارنة سنة بسنة =================

    // أسماء الشهور عربي والسنة أرقام غربية — المصدر الواحد AllamErp.Shared.MonthOptions:
    // نسختين من نفس اللستة = واحدة بتتصلح والتانية لأ.
    private static string[] ArabicMonths => AllamErp.Shared.MonthOptions.ArabicMonths;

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

        // الربح بنفس أساس المبيعات (الفواتير) — القيود ليها إيرادها في مكانها تحت اسم واضح.
        var profitNow = await InvoiceProfitAsync(from, to, cancellationToken);
        var profitPrev = await InvoiceProfitAsync(prevFrom, prevTo, cancellationToken);
        var rows = new List<YearCompareRow>
        {
            BuildRow("المبيعات", await RevenueAsync(from, to), await RevenueAsync(prevFrom, prevTo)),
            BuildRow("التحصيل", await CollectedAsync(from, to), await CollectedAsync(prevFrom, prevTo)),
            BuildRow("الربح الإجمالي", profitNow.Profit, profitPrev.Profit)
        };

        var trend = new List<MonthlyTrendPoint>();
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        for (var i = 11; i >= 0; i--)
        {
            var point = new DateOnly(y, m, 1).AddMonths(-i);
            var pointFrom = point;
            var pointTo = point.AddMonths(1).AddDays(-1);
            trend.Add(new MonthlyTrendPoint($"{ArabicMonths[point.Month - 1]} {point.ToString("yy", culture)}",
                await RevenueAsync(pointFrom, pointTo),
                await RevenueAsync(pointFrom.AddYears(-1), pointTo.AddYears(-1))));
        }

        return new YearOverYearReport(y, y - 1, ArabicMonths[from.Month - 1], from, to, rows, trend,
            profitNow.MissingCost);
    }

    private static YearCompareRow BuildRow(string label, decimal current, decimal previous)
    {
        var diff = current - previous;
        // نسبة من أساس صفر مالهاش معنى رياضي (١٠٠٪ وهمية). بنعلّم الصف «جديد» والشاشة بتعرضها كده.
        var newBaseline = previous == 0m && current != 0m;
        var pct = newBaseline
            ? 0m
            : previous == 0m
                ? 0m
                : Math.Round(diff / Math.Abs(previous) * 100m, 1, MidpointRounding.AwayFromZero);
        return new YearCompareRow(label, RoundingPolicy.Money(current), RoundingPolicy.Money(previous),
            RoundingPolicy.Money(diff), pct, newBaseline);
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
        // «المطبوع» = سجلات مرحلة الطباعة على أوامر إنتاج أوامر السلك — نفس الرقم القديم بالحرف.
        var silkOrderIds = _db.PrintingJobs.AsNoTracking()
            .Where(j => !j.IsDeleted && j.ProductionOrderId != null)
            .Select(j => j.ProductionOrderId!.Value);
        var printed = await _db.ProductionLogs.AsNoTracking()
            .Where(l => l.WorkDate == day && l.StageId != null && silkOrderIds.Contains(l.ProductionOrderId))
            .Join(_db.ProductionStages.AsNoTracking(), l => l.StageId, stage => (int?)stage.Id,
                (l, stage) => new { l.QtyGood, stage.Name })
            .Where(x => x.Name == "طباعة")
            .SumAsync(x => (int?)x.QtyGood, cancellationToken) ?? 0;
        var minutes = logs.Sum(l => l.MinutesWorked);
        var pieces = logs.Sum(l => l.QtyGood);
        var avgMinutes = pieces > 0 ? Math.Round((decimal)minutes / pieces, 1, MidpointRounding.AwayFromZero) : 0m;

        var present = await _db.Attendance.CountAsync(a => a.WorkDate == day
                                                           && (a.Status == "present" || a.Status == "late"),
            cancellationToken);
        var totalEmployees = await _db.Employees.CountAsync(e => !e.IsDeleted && e.Status == "active", cancellationToken);

        var late = await _db.ProductionOrders.CountAsync(o => !o.IsDeleted && o.DueDate < day
                                                              && !ProductionDoneStatuses.Contains(o.Status),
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
