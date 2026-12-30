using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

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

/// <summary>
/// جدول المراحل: نفس منطق المشروع القديم (خطوط سير الأوردرات ونسب إنجاز المراحل)،
/// يعني المتاح للمرحلة = منجز المرحلة اللي قبلها ناقص منجزها، وعنق الزجاجة = أكبر كمية
/// واقفة عند مرحلة لسه ما خلصتش، والإنجاز الكلي = نسبة آخر مرحلة في التسلسل.
/// </summary>
public sealed partial class ProductionService
{
    public async Task<StagesBoard> StagesBoardAsync(string? department = null, int? stageId = null,
        string? period = null, CancellationToken cancellationToken = default)
    {
        var query = _db.ProductionOrders.AsNoTracking()
            .Where(o => !o.IsDeleted && o.Status != "delivered" && o.Status != "cancelled" && o.Status != "closed");

        if (!string.IsNullOrWhiteSpace(department) && department is not ("all" or "كل الأقسام"))
        {
            query = query.Where(o => o.Department == department);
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
        var progressRows = await (from progress in _db.OrderStageProgress.AsNoTracking()
                                  join order in query on progress.ProductionOrderId equals order.Id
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
    /// مراحل الأمر بالترتيب: المتاح للمرحلة = منجز اللي قبلها ناقص منجزها (المرحلة الأولى بتستلم كمية الأمر)،
    /// وعنق الزجاجة بيتعلّم بس بعد ما الإنتاج يبدأ وعلى مرحلة لسه ما خلصتش.
    /// </summary>
    internal static IReadOnlyList<StageScheduleCell> BuildStageCells(ProductionOrder order,
        IReadOnlyList<ProductionStage> stages, IReadOnlyList<StageProgressRow> progressRows)
    {
        var progress = new Dictionary<int, StageProgressRow>(progressRows.Count);
        foreach (var progressRow in progressRows) progress[progressRow.StageId] = progressRow;
        var previous = order.Qty;
        var raw = new List<(int StageId, string Name, int SortOrder, int Completed, int Available,
            int Remaining, decimal Pct, string Status, DateOnly? Start, DateOnly? End, bool Complete)>();

        foreach (var stage in stages)
        {
            var hasRow = progress.TryGetValue(stage.Id, out var row);
            var completed = hasRow ? row.QtyCompleted : 0;
            var available = Math.Max(0, previous - completed);
            var remaining = Math.Max(0, order.Qty - completed);
            var pct = order.Qty > 0
                ? Math.Round(completed * 100m / order.Qty, 1, MidpointRounding.AwayFromZero)
                : 0m;

            raw.Add((stage.Id, stage.Name, stage.SortOrder, completed, available, remaining, pct,
                hasRow ? row.Status : "pending", hasRow ? row.StartDate : null, hasRow ? row.EndDate : null,
                order.Qty > 0 && completed >= order.Qty));

            previous = completed;
        }

        var totalCompleted = raw.Sum(r => r.Completed);
        var maxAvailable = raw.Where(r => !r.Complete).Select(r => r.Available).DefaultIfEmpty(0).Max();
        var bottleneckId = totalCompleted > 0 && maxAvailable > 0
            ? raw.FirstOrDefault(r => !r.Complete && r.Available == maxAvailable).StageId
            : 0;

        return raw.Select(r => new StageScheduleCell(r.StageId, r.Name, r.SortOrder, r.Completed,
            r.Available, r.Remaining, r.Pct, r.Status, r.Start, r.End, r.Complete,
            bottleneckId != 0 && r.StageId == bottleneckId)).ToList();
    }
}
