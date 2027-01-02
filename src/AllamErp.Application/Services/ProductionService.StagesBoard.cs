using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using AllamErp.Domain.Calculators;

namespace AllamErp.Application.Services;

/// <summary>خلية مرحلة في جدول المراحل: منجز المرحلة، المتاح لها، المتبقي عليها، ونسبتها.</summary>
public sealed record StageScheduleCell(int StageId, string StageName, int SortOrder, int QtyCompleted,
    int QtyAvailable, int QtyRemaining, decimal CompletionPct, string Status, DateOnly? StartDate,
    DateOnly? EndDate, bool IsComplete, bool IsBottleneck);

/// <summary>أمر واحد في جدول المراحل: كل مراحله في صف واحد + الإنجاز الكلي وعنق الزجاجة.</summary>
public sealed record OrderStagesRow(int OrderId, string OrderNumber, string? ProductName, string CustomerName,
    string Department, DateOnly OrderDate, DateOnly DueDate, int Qty, int RemainingQty,
    decimal OverallCompletionPct, string? BottleneckStage, string CurrentStageName, string Status,
    bool IsLate, int DaysLate, IReadOnlyList<StageScheduleCell> Stages);

/// <summary>الجدول كله: الأوامر النشطة بمراحلها + إجماليات الرأس.</summary>
public sealed record StagesBoard(IReadOnlyList<OrderStagesRow> Orders, int ActiveOrders, int ActivePieces,
    int LateOrders, string? TopBottleneck, decimal AverageCompletionPct);

/// <summary>تقدم مرحلة كصف خفيف (مش كائن EF) — ٣٠٠ ألف صف بيتقروا مرة واحدة للوحة كلها.</summary>
internal readonly record struct StageProgressRow(int ProductionOrderId, int StageId, int QtyCompleted,
    string Status, DateOnly? StartDate, DateOnly? EndDate);

/// <summary>صفحة من جدول المراحل: الرأس محسوب على كل النطاق، والصفوف صفحة واحدة بس.</summary>
public sealed record StagesBoardPage(StagesBoard Board, int Page, int PageSize, int TotalOrders)
{
    public int PageCount => PageSize <= 0 ? 1 : Math.Max(1, (TotalOrders + PageSize - 1) / PageSize);
    public bool HasNext => Page < PageCount;
    public bool HasPrevious => Page > 1;
}

