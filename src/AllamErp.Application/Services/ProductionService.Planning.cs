using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;
using AllamErp.Domain.Calculators;

namespace AllamErp.Application.Services;

/// <summary>تحميل مرحلة في يوم: المخطط والطاقة والنسبة.</summary>
public sealed record StageLoadRow(int StageId, string StageName, DateOnly WorkDate, int QtyPlanned,
    decimal DailyCapacity, decimal MinutesPlanned, decimal DailyMinutes)
{
    public decimal UtilizationPct => DailyCapacity <= 0m ? 0m : RoundingPolicy.Percent(QtyPlanned / DailyCapacity * 100m);
    public bool IsOverloaded => DailyCapacity > 0m && QtyPlanned > DailyCapacity;
}

/// <summary>أمر متأخر مع التاريخ المقترح حسب الطاقة المتاحة.</summary>
public sealed record LateOrderRow(int OrderId, string OrderNumber, string CustomerName, string Department,
    DateOnly DueDate, int DaysLate, int Qty, int Completed, DateOnly? SuggestedDate, bool CustomerNotified);

/// <summary>كفاءة مرحلة: دقائق معيارية مقابل فعلية.</summary>
public sealed record StageEfficiencyRow(int StageId, string StageName, decimal StandardMinutes,
    decimal ActualMinutes, int Qty)
{
    public decimal EfficiencyPct => ActualMinutes <= 0m
        ? 0m
        : RoundingPolicy.Percent(StandardMinutes / ActualMinutes * 100m);
}

/// <summary>مقارنة الأداء بين الأقسام: كفاءة وهالك وتأخير وتكلفة القطعة.</summary>
public sealed record DepartmentPerformanceRow(string Department, int Orders, int Qty, int DeliveredQty,
    decimal EfficiencyPct, decimal WastePct, int LateOrders, decimal CostPerPiece,
    /// <summary>هامش على سعر البيع — <c>null</c> لما النسبة مش معروفة (تكلفة مش مسجّلة أو سعر لسه ما اتحددش).</summary>
    decimal? MarginPct,
    decimal Revenue)
{
    /// <summary>
    /// القسم باع فعلًا؟ بيتحسب من الإيراد نفسه، مش من الهامش: قسم مبيعاته صفر وربحه صفر
    /// حاجة، وقسم لسه مابدأش حاجة تانية — والفرق بينهم هو اللي بيقول لمحمد يفتح القسم ولا لأ.
    /// </summary>
    public bool HasSales => Revenue > 0m;
}

