using AllamErp.Application.Abstractions;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

public sealed record ProductionOrderRequest(int CustomerId, string Department, string ProductionMode,
    DateOnly OrderDate, DateOnly DueDate, int Qty, decimal SalePrice, decimal TargetMarginPct,
    string? PaymentTermsNote = null, decimal EstimatedCost = 0m,
    OperationMode? Mode = null, bool MachineOwned = true, decimal WastePercent = 0m,
    decimal MachineDepreciationPerUnit = 0m, decimal MachineOutsourcePerUnit = 0m,
    decimal CustomerGoodsPerUnit = 0m);

public sealed record ProductionLogRow(int? EmployeeId, int StageId, int QtyGood, int QtyDefect,
    int QtyRework, int MinutesWorked, decimal? PieceRate = null, string? DefectReason = null,
    string? Notes = null);

public sealed record SkippedRow(int RowIndex, string Reason);

public sealed record BatchSheetResult(IReadOnlyList<ProductionLog> Accepted, IReadOnlyList<SkippedRow> Skipped);

public sealed record StageFlow(int StageId, string StageName, int QtyCompleted, int QtyRemaining, string Status);

public sealed record OrderFlow(int OrderQty, IReadOnlyList<StageFlow> Stages, string? BottleneckStage, int OverallCompletion);

public sealed record KanbanCard(int OrderId, string OrderNumber, string? ProductName, string CustomerName,
    string Department, DateOnly DueDate, int Qty, int CompletedAtStage, bool IsOverdue);

public sealed record KanbanColumn(string Key, string Title, IReadOnlyList<KanbanCard> Cards);

public sealed record KanbanBoard(IReadOnlyList<KanbanColumn> Columns, int ActiveOrders, int ActivePieces,
    int LateOrders);

/// <summary>
/// Sewing production orders. Printing is an independent department: a sewing order never requires a
/// printing job and never records printing as a production stage.
/// </summary>
public sealed partial class ProductionService
{
    private readonly IAppDbContext _db;
    private readonly IDocumentSequenceService _numbers;
    private readonly SettingsService _settings;
    private readonly IAuditWriter _audit;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;

    public ProductionService(IAppDbContext db, IDocumentSequenceService numbers, SettingsService settings,
        IAuditWriter audit, ICurrentUser currentUser, IClock clock)
    {
        _db = db;
        _numbers = numbers;
        _settings = settings;
        _audit = audit;
        _currentUser = currentUser;
        _clock = clock;
    }

    public async Task<Result<ProductionOrder>> CreateOrderAsync(ProductionOrderRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request.Qty <= 0) return Result.Failure<ProductionOrder>(new Error("production.qty", "الكمية يجب أن تكون أكبر من صفر"));
        if (request.DueDate < request.OrderDate)
            return Result.Failure<ProductionOrder>(new Error("production.dates", "تاريخ التسليم قبل تاريخ الأمر"));

        var customer = await _db.Customers.FirstOrDefaultAsync(c => c.Id == request.CustomerId, cancellationToken);
        if (customer is null) return Result.Failure<ProductionOrder>(new Error("production.customer", "العميل غير موجود"));

        var number = await _numbers.NextAsync(DocumentNumber.ProductionOrder, request.OrderDate.Year, cancellationToken);
        var order = new ProductionOrder
        {
            OrderNumber = number,
            CustomerId = request.CustomerId,
            Department = request.Department,
            ProductionMode = request.ProductionMode,
            // نوع التشغيل بيتحدد من القسم وقت الإنشاء، والاختيار بيتغيّر على الأمر بعد كده.
            Mode = request.Mode ?? OperationModes.DefaultFor(request.Department),
            MachineOwned = request.MachineOwned,
            WastePercent = request.WastePercent,
            MachineDepreciationPerUnit = request.MachineDepreciationPerUnit,
            MachineOutsourcePerUnit = request.MachineOutsourcePerUnit,
            CustomerGoodsPerUnit = request.CustomerGoodsPerUnit,
            TargetMarginPct = request.TargetMarginPct,
            PaymentTermsNote = request.PaymentTermsNote,
            Status = "new",
            OrderDate = request.OrderDate,
            DueDate = request.DueDate,
            Qty = request.Qty,
            SalePrice = request.SalePrice,
            EstimatedCost = request.EstimatedCost,
            CreatedAt = _clock.UtcNow
        };