/// <summary>
/// جدول المراحل: نفس منطق المشروع القديم (خطوط سير الأوردرات ونسب إنجاز المراحل)،
/// يعني المتاح للمرحلة = منجز المرحلة اللي قبلها ناقص منجزها، وعنق الزجاجة = أكبر كمية
/// واقفة عند مرحلة لسه ما خلصتش، والإنجاز الكلي = نسبة آخر مرحلة في التسلسل.
/// </summary>
public sealed partial class ProductionService
{
    public async Task<StagesBoard> StagesBoardAsync(string? department = null, int? stageId = null,
        string? period = null, DateOnly? month = null, CancellationToken cancellationToken = default)
    {
        var query = _db.ProductionOrders.AsNoTracking()
            .Where(o => !o.IsDeleted && o.Status != "delivered" && o.Status != "cancelled" && o.Status != "closed");

        if (!string.IsNullOrWhiteSpace(department) && department is not ("all" or "كل الأقسام"))
        {
            query = query.Where(o => o.Department == department);
        }

        // الفترة الافتراضية للشاشة = الشهر الحالي: اللوحة على ٦٠ ألف أمر مش شاشة عملية،
        // والفلتر بيرجعها لآلاف (قرار المستخدم ٣٠ ديسمبر).
        if (month is { } monthValue)
        {
            var monthFrom = new DateOnly(monthValue.Year, monthValue.Month, 1);
            var monthTo = monthFrom.AddMonths(1);
            query = query.Where(o => o.OrderDate >= monthFrom && o.OrderDate < monthTo);
        }

        // تحميل نحيف: أعمدة الجدول اللي بيتعرض بس (٣٠ عمود × ٦٠ ألف أمر كانت بتتصنّع ككائنات كاملة)،
        // والتقدم كصفوف خفيفة في استعلام واحد بدل Include بكائنات كاملة (كان ٥.٩ ثانية).
        var orders = await query
            .Select(o => new ProductionOrder
            {
                Id = o.Id, OrderNumber = o.OrderNumber, ProductName = o.ProductName,
                CustomerId = o.CustomerId, Department = o.Department, OrderDate = o.OrderDate,
                DueDate = o.DueDate, Qty = o.Qty, Status = o.Status
            })
            .ToListAsync(cancellationToken);
        // المراحل غير النشطة مالها خلية في الجدول، فسطورها بتتفلتر في SQL قبل ما تتحمّل.
        var progressRows = await (from progress in _db.OrderStageProgress.AsNoTracking()
                                  join stage in _db.ProductionStages.AsNoTracking() on progress.StageId equals stage.Id
                                  join order in query on progress.ProductionOrderId equals order.Id
                                  where stage.IsActive
                                  select new StageProgressRow(progress.ProductionOrderId, progress.StageId,
                                      progress.QtyCompleted, progress.Status, progress.StartDate, progress.EndDate))
            .ToListAsync(cancellationToken);
        var progressByOrder = progressRows.GroupBy(p => p.ProductionOrderId)
            .ToDictionary(g => g.Key, g => g.ToArray());

        var stages = await _db.ProductionStages.AsNoTracking()
            .Where(s => s.IsActive).OrderBy(s => s.SortOrder).ToListAsync(cancellationToken);

        var customerIds = orders.Select(o => o.CustomerId).Distinct().ToList();
        var customers = await _db.Customers.AsNoTracking()
            .Where(c => customerIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);

        var today = _clock.Today;
        var rows = new List<OrderStagesRow>();

        foreach (var order in orders)
        {
            var cells = BuildStageCells(order, stages,
                progressByOrder.TryGetValue(order.Id, out var orderProgress) ? orderProgress : Array.Empty<StageProgressRow>());
            if (cells.Count == 0) continue;

            // فلتر المرحلة: الأمر بيظهر بس لو المرحلة المختارة لسه عليها شغل (مش مكتملة).
            if (stageId is int wanted && wanted > 0
                && cells.Where(c => c.StageId == wanted).All(c => c.IsComplete))
            {
                continue;
            }

            var last = cells[^1];
            var remaining = Math.Max(0, order.Qty - last.QtyCompleted);
            var isLate = order.DueDate < today && remaining > 0;
            var daysLate = isLate ? today.DayNumber - order.DueDate.DayNumber : 0;

            if (period switch
            {
                "متأخر" => !isLate,
                "الأسبوع" => order.DueDate > today.AddDays(7) && !isLate,
                _ => false
            })
            {
                continue;
            }

            var current = cells.FirstOrDefault(c => !c.IsComplete);
            rows.Add(new OrderStagesRow(order.Id, order.OrderNumber, order.ProductName,
                customers.TryGetValue(order.CustomerId, out var name) ? name : "—",
                order.Department, order.OrderDate, order.DueDate, order.Qty, remaining,
                last.CompletionPct,
                cells.FirstOrDefault(c => c.IsBottleneck)?.StageName,
                current?.StageName ?? "جاهز للتسليم",
                order.Status, isLate, daysLate, cells));
        }

        var ordered = rows
            .OrderByDescending(r => r.IsLate)
            .ThenBy(r => r.DueDate)
            .ThenBy(r => r.OrderNumber, StringComparer.Ordinal)
            .ToList();

        var topBottleneck = ordered
            .Where(r => !string.IsNullOrEmpty(r.BottleneckStage))
            .GroupBy(r => r.BottleneckStage!)
            .OrderByDescending(g => g.Count())
            .Select(g => g.Key)
            .FirstOrDefault();

        var average = ordered.Count == 0
            ? 0m
            : Math.Round(ordered.Average(r => r.OverallCompletionPct), 1, MidpointRounding.AwayFromZero);

        return new StagesBoard(ordered, ordered.Count, ordered.Sum(r => r.Qty),
            ordered.Count(r => r.IsLate), topBottleneck, average);
    }

    /// <summary>أسماء المراحل النشطة بالترتيب — لفلاتر جدول المراحل.</summary>
    public async Task<IReadOnlyList<string>> ActiveStageNamesAsync(CancellationToken cancellationToken = default)
    {
        return await _db.ProductionStages.AsNoTracking()
            .Where(s => s.IsActive).OrderBy(s => s.SortOrder)
            .Select(s => s.Name).ToListAsync(cancellationToken);
    }