/// <summary>
/// تخطيط الإنتاج: الطاقة اليومية لكل مرحلة (١٠٩)، إعادة الجدولة التلقائية للمتأخر (١١٦)،
/// وماكينات الورشة وحالتها ومنع الجدولة على ماكينة في صيانة (١١٧).
/// </summary>
public sealed partial class ProductionService
{
    // ── الطاقة ────────────────────────────────────────────────────────────────
    public async Task<Result<StageCapacity>> SaveStageCapacityAsync(int stageId, decimal dailyQty,
        decimal dailyMinutes, decimal standardMinutesPerPiece = 0m, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Production, PermissionAction.Edit))
            return Result.Failure<StageCapacity>(new Error("capacity.permission", "لا تملك صلاحية ضبط طاقة المرحلة"));
        if (dailyQty < 0m || dailyMinutes < 0m)
            return Result.Failure<StageCapacity>(new Error("capacity.value", "الطاقة لا تكون سالبة"));

        var stage = await _db.ProductionStages.FirstOrDefaultAsync(s => s.Id == stageId, cancellationToken);
        if (stage is null) return Result.Failure<StageCapacity>(new Error("capacity.stage", "المرحلة غير موجودة"));

        var capacity = await _db.StageCapacities.FirstOrDefaultAsync(c => c.StageId == stageId, cancellationToken);
        if (capacity is null)
        {
            capacity = new StageCapacity { StageId = stageId, CreatedAt = _clock.UtcNow };
            _db.StageCapacities.Add(capacity);
        }

        capacity.DailyQty = RoundingPolicy.Quantity(dailyQty);
        capacity.DailyMinutes = RoundingPolicy.Quantity(dailyMinutes);
        capacity.StandardMinutesPerPiece = RoundingPolicy.Quantity(standardMinutesPerPiece);
        capacity.IsActive = true;

        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("production.capacity.save", nameof(StageCapacity), capacity.Id.ToString(),
            newValueJson: $"stage={stageId};qty={capacity.DailyQty};minutes={capacity.DailyMinutes}",
            cancellationToken: cancellationToken);
        return Result.Success(capacity);
    }

    public async Task<IReadOnlyList<StageLoadRow>> CapacityLoadAsync(DateOnly fromDate, int days = 7,
        CancellationToken cancellationToken = default)
    {
        var stages = await _db.ProductionStages.AsNoTracking().Where(s => s.IsActive)
            .OrderBy(s => s.SortOrder).ToListAsync(cancellationToken);
        var capacities = await _db.StageCapacities.AsNoTracking().Where(c => c.IsActive)
            .ToListAsync(cancellationToken);
        var toDate = fromDate.AddDays(days - 1);

        var slots = await _db.ProductionScheduleSlots.AsNoTracking()
            .Where(s => s.WorkDate >= fromDate && s.WorkDate <= toDate && s.Status != "cancelled")
            .Select(s => new { s.StageId, s.WorkDate, s.QtyPlanned }).ToListAsync(cancellationToken);

        // تجميع الحجوزات مرة واحدة: قبل كده كل (مرحلة × يوم) كانت بتلف على كل الحجوزات.
        var plannedByStageDay = slots
            .GroupBy(s => (s.StageId, s.WorkDate))
            .ToDictionary(g => g.Key, g => g.Sum(x => x.QtyPlanned));

        var rows = new List<StageLoadRow>();
        foreach (var stage in stages)
        {
            var capacity = capacities.FirstOrDefault(c => c.StageId == stage.Id);
            var standardMinutes = capacity?.StandardMinutesPerPiece ?? 0m;
            for (var offset = 0; offset < days; offset++)
            {
                var date = fromDate.AddDays(offset);
                var planned = plannedByStageDay.TryGetValue((stage.Id, date), out var plannedValue) ? plannedValue : 0;
                rows.Add(new StageLoadRow(stage.Id, stage.Name, date, planned,
                    capacity?.DailyQty ?? 0m, RoundingPolicy.Quantity(planned * standardMinutes),
                    capacity?.DailyMinutes ?? 0m));
            }
        }

        return rows;
    }

    // ── الجدولة ───────────────────────────────────────────────────────────────
    /// <summary>جدولة أمر على مرحلة في يوم: بتمنع الحجز فوق الطاقة وعلى ماكينة في صيانة.</summary>
    public async Task<Result<ProductionScheduleSlot>> ScheduleAsync(int orderId, int stageId, DateOnly workDate,
        int qty, int? machineId = null, string? notes = null, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Production, PermissionAction.Create))
            return Result.Failure<ProductionScheduleSlot>(new Error("schedule.permission", "لا تملك صلاحية جدولة الإنتاج"));
        if (qty <= 0) return Result.Failure<ProductionScheduleSlot>(new Error("schedule.qty", "الكمية لازم تكون أكبر من صفر"));

        var order = await _db.ProductionOrders.FirstOrDefaultAsync(o => o.Id == orderId && !o.IsDeleted, cancellationToken);
        if (order is null) return Result.Failure<ProductionScheduleSlot>(new Error("schedule.order", "أمر التشغيل غير موجود"));
        if (order.Status is "delivered" or "cancelled")
            return Result.Failure<ProductionScheduleSlot>(new Error("schedule.closed", "الأمر مُسلَّم أو ملغي"));

        var stage = await _db.ProductionStages.FirstOrDefaultAsync(s => s.Id == stageId, cancellationToken);
        if (stage is null) return Result.Failure<ProductionScheduleSlot>(new Error("schedule.stage", "المرحلة غير موجودة"));

        if (machineId is not null)
        {
            var machine = await _db.Machines.FirstOrDefaultAsync(m => m.Id == machineId && m.IsActive, cancellationToken);
            if (machine is null)
                return Result.Failure<ProductionScheduleSlot>(new Error("schedule.machine", "الماكينة غير موجودة"));
            if (machine.Status != "running")
                return Result.Failure<ProductionScheduleSlot>(new Error("schedule.machineState",
                    $"الماكينة {machine.Name} حالتها {MachineStatusLabel(machine.Status)} — مينفعش تُجدول عليها"));
        }

        var capacity = await _db.StageCapacities.AsNoTracking()
            .FirstOrDefaultAsync(c => c.StageId == stageId && c.IsActive, cancellationToken);
        if (capacity is not null && capacity.DailyQty > 0m)
        {
            var planned = await _db.ProductionScheduleSlots
                .Where(s => s.StageId == stageId && s.WorkDate == workDate && s.Status != "cancelled")
                .SumAsync(s => (int?)s.QtyPlanned, cancellationToken) ?? 0;
            if (planned + qty > capacity.DailyQty)
                return Result.Failure<ProductionScheduleSlot>(new Error("schedule.capacity",
                    $"طاقة {stage.Name} يوم {workDate:dd/MM/yyyy} هي {capacity.DailyQty} والمحجوز {planned} — المطلوب {qty} زيادة"));
        }

        var slot = new ProductionScheduleSlot
        {
            ProductionOrderId = orderId,
            StageId = stageId,
            MachineId = machineId,
            WorkDate = workDate,
            QtyPlanned = qty,
            Status = "planned",
            Notes = notes,
            CreatedAt = _clock.UtcNow,
            CreatedByUserId = _currentUser.UserId
        };

        _db.ProductionScheduleSlots.Add(slot);
        await _db.SaveChangesAsync(cancellationToken);
        return Result.Success(slot);
    }

    public async Task<Result> CancelSlotAsync(int slotId, string reason, CancellationToken cancellationToken = default)
    {
        var slot = await _db.ProductionScheduleSlots.FirstOrDefaultAsync(s => s.Id == slotId, cancellationToken);
        if (slot is null) return Result.Failure(new Error("schedule.missing", "سطر الجدولة غير موجود"));
        slot.Status = "cancelled";
        slot.Notes = reason;
        await _db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    // ── الماكينات ─────────────────────────────────────────────────────────────
    public async Task<Result<Machine>> SaveMachineAsync(int? machineId, string code, string name, int? stageId,
        decimal dailyQtyCapacity = 0m, decimal dailyMinutesCapacity = 0m, string? notes = null,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Production, PermissionAction.Edit))
            return Result.Failure<Machine>(new Error("machine.permission", "لا تملك صلاحية ضبط الماكينات"));
        if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(name))
            return Result.Failure<Machine>(new Error("machine.names", "كود واسم الماكينة مطلوبين"));

        Machine? machine = null;
        if (machineId is not null)
            machine = await _db.Machines.FirstOrDefaultAsync(m => m.Id == machineId, cancellationToken);

        if (machine is null)
        {
            machine = new Machine { CreatedAt = _clock.UtcNow };
            _db.Machines.Add(machine);
        }

        machine.Code = code.Trim();
        machine.Name = name.Trim();
        machine.StageId = stageId;
        machine.DailyQtyCapacity = RoundingPolicy.Quantity(dailyQtyCapacity);
        machine.DailyMinutesCapacity = RoundingPolicy.Quantity(dailyMinutesCapacity);
        machine.Notes = notes;
        machine.IsActive = true;

        await _db.SaveChangesAsync(cancellationToken);
        return Result.Success(machine);
    }

    /// <summary>حالة الماكينة: شغالة / صيانة / عطل — الجدولة بتتقفل على غير الشغالة.</summary>
    public async Task<Result<Machine>> SetMachineStatusAsync(int machineId, string status, string? notes = null,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Production, PermissionAction.Edit))
            return Result.Failure<Machine>(new Error("machine.permission", "لا تملك صلاحية تغيير حالة الماكينة"));
        if (status is not ("running" or "maintenance" or "breakdown" or "idle"))
            return Result.Failure<Machine>(new Error("machine.status", "حالة غير معروفة"));

        var machine = await _db.Machines.FirstOrDefaultAsync(m => m.Id == machineId, cancellationToken);
        if (machine is null) return Result.Failure<Machine>(new Error("machine.missing", "الماكينة غير موجودة"));

        var previous = machine.Status;
        machine.Status = status;
        if (!string.IsNullOrWhiteSpace(notes)) machine.Notes = notes;
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync("production.machine.status", nameof(Machine), machine.Id.ToString(),
            oldValueJson: previous, newValueJson: status, reason: notes, cancellationToken: cancellationToken);

        return Result.Success(machine);
    }

    public async Task<IReadOnlyList<(int Id, string Code, string Name, int? StageId, string Status, string StatusLabel,
        decimal DailyQtyCapacity)>> ListMachinesAsync(CancellationToken cancellationToken = default)
    {
        var rows = await _db.Machines.AsNoTracking().Where(m => m.IsActive)
            .OrderBy(m => m.Code).ToListAsync(cancellationToken);
        return rows.Select(m => (m.Id, m.Code, m.Name, m.StageId, m.Status, MachineStatusLabel(m.Status),
            m.DailyQtyCapacity)).ToList();
    }

    private static string MachineStatusLabel(string status) => status switch
    {
        "running" => "شغالة",
        "maintenance" => "صيانة",
        "breakdown" => "عطل",
        "idle" => "متوقفة",
        _ => status
    };

    // ── المتأخر وإعادة الجدولة ────────────────────────────────────────────────
    /// <summary>
    /// الأمر المتأخر: البرنامج بيقترح تاريخ جديد حسب الطاقة المتاحة، وبيعلّم إن العميل اتبلّغ،
    /// والتأخير بيظهر في لوحة التحكم (بند ١١٦).
    /// </summary>
    /// <summary>صفحة من قائمة المتأخرات: الرقم الكلي من القاعدة، والصفوف صفحة واحدة بس.</summary>
    public sealed record LateOrdersPage(IReadOnlyList<LateOrderRow> Rows, int Total, int Page, int PageSize)
    {
        public int PageCount => PageSize <= 0 ? 1 : Math.Max(1, (Total + PageSize - 1) / PageSize);
        public bool HasNext => Page < PageCount;
        public bool HasPrevious => Page > 1;
    }

    /// <summary>
    /// المتأخرات على صفحات من القاعدة: العدّاد والترتيب والتقطيع في SQL، وسطور التقدم بتتحمّل
    /// للصفحة المعروضة بس. قبل كده كان بيحمّل كل الأوامر المتأخرة و٣٠٠ ألف سطر تقدم في كل نداء.
    /// </summary>
    public async Task<LateOrdersPage> LateOrdersPageAsync(string? department = null, int page = 1,
        int pageSize = ListCap.DefaultLimit, CancellationToken cancellationToken = default)
    {
        if (page < 1) page = 1;
        if (pageSize < 1) pageSize = ListCap.DefaultLimit;

        var today = _clock.Today;
        // نفس تعريف ProductionLate: الميعاد عدّى && فيه متبقي على آخر مرحلة نشطة && الإنتاج لسه ما خلصش.
        var lastStageId = await _db.ProductionStages.AsNoTracking().Where(s => s.IsActive)
            .OrderByDescending(s => s.SortOrder).Select(s => (int?)s.Id)
            .FirstOrDefaultAsync(cancellationToken) ?? 0;

        var lateQuery = _db.ProductionOrders.AsNoTracking()
            .Where(o => !o.IsDeleted && o.DueDate < today
                        && !ProductionLate.ProductionDoneStatuses.Contains(o.Status)
                        && o.Qty > _db.OrderStageProgress
                            .Where(p => p.ProductionOrderId == o.Id && p.StageId == lastStageId)
                            .Select(p => p.QtyCompleted).FirstOrDefault());

        if (!string.IsNullOrWhiteSpace(department) && department is not ("all" or "كل الأقسام"))
        {
            lateQuery = lateQuery.Where(o => o.Department == department);
        }

        var total = await lateQuery.CountAsync(cancellationToken);

        var pageOrders = await lateQuery
            .OrderBy(o => o.DueDate)
            .ThenBy(o => o.OrderNumber)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(o => new
            {
                o.Id, o.OrderNumber, o.CustomerId, o.Department, o.DueDate, o.Qty, o.DelayNotifiedAt
            })
            .ToListAsync(cancellationToken);

        if (pageOrders.Count == 0)
        {
            return new LateOrdersPage(Array.Empty<LateOrderRow>(), total, page, pageSize);
        }

        var orderIds = pageOrders.Select(o => o.Id).ToList();
        var progressRows = await (from progress in _db.OrderStageProgress.AsNoTracking()
                                  where orderIds.Contains(progress.ProductionOrderId)
                                  select new StageProgressRow(progress.ProductionOrderId, progress.StageId,
                                      progress.QtyCompleted, progress.Status, progress.StartDate, progress.EndDate))
            .ToListAsync(cancellationToken);
        var progressByOrder = progressRows.GroupBy(p => p.ProductionOrderId)
            .ToDictionary(g => g.Key, g => g.ToArray());

        var customerIds = pageOrders.Select(o => o.CustomerId).Distinct().ToList();
        var customers = await _db.Customers.AsNoTracking().Where(c => customerIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);

        var stages = await _db.ProductionStages.AsNoTracking().Where(s => s.IsActive)
            .OrderBy(s => s.SortOrder).ToListAsync(cancellationToken);

        var capacities = await _db.StageCapacities.AsNoTracking().Where(c => c.IsActive)
            .ToListAsync(cancellationToken);
        var horizon = today.AddDays(59);
        var plannedSlots = await _db.ProductionScheduleSlots.AsNoTracking()
            .Where(s => s.WorkDate >= today && s.WorkDate <= horizon && s.Status != "cancelled")
            .Select(s => new { s.StageId, s.WorkDate, s.QtyPlanned })
            .ToListAsync(cancellationToken);

        var plannedByStageOffset = capacities.ToDictionary(c => c.StageId, _ => new int[60]);
        var dailyByStage = capacities.ToDictionary(c => c.StageId, c => c.DailyQty);
        foreach (var slot in plannedSlots)
        {
            var offset = slot.WorkDate.DayNumber - today.DayNumber;
            if (offset < 0 || offset >= 60) continue;
            if (plannedByStageOffset.TryGetValue(slot.StageId, out var plannedDays)) plannedDays[offset] += slot.QtyPlanned;
        }

        (bool HasCapacity, DateOnly? Date) Suggest(int stageId, int remaining)
        {
            if (!dailyByStage.TryGetValue(stageId, out var perDay) || perDay <= 0m) return (false, null);
            if (!plannedByStageOffset.TryGetValue(stageId, out var plannedDays)) plannedDays = new int[60];
            for (var offset = 0; offset < 60; offset++)
            {
                if (plannedDays[offset] + remaining <= perDay) return (true, today.AddDays(offset));
            }

            return (true, null);
        }

        var rows = new List<LateOrderRow>(pageOrders.Count);
        foreach (var order in pageOrders)
        {
            var orderProgress = progressByOrder.TryGetValue(order.Id, out var orderRows)
                ? orderRows : Array.Empty<StageProgressRow>();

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

            var remaining = Math.Max(0, order.Qty - completed);
            DateOnly? suggested = null;
            if (currentStage is not null)
            {
                var (hasCapacity, date) = Suggest(currentStage.Id, remaining);
                suggested = hasCapacity ? date : order.DueDate;
            }

            rows.Add(new LateOrderRow(order.Id, order.OrderNumber,
                customers.TryGetValue(order.CustomerId, out var name) ? name : "—",
                order.Department, order.DueDate, today.DayNumber - order.DueDate.DayNumber, order.Qty, completed,
                suggested, order.DelayNotifiedAt is not null));
        }

        return new LateOrdersPage(rows, total, page, pageSize);
    }

    public async Task<IReadOnlyList<LateOrderRow>> LateOrdersAsync(CancellationToken cancellationToken = default)
    {
        var today = _clock.Today;
        var lateQuery = _db.ProductionOrders.AsNoTracking()
            .Where(o => !o.IsDeleted && o.DueDate < today
                        && o.Status != "delivered" && o.Status != "cancelled" && o.Status != "closed");

        // تحميل نحيف + التقدم صفوف خفيفة في استعلام واحد (نفس نمط جدول المراحل).
        var orders = await lateQuery
            .Select(o => new ProductionOrder
            {
                Id = o.Id, OrderNumber = o.OrderNumber, CustomerId = o.CustomerId,
                Department = o.Department, DueDate = o.DueDate, Qty = o.Qty
            })
            .ToListAsync(cancellationToken);

        if (orders.Count == 0) return Array.Empty<LateOrderRow>();

        var progressRows = await (from progress in _db.OrderStageProgress.AsNoTracking()
                                  join stage in _db.ProductionStages.AsNoTracking() on progress.StageId equals stage.Id
                                  join order in lateQuery on progress.ProductionOrderId equals order.Id
                                  where stage.IsActive
                                  select new StageProgressRow(progress.ProductionOrderId, progress.StageId,
                                      progress.QtyCompleted, progress.Status, progress.StartDate, progress.EndDate))
            .ToListAsync(cancellationToken);
        var progressByOrder = progressRows.GroupBy(p => p.ProductionOrderId)
            .ToDictionary(g => g.Key, g => g.ToArray());

        var customerIds = orders.Select(o => o.CustomerId).Distinct().ToList();
        var customers = await _db.Customers.AsNoTracking().Where(c => customerIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);
        var stages = await _db.ProductionStages.AsNoTracking().Where(s => s.IsActive)
            .OrderBy(s => s.SortOrder).ToListAsync(cancellationToken);

        // الطاقة والجدولة مرة واحدة لكل المراحل: قبل كده كان سؤال لكل أمر متأخر × ٦٠ يوم،
        // والقياس على ٦٠ ألف أمر طلع ٢٩ ثانية في الشاشة.
        var capacities = await _db.StageCapacities.AsNoTracking().Where(c => c.IsActive)
            .ToListAsync(cancellationToken);
        var horizon = today.AddDays(59);
        var plannedSlots = await _db.ProductionScheduleSlots.AsNoTracking()
            .Where(s => s.WorkDate >= today && s.WorkDate <= horizon && s.Status != "cancelled")
            .Select(s => new { s.StageId, s.WorkDate, s.QtyPlanned })
            .ToListAsync(cancellationToken);
        // مصفوفة ٦٠ يوم لكل مرحلة بدل قاموس بمفتاح (مرحلة، يوم): الاقتراح بيتنادى لكل أمر متأخر،
        // و٦٠ ألف أمر × ٦٠ يوم = ٣.٦ مليون بحث في قاموس على كل نداء.
        var plannedByStageOffset = capacities.ToDictionary(c => c.StageId, _ => new int[60]);
        var dailyByStage = capacities.ToDictionary(c => c.StageId, c => c.DailyQty);
        foreach (var slot in plannedSlots)
        {
            var offset = slot.WorkDate.DayNumber - today.DayNumber;
            if (offset < 0 || offset >= 60) continue;
            if (plannedByStageOffset.TryGetValue(slot.StageId, out var plannedDays)) plannedDays[offset] += slot.QtyPlanned;
        }

        (bool HasCapacity, DateOnly? Date) Suggest(int stageId, int remaining)
        {
            if (!dailyByStage.TryGetValue(stageId, out var perDay) || perDay <= 0m) return (false, null);
            if (!plannedByStageOffset.TryGetValue(stageId, out var plannedDays)) plannedDays = new int[60];
            for (var offset = 0; offset < 60; offset++)
            {
                if (plannedDays[offset] + remaining <= perDay) return (true, today.AddDays(offset));
            }
            return (true, null);
        }

        var rows = new List<LateOrderRow>();
        foreach (var order in orders)
        {
            var orderProgress = progressByOrder.TryGetValue(order.Id, out var orderRows)
                ? orderRows : Array.Empty<StageProgressRow>();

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
            var remaining = Math.Max(0, order.Qty - completed);

            DateOnly? suggested = null;
            if (currentStage is not null)
            {
                var (hasCapacity, date) = Suggest(currentStage.Id, remaining);
                suggested = hasCapacity ? date : order.DueDate;
            }
            rows.Add(new LateOrderRow(order.Id, order.OrderNumber,
                customers.TryGetValue(order.CustomerId, out var name) ? name : "—",
                order.Department, order.DueDate, today.DayNumber - order.DueDate.DayNumber, order.Qty, completed,
                suggested, order.DelayNotifiedAt is not null));
        }

        return rows.OrderByDescending(row => row.DaysLate).ToList();
    }

    /// <summary>أقرب يوم فيه طاقة فاضية للمرحلة الحالية للأمر.</summary>
    public async Task<DateOnly?> SuggestRescheduleAsync(int orderId, CancellationToken cancellationToken = default)
    {
        var order = await _db.ProductionOrders.AsNoTracking().Include(o => o.StageProgress)
            .FirstOrDefaultAsync(o => o.Id == orderId, cancellationToken);
        if (order is null) return null;

        var stages = await _db.ProductionStages.AsNoTracking().Where(s => s.IsActive)
            .OrderBy(s => s.SortOrder).ToListAsync(cancellationToken);
        var progress = order.StageProgress.ToDictionary(p => p.StageId);
        var current = stages.FirstOrDefault(stage =>
            order.Qty - (progress.TryGetValue(stage.Id, out var row) ? row.QtyCompleted : 0) > 0);
        if (current is null) return null;

        var remaining = order.Qty - (progress.TryGetValue(current.Id, out var at) ? at.QtyCompleted : 0);
        var capacity = await _db.StageCapacities.AsNoTracking()
            .FirstOrDefaultAsync(c => c.StageId == current.Id && c.IsActive, cancellationToken);
        var perDay = capacity?.DailyQty ?? 0m;
        if (perDay <= 0m) return order.DueDate;

        var start = _clock.Today;
        for (var offset = 0; offset < 60; offset++)
        {
            var date = start.AddDays(offset);
            var planned = await _db.ProductionScheduleSlots.AsNoTracking()
                .Where(s => s.StageId == current.Id && s.WorkDate == date && s.Status != "cancelled")
                .SumAsync(s => (int?)s.QtyPlanned, cancellationToken) ?? 0;
            if (planned + remaining <= perDay) return date;
        }

        return null;
    }

    /// <summary>تسجيل إن العميل اتبلّغ بالتأخير (بيتنادى بعد ما الموظف يبعت الرسالة).</summary>
    public async Task<Result> MarkDelayNotifiedAsync(int orderId, DateOnly? suggestedDate = null,
        CancellationToken cancellationToken = default)
    {
        var order = await _db.ProductionOrders.FirstOrDefaultAsync(o => o.Id == orderId, cancellationToken);
        if (order is null) return Result.Failure(new Error("production.order", "أمر التشغيل غير موجود"));

        order.DelayNotifiedAt = _clock.UtcNow;
        if (suggestedDate is not null) order.SuggestedRescheduleDate = suggestedDate;
        await _db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    /// <summary>يطبّق التاريخ المقترح على أمر الإنتاج بعد موافقة الموظف.</summary>
    public async Task<Result> ApplyRescheduleAsync(int orderId, DateOnly newDueDate,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Production, PermissionAction.Edit))
            return Result.Failure(new Error("production.permission", "لا تملك صلاحية تعديل أمر التشغيل"));

        var order = await _db.ProductionOrders.FirstOrDefaultAsync(o => o.Id == orderId, cancellationToken);
        if (order is null) return Result.Failure(new Error("production.order", "أمر التشغيل غير موجود"));
        if (newDueDate < order.OrderDate)
            return Result.Failure(new Error("production.dates", "التاريخ الجديد قبل تاريخ الأمر"));

        var previous = order.DueDate;
        order.DueDate = newDueDate;
        order.SuggestedRescheduleDate = null;
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync("production.reschedule", nameof(ProductionOrder), order.Id.ToString(),
            oldValueJson: previous.ToString("yyyy-MM-dd"), newValueJson: newDueDate.ToString("yyyy-MM-dd"),
            cancellationToken: cancellationToken);

        return Result.Success();
    }
}