        var stages = await _db.ProductionStages.Where(s => s.IsActive).OrderBy(s => s.SortOrder).ToListAsync(cancellationToken);
        foreach (var stage in stages)
        {
            order.StageProgress.Add(new OrderStageProgress
            {
                StageId = stage.Id, QtyCompleted = 0, Status = "pending"
            });
        }

        _db.ProductionOrders.Add(order);
        await _db.SaveChangesAsync(cancellationToken);
        return Result.Success(order);
    }

    /// <summary>
    /// Shift batch sheet: one screen, many workers. An invalid row is skipped with a written reason
    /// instead of failing the whole sheet, and capacity is guarded per stage and per order.
    /// </summary>
    public async Task<Result<BatchSheetResult>> LogBatchAsync(int orderId, DateOnly workDate,
        IReadOnlyList<ProductionLogRow> rows, bool deductDefects = false, bool enforceCapacity = true,
        CancellationToken cancellationToken = default)
    {
        var order = await _db.ProductionOrders.Include(o => o.StageProgress)
            .FirstOrDefaultAsync(o => o.Id == orderId, cancellationToken);
        if (order is null) return Result.Failure<BatchSheetResult>(new Error("production.order", "أمر الإنتاج غير موجود"));
        if (order.Status is "delivered" or "cancelled" or ClosedStatus)
            return Result.Failure<BatchSheetResult>(new Error("production.closed",
                "الأمر مُسلَّم أو مقفول أو ملغي ولا يقبل تسجيل إنتاج"));

        var stages = await _db.ProductionStages.ToDictionaryAsync(s => s.Id, cancellationToken);
        var accepted = new List<ProductionLog>();
        var skipped = new List<SkippedRow>();

        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            if (!stages.ContainsKey(row.StageId))
            {
                skipped.Add(new SkippedRow(i, "المرحلة غير موجودة"));
                continue;
            }

            if (row.QtyGood <= 0 && row.QtyDefect <= 0 && row.QtyRework <= 0)
            {
                skipped.Add(new SkippedRow(i, "لا توجد كمية مسجلة"));
                continue;
            }

            if (row.EmployeeId is int employeeId && !await _db.Employees.AnyAsync(e => e.Id == employeeId, cancellationToken))
            {
                skipped.Add(new SkippedRow(i, "العامل غير موجود"));
                continue;
            }

            var progress = order.StageProgress.FirstOrDefault(p => p.StageId == row.StageId);
            if (progress is null)
            {
                skipped.Add(new SkippedRow(i, "المرحلة غير مضافة للأمر"));
                continue;
            }

            // السقف بيتخطّى بس لما النداء يطلب كده صريحًا (تشغيل سريع في المطابع:
            // طبع زيادة عن الأمر واقع حقيقي، والسطر لازم يتسجل مش يترمي).
            var stageRemaining = order.Qty - progress.QtyCompleted;
            if (enforceCapacity && row.QtyGood > stageRemaining)
            {
                skipped.Add(new SkippedRow(i,
                    $"الكمية تتجاوز سعة المرحلة ({stages[row.StageId].Name}): المتبقي {stageRemaining}"));
                continue;
            }

            var rate = row.PieceRate ?? 0m;
            var wage = WageCalculator.PieceWage(row.QtyGood, row.QtyDefect, rate, deductDefects);

            var log = new ProductionLog
            {
                ProductionOrderId = order.Id,
                StageId = row.StageId,
                EmployeeId = row.EmployeeId,
                WorkDate = workDate,
                QtyGood = row.QtyGood,
                QtyDefect = row.QtyDefect,
                QtyRework = row.QtyRework,
                DefectReason = row.DefectReason,
                Notes = string.IsNullOrWhiteSpace(row.Notes) ? null : row.Notes.Trim(),
                MinutesWorked = row.MinutesWorked,
                PieceRate = rate,
                Wage = wage,
                CreatedAt = _clock.UtcNow,
                CreatedByUserId = _currentUser.UserId
            };

            _db.ProductionLogs.Add(log);
            accepted.Add(log);

            progress.QtyCompleted += row.QtyGood;
            progress.Status = progress.QtyCompleted >= order.Qty ? "completed" : "in_progress";
            progress.StartDate ??= workDate;
            if (progress.Status == "completed") progress.EndDate = workDate;
        }

        if (accepted.Count > 0 && order.Status == "new") order.Status = "in_progress";

        var allStagesDone = order.StageProgress.All(p => p.QtyCompleted >= order.Qty);
        if (allStagesDone && order.Status == "in_progress") order.Status = "completed";

        await _db.SaveChangesAsync(cancellationToken);

        // تكلفة الخياطة: أجور سجلات الإنتاج بتتجمّع على بند «أجور تشغيل» في تكلفة الأمر.
        await RollUpLabourCostAsync(order.Id, cancellationToken);

        if (skipped.Count > 0)
        {
            await _audit.WriteAsync("production.batchSkipped", nameof(ProductionOrder), order.Id.ToString(),
                newValueJson: string.Join("; ", skipped.Select(s => $"row {s.RowIndex}: {s.Reason}")),
                cancellationToken: cancellationToken);
        }

        return Result.Success(new BatchSheetResult(accepted, skipped));
    }

    /// <summary>
    /// بند تكلفة الخياطة: مجموع أجور سجلات الإنتاج (قطعة/بالساعة) بيتحط كبند تكلفة
    /// «أجور تشغيل» على أمر التشغيل ويدخل في التكلفة التقديرية والفعلية.
    /// </summary>
    public async Task<Result> RollUpLabourCostAsync(int orderId, CancellationToken cancellationToken = default)
    {
        var order = await _db.ProductionOrders.Include(o => o.CostLines)
            .FirstOrDefaultAsync(o => o.Id == orderId, cancellationToken);
        if (order is null) return Result.Failure(new Error("production.order", "أمر التشغيل غير موجود"));

        var wages = await _db.ProductionLogs.AsNoTracking()
            .Where(l => l.ProductionOrderId == orderId)
            .SumAsync(l => (decimal?)l.Wage, cancellationToken) ?? 0m;

        var costLine = order.CostLines.FirstOrDefault(c => c.Category == LabourCostCategory);
        if (costLine is null)
        {
            costLine = new OrderCostLine { ProductionOrderId = orderId, Category = LabourCostCategory };
            order.CostLines.Add(costLine);
        }

        costLine.Description = "أجور الخياطة والتشغيل من سجلات الإنتاج";
        costLine.Qty = await _db.ProductionLogs.AsNoTracking()
            .Where(l => l.ProductionOrderId == orderId).SumAsync(l => (int?)l.QtyGood, cancellationToken) ?? 0;
        costLine.Estimated = RoundingPolicy.Money(wages);
        costLine.Actual = RoundingPolicy.Money(wages);

        order.EstimatedCost = RoundingPolicy.Money(order.CostLines.Sum(c => c.Estimated));
        order.ActualCost = RoundingPolicy.Money(order.CostLines.Sum(c => c.Actual));
        await _db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    /// <summary>تصنيف بند أجور التشغيل في تكلفة الأمر.</summary>
    public const string LabourCostCategory = "labour";

    public async Task<int> RemainingForStageAsync(int orderId, int stageId, CancellationToken cancellationToken = default)
    {
        var order = await _db.ProductionOrders.Include(o => o.StageProgress)
            .FirstOrDefaultAsync(o => o.Id == orderId, cancellationToken);
        if (order is null) return 0;
        var progress = order.StageProgress.FirstOrDefault(p => p.StageId == stageId);
        return order.Qty - (progress?.QtyCompleted ?? 0);
    }

    /// <summary>Flow analysis: inventory sitting at each stage and the bottleneck stage.</summary>
    public async Task<OrderFlow?> FlowAsync(int orderId, CancellationToken cancellationToken = default)
    {
        var order = await _db.ProductionOrders.Include(o => o.StageProgress)
            .FirstOrDefaultAsync(o => o.Id == orderId, cancellationToken);
        if (order is null) return null;

        var stages = await _db.ProductionStages.Where(s => s.IsActive)
            .OrderBy(s => s.SortOrder).ToListAsync(cancellationToken);

        var flows = new List<StageFlow>();
        var previous = order.Qty;
        foreach (var stage in stages)
        {
            var progress = order.StageProgress.FirstOrDefault(p => p.StageId == stage.Id);
            var completed = progress?.QtyCompleted ?? 0;
            var waiting = Math.Max(0, previous - completed);
            flows.Add(new StageFlow(stage.Id, stage.Name, completed, waiting, progress?.Status ?? "pending"));
            previous = completed;
        }

        var bottleneck = flows.OrderByDescending(f => f.QtyRemaining).FirstOrDefault();
        var overall = flows.Count == 0 ? 0 : flows[^1].QtyCompleted;

        return new OrderFlow(order.Qty, flows, bottleneck?.QtyRemaining > 0 ? bottleneck.StageName : null, overall);
    }


    /// <summary>Board of active orders grouped by the stage each one is currently standing at.</summary>
    public async Task<KanbanBoard> KanbanAsync(string? department = null, DateOnly? month = null,
        CancellationToken cancellationToken = default)
    {
        var query = _db.ProductionOrders.AsNoTracking()
            .Where(o => !o.IsDeleted && o.Status != "delivered" && o.Status != "cancelled" && o.Status != "closed");

        if (!string.IsNullOrWhiteSpace(department) && department != "all")
        {
            query = query.Where(o => o.Department == department);
        }

        if (month is { } m)
        {
            var from = new DateOnly(m.Year, m.Month, 1);
            var to = from.AddMonths(1);
            query = query.Where(o => o.OrderDate >= from && o.OrderDate < to);
        }

        // نفس سبب جدول المراحل: تحميل نحيف للأوامر + التقدم صفوف خفيفة في استعلام واحد.
        var orders = await query
            .Select(o => new ProductionOrder
            {
                Id = o.Id, OrderNumber = o.OrderNumber, ProductName = o.ProductName,
                CustomerId = o.CustomerId, Department = o.Department, DueDate = o.DueDate, Qty = o.Qty,
                Status = o.Status
            })
            .ToListAsync(cancellationToken);
        var progressRows = await (from progress in _db.OrderStageProgress.AsNoTracking()
                                  join stage in _db.ProductionStages.AsNoTracking() on progress.StageId equals stage.Id
                                  join order in query on progress.ProductionOrderId equals order.Id
                                  where stage.IsActive
                                  select new StageProgressRow(progress.ProductionOrderId, progress.StageId,
                                      progress.QtyCompleted, progress.Status, progress.StartDate, progress.EndDate))
            .ToListAsync(cancellationToken);
        var progressByOrder = progressRows.GroupBy(p => p.ProductionOrderId)
            .ToDictionary(g => g.Key, g => g.ToArray());

        var stages = await _db.ProductionStages.AsNoTracking().Where(s => s.IsActive)
            .OrderBy(s => s.SortOrder).ToListAsync(cancellationToken);

        var customerIds = orders.Select(o => o.CustomerId).Distinct().ToList();
        var customers = await _db.Customers.AsNoTracking().Where(c => customerIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);

        var today = _clock.Today;

        // «متأخر» بقى تعريف واحد (ProductionLate): المتبقي على آخر مرحلة نشطة، مش أي مرحلة.
        var lastStageId = stages.Count > 0 ? stages[^1].Id : 0;
        var lastDoneByOrder = new Dictionary<int, int>();
        foreach (var pair in progressByOrder)
        {
            var doneAtLast = 0;
            for (var i = 0; i < pair.Value.Length; i++)
            {
                if (pair.Value[i].StageId != lastStageId) continue;
                doneAtLast = pair.Value[i].QtyCompleted;
                break;
            }

            lastDoneByOrder[pair.Key] = doneAtLast;
        }

        var readyKey = "ready";
        var buckets = stages.ToDictionary(s => s.Id, _ => new List<KanbanCard>());
        var ready = new List<KanbanCard>();

        foreach (var order in orders)
        {
            // بحث مباشر في مصفوفة الأمر بدل Dictionary + FirstOrDefault بكلوزر لكل أمر (٦٠ ألف مرة).
            var orderProgress = progressByOrder.TryGetValue(order.Id, out var orderRows)
                ? orderRows : Array.Empty<StageProgressRow>();

            // بحث خطي على صفوف الأمر (٥ بالكتير) بدل Dictionary لكل أمر من ٦٠ ألف.
            ProductionStage? currentStage = null;
            var completed = order.Qty;
            for (var s = 0; s < stages.Count; s++)
            {
                var stage = stages[s];
                var doneAtStage = 0;
                for (var i = 0; i < orderProgress.Length; i++)
                {
                    if (orderProgress[i].StageId != stage.Id) continue;
                    doneAtStage = orderProgress[i].QtyCompleted;
                    break;
                }

                if (order.Qty - doneAtStage <= 0) continue;
                currentStage = stage;
                completed = doneAtStage;
                break;
            }

            var card = new KanbanCard(order.Id, order.OrderNumber, order.ProductName,
                customers.TryGetValue(order.CustomerId, out var name) ? name : "—",
                order.Department, order.DueDate, order.Qty, completed,
                ProductionLate.IsLate(order.DueDate, order.Qty,
                    lastDoneByOrder.TryGetValue(order.Id, out var doneAtLast) ? doneAtLast : 0,
                    order.Status, today));

            if (currentStage is null) ready.Add(card);
            else buckets[currentStage.Id].Add(card);
        }

        var columns = stages
            .Select(stage => new KanbanColumn($"stage-{stage.Id}", stage.Name,
                buckets[stage.Id].OrderBy(c => c.DueDate).ToList()))
            .ToList();
        columns.Add(new KanbanColumn(readyKey, "جاهز للتسليم", ready.OrderBy(c => c.DueDate).ToList()));

        // «قطعة تحت التشغيل» = المتبقي فعلاً على آخر مرحلة، مش كمية الأمر كاملة.
        var activePieces = orders.Sum(o => Math.Max(0, o.Qty -
            (lastDoneByOrder.TryGetValue(o.Id, out var remainingDone) ? remainingDone : 0)));
        var late = columns.SelectMany(c => c.Cards).Count(c => c.IsOverdue);
        return new KanbanBoard(columns, orders.Count, activePieces, late);
    }


    /// <summary>Suggested prices at the standard margin steps plus the break-even quantity.</summary>
    /// <summary>
    /// عدد المراحل الشغالة النهارده على أوامر مفتوحة — بنفس نطاق اللوحة (حالة الأمر + القسم + فترة الشهر)،
    /// عشان الرقم ما يبقاش مختلف عن كروت اللوحة.
    /// </summary>
    public async Task<int> ActiveStagesTodayAsync(string? department = null, DateOnly? month = null,
        CancellationToken cancellationToken = default)
    {
        var today = _clock.Today;
        var orders = _db.ProductionOrders.AsNoTracking()
            .Where(o => !o.IsDeleted && !ProductionLate.ClosedStatuses.Contains(o.Status));

        if (!string.IsNullOrWhiteSpace(department) && department != "all")
        {
            orders = orders.Where(o => o.Department == department);
        }

        if (month is { } m)
        {
            var from = new DateOnly(m.Year, m.Month, 1);
            var to = from.AddMonths(1);
            orders = orders.Where(o => o.OrderDate >= from && o.OrderDate < to);
        }

        return await (from progress in _db.OrderStageProgress.AsNoTracking()
                      join stage in _db.ProductionStages.AsNoTracking() on progress.StageId equals stage.Id
                      join order in orders on progress.ProductionOrderId equals order.Id
                      where stage.IsActive && progress.Status != "done"
                            && progress.StartDate != null && progress.StartDate <= today
                            && (progress.EndDate == null || progress.EndDate >= today)
                      select progress).CountAsync(cancellationToken);
    }

    public static IReadOnlyList<(decimal MarginPct, decimal SuggestedPrice)> SuggestedPrices(decimal unitCost,
        decimal fixedCost, int quantity, IEnumerable<decimal> margins)
    {
        var result = new List<(decimal, decimal)>();
        if (quantity <= 0) return result;

        var fixedPerUnit = fixedCost / quantity;
        foreach (var margin in margins)
        {
            if (margin >= 100m) continue;
            var price = (unitCost + fixedPerUnit) / (1m - margin / 100m);
            result.Add((margin, RoundingPolicy.Money(price)));
        }

        return result;
    }
}