    /// <summary>رقم المرحلة من اسمها — فلتر المرحلة في جدول المراحل.</summary>
    public async Task<int?> StageIdByNameAsync(string name, CancellationToken cancellationToken = default)
    {
        return await _db.ProductionStages.AsNoTracking()
            .Where(s => s.Name == name)
            .Select(s => (int?)s.Id)
            .FirstOrDefaultAsync(cancellationToken);
    }

    /// <summary>
    /// نفس جدول المراحل لكن بصفوف على صفحات من القاعدة: الأوامر بتتقري بصفحة واحدة بس،
    /// ورأس اللوحة (العدد والقطع والمتأخر ومتوسط الإنجاز وعنق الزجاجة) بيتحسب في SQL على كل النطاق.
    /// السبب: «كل الأوامر» على ٦٠ ألف أمر كانت بتحمّل ٦٠ ألف أمر و٣٠٠ ألف سطر تقدم في كل نداء.
    /// </summary>
    public async Task<StagesBoardPage> StagesBoardPageAsync(string? department = null, int? stageId = null,
        string? period = null, DateOnly? month = null, string? search = null, int page = 1,
        int pageSize = ListCap.DefaultLimit, CancellationToken cancellationToken = default)
    {
        if (page < 1) page = 1;
        if (pageSize < 1) pageSize = ListCap.DefaultLimit;

        var scope = _db.ProductionOrders.AsNoTracking()
            .Where(o => !o.IsDeleted && !ProductionLate.ClosedStatuses.Contains(o.Status));

        if (!string.IsNullOrWhiteSpace(department) && department is not ("all" or "كل الأقسام"))
        {
            scope = scope.Where(o => o.Department == department);
        }

        if (month is { } monthValue)
        {
            var monthFrom = new DateOnly(monthValue.Year, monthValue.Month, 1);
            var monthTo = monthFrom.AddMonths(1);
            scope = scope.Where(o => o.OrderDate >= monthFrom && o.OrderDate < monthTo);
        }

        var stages = await _db.ProductionStages.AsNoTracking()
            .Where(s => s.IsActive).OrderBy(s => s.SortOrder).ToListAsync(cancellationToken);

        if (stages.Count == 0)
        {
            return new StagesBoardPage(
                new StagesBoard(Array.Empty<OrderStagesRow>(), 0, 0, 0, null, 0m), 1, pageSize, 0);
        }

        var today = _clock.Today;
        var lastStageId = stages[^1].Id;

        // إنجاز آخر مرحلة لكل أمر = اللي بيحدد المتبقي والتأخير ونسبة الإنجاز الكلية.
        var rowQuery = from o in scope
                       join progress in _db.OrderStageProgress.AsNoTracking().Where(x => x.StageId == lastStageId)
                           on o.Id equals progress.ProductionOrderId into lastJoin
                       from last in lastJoin.DefaultIfEmpty()
                       let completed = last == null ? 0 : last.QtyCompleted
                       let remaining = o.Qty - (last == null ? 0 : last.QtyCompleted)
                       // نفس تعريف ProductionLate.IsLate (النطاق فوق مستثني منه الحالات المقفولة).
                       let isLate = o.DueDate < today && o.Qty - (last == null ? 0 : last.QtyCompleted) > 0
                       select new { Order = o, Completed = completed, Remaining = remaining, IsLate = isLate };

        // فلتر المرحلة: الأمر يفضل ظاهر لو المرحلة المختارة لسه عليها شغل (مش مكتملة).
        if (stageId is int wanted && wanted > 0)
        {
            rowQuery = rowQuery.Where(x => !_db.OrderStageProgress.Any(progress =>
                progress.ProductionOrderId == x.Order.Id && progress.StageId == wanted
                && progress.QtyCompleted >= x.Order.Qty));
        }

        // البحث في القاعدة على نفس نطاق الشاشة: البحث في الصفحة المعروضة بس كان بيقول
        // «مفيش نتايج» لأمر موجود في صفحة تانية.
        var term = search?.Trim();
        if (!string.IsNullOrEmpty(term))
        {
            rowQuery = rowQuery.Where(x => x.Order.OrderNumber.Contains(term)
                                           || (x.Order.ProductName != null && x.Order.ProductName.Contains(term))
                                           || _db.Customers.Any(c => c.Id == x.Order.CustomerId && c.Name.Contains(term)));
        }

        if (period == "متأخر")
        {
            rowQuery = rowQuery.Where(x => x.IsLate);
        }
        else if (period == "الأسبوع")
        {
            var weekAhead = today.AddDays(7);
            rowQuery = rowQuery.Where(x => !x.IsLate && x.Order.DueDate > weekAhead);
        }

        var total = await rowQuery.CountAsync(cancellationToken);

        // sql-product-ok: النسبة مش مبلغ — البسط والمقام الاتنين ×١٠^٤ فالمقياس بيتشيل،
        // والناتج نسبة مئوية (٪) مش فلوس، فمفيش تحويل مطلوب.
        var header = await rowQuery.GroupBy(x => 1).Select(g => new
        {
            Count = g.Count(),
            Pieces = g.Sum(x => x.Order.Qty),
            Late = g.Count(x => x.IsLate),
            AveragePct = g.Average(x => x.Order.Qty > 0 ? x.Completed * 100.0 / x.Order.Qty : 0.0)
        }).FirstOrDefaultAsync(cancellationToken);

        var pageRows = await rowQuery
            .OrderByDescending(x => x.IsLate)
            .ThenBy(x => x.Order.DueDate)
            .ThenBy(x => x.Order.OrderNumber)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(x => new
            {
                x.Order.Id, x.Order.OrderNumber, x.Order.ProductName, x.Order.CustomerId,
                x.Order.Department, x.Order.OrderDate, x.Order.DueDate, x.Order.Qty, x.Order.Status,
                x.Completed, x.Remaining, x.IsLate
            })
            .ToListAsync(cancellationToken);

        var rows = new List<OrderStagesRow>(pageRows.Count);
        if (pageRows.Count > 0)
        {
            var orderIds = pageRows.Select(r => r.Id).ToList();
            var stageIds = stages.Select(s => s.Id).ToList();

            var progressRows = await (from progress in _db.OrderStageProgress.AsNoTracking()
                                      where orderIds.Contains(progress.ProductionOrderId)
                                            && stageIds.Contains(progress.StageId)
                                      select new StageProgressRow(progress.ProductionOrderId, progress.StageId,
                                          progress.QtyCompleted, progress.Status, progress.StartDate, progress.EndDate))
                .ToListAsync(cancellationToken);
            var progressByOrder = progressRows.GroupBy(p => p.ProductionOrderId)
                .ToDictionary(g => g.Key, g => g.ToArray());

            var customerIds = pageRows.Select(r => r.CustomerId).Distinct().ToList();
            var customers = await _db.Customers.AsNoTracking().Where(c => customerIds.Contains(c.Id))
                .ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);

            foreach (var row in pageRows)
            {
                var order = new ProductionOrder
                {
                    Id = row.Id, OrderNumber = row.OrderNumber, ProductName = row.ProductName,
                    CustomerId = row.CustomerId, Department = row.Department, OrderDate = row.OrderDate,
                    DueDate = row.DueDate, Qty = row.Qty, Status = row.Status
                };

                var cells = BuildStageCells(order, stages,
                    progressByOrder.TryGetValue(row.Id, out var orderProgress)
                        ? orderProgress : Array.Empty<StageProgressRow>());

                var current = cells.FirstOrDefault(c => !c.IsComplete);
                rows.Add(new OrderStagesRow(order.Id, order.OrderNumber, order.ProductName,
                    customers.TryGetValue(order.CustomerId, out var name) ? name : "—",
                    order.Department, order.OrderDate, order.DueDate, order.Qty, Math.Max(0, row.Remaining),
                    cells[^1].CompletionPct,
                    cells.FirstOrDefault(c => c.IsBottleneck)?.StageName,
                    current?.StageName ?? "جاهز للتسليم",
                    order.Status, row.IsLate, row.IsLate ? today.DayNumber - order.DueDate.DayNumber : 0, cells));
            }
        }

        // عنق الزجاجة على كل النطاق: المرحلة اللي عليها أكبر كمية واقفة (منجز اللي قبلها ناقص منجزها).
        var pendingByStage = new List<(string Name, long Pending)>();
        for (var index = 0; index < stages.Count; index++)
        {
            var stageValue = stages[index].Id;
            long pending;
            if (index == 0)
            {
                pending = await (from progress in _db.OrderStageProgress.AsNoTracking()
                                 join o in scope on progress.ProductionOrderId equals o.Id
                                 where progress.StageId == stageValue && progress.QtyCompleted < o.Qty
                                 select (int?)(o.Qty - progress.QtyCompleted)).SumAsync(cancellationToken) ?? 0;
            }
            else
            {
                var previousStageId = stages[index - 1].Id;
                pending = await (from progress in _db.OrderStageProgress.AsNoTracking()
                                 join o in scope on progress.ProductionOrderId equals o.Id
                                 join previous in _db.OrderStageProgress.AsNoTracking()
                                         .Where(x => x.StageId == previousStageId)
                                     on progress.ProductionOrderId equals previous.ProductionOrderId into previousJoin
                                 from previous in previousJoin.DefaultIfEmpty()
                                 where progress.StageId == stageValue && progress.QtyCompleted < o.Qty
                                 select (int?)((previous == null ? o.Qty : previous.QtyCompleted) - progress.QtyCompleted))
                    .SumAsync(cancellationToken) ?? 0;
            }

            pendingByStage.Add((stages[index].Name, pending));
        }

        var topBottleneck = pendingByStage.Where(x => x.Pending > 0)
            .OrderByDescending(x => x.Pending).Select(x => x.Name).FirstOrDefault();

        var board = new StagesBoard(rows, header?.Count ?? 0, header?.Pieces ?? 0, header?.Late ?? 0,
            topBottleneck, Math.Round((decimal)(header?.AveragePct ?? 0), 1, MidpointRounding.AwayFromZero));

        return new StagesBoardPage(board, page, pageSize, total);
    }

    /// <summary>
    /// مراحل الأمر بالترتيب: المتاح للمرحلة = منجز اللي قبلها ناقص منجزها (المرحلة الأولى بتستلم كمية الأمر)،
    /// وعنق الزجاجة بيتعلّم بس بعد ما الإنتاج يبدأ وعلى مرحلة لسه ما خلصتش.
    /// </summary>
    internal static IReadOnlyList<StageScheduleCell> BuildStageCells(ProductionOrder order,
        IReadOnlyList<ProductionStage> stages, IReadOnlyList<StageProgressRow> progressRows)
    {
        // صف واحد لكل مرحلة، وبحث خطي على صفوف الأمر (٥ بالكتير) بدل Dictionary لكل أمر:
        // ٦٠ ألف أمر × ٥ مراحل كانت بتعمل ٣٠٠ ألف عنصر قاموس زيادة على كل نداء.
        var cells = new List<StageScheduleCell>(stages.Count);
        var previous = order.Qty;
        var totalCompleted = 0;
        var maxAvailable = 0;

        foreach (var stage in stages)
        {
            var hasRow = false;
            var row = default(StageProgressRow);
            for (var i = 0; i < progressRows.Count; i++)
            {
                if (progressRows[i].StageId != stage.Id) continue;
                row = progressRows[i];
                hasRow = true;
                break;
            }

            var completed = hasRow ? row.QtyCompleted : 0;
            var available = Math.Max(0, previous - completed);
            var remaining = Math.Max(0, order.Qty - completed);
            var pct = order.Qty > 0
                ? Math.Round(completed * 100m / order.Qty, 1, MidpointRounding.AwayFromZero)
                : 0m;
            var complete = order.Qty > 0 && completed >= order.Qty;

            cells.Add(new StageScheduleCell(stage.Id, stage.Name, stage.SortOrder, completed, available,
                remaining, pct, hasRow ? row.Status : "pending", hasRow ? row.StartDate : null,
                hasRow ? row.EndDate : null, complete, false));

            previous = completed;
            totalCompleted += completed;
            if (!complete && available > maxAvailable) maxAvailable = available;
        }

        var bottleneckId = totalCompleted > 0 && maxAvailable > 0
            ? cells.FirstOrDefault(c => !c.IsComplete && c.QtyAvailable == maxAvailable)?.StageId ?? 0
            : 0;
        if (bottleneckId == 0) return cells;

        for (var i = 0; i < cells.Count; i++)
        {
            if (cells[i].StageId == bottleneckId) cells[i] = cells[i] with { IsBottleneck = true };
        }

        return cells;
    }
}
