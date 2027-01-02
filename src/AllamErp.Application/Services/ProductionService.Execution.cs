using AllamErp.Application.Abstractions;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>سبب هالك من القائمة الثابتة.</summary>
public static class WasteReason
{
    public const string Ink = "ink";
    public const string Misprint = "misprint";
    public const string Fabric = "fabric";
    public const string Machine = "machine";
    public const string Handling = "handling";
    public const string Other = "other";

    public static readonly string[] All = { Ink, Misprint, Fabric, Machine, Handling, Other };

    public static string Label(string? code) => code switch
    {
        Ink => "حبر / خامة طباعة",
        Misprint => "طبعة غلط",
        Fabric => "عيب قماش",
        Machine => "عطل ماكينة",
        Handling => "تداول وتخزين",
        Other => "أخرى",
        _ => code ?? "—"
    };
}

/// <summary>بند تكلفة: مقدر مقابل فعلي بانحراف ونسبته.</summary>
public sealed record CostVarianceLine(string Category, string CategoryLabel, decimal Estimated, decimal Actual)
{
    public decimal Variance => RoundingPolicy.Money(Actual - Estimated);
    public decimal VariancePct => Estimated == 0m ? 0m : RoundingPolicy.Percent(Variance / Estimated * 100m);
    public bool IsAlert => Estimated > 0m && VariancePct > 10m;
}

/// <summary>مقارنة التكلفة المقدرة والفعلية لأمر تشغيل.</summary>
public sealed record OrderCostVariance(int OrderId, string OrderNumber, decimal EstimatedTotal, decimal ActualTotal,
    IReadOnlyList<CostVarianceLine> Lines)
{
    public decimal Variance => RoundingPolicy.Money(ActualTotal - EstimatedTotal);
    public decimal VariancePct => EstimatedTotal == 0m ? 0m : RoundingPolicy.Percent(Variance / EstimatedTotal * 100m);
    public bool NeedsAttention => VariancePct > 10m;
}

/// <summary>أغلى سبب هالك في الشهر.</summary>
public sealed record WasteReasonTotal(string ReasonCode, string ReasonLabel, int Qty, decimal Cost, int Times);

/// <summary>بيانات كارت التشغيل: رقم الأمر والمراحل وكود الـQR.</summary>
public sealed record WorkCardData(int OrderId, string OrderNumber, string CustomerName, string? ProductName,
    string Department, int Qty, DateOnly DueDate, string Token, string QrPayload,
    IReadOnlyList<(int StageId, string StageName, int QtyCompleted)> Stages);

/// <summary>حالة تسليم الأمر: المسلَّم والمتبقي.</summary>
public sealed record DeliveryStatus(int OrderId, string OrderNumber, int Qty, int DeliveredQty, int Remaining,
    bool IsClosed, IReadOnlyList<(string Number, DateOnly Date, int Qty)> Deliveries);

/// <summary>
/// تنفيذ الإنتاج: تكلفة مقدرة مقابل فعلية (١١١)، كارت تشغيل بالباركود (١١٢)، مؤقت المرحلة والكفاءة (١١٣)،
/// الهالك بالمرحلة والسبب (١١٤)، التسليم الجزئي بإيصال (١١٥)، مكونات الأمر (١١٨)،
/// ومقارنة الأقسام (١٢٤).
/// </summary>
public sealed partial class ProductionService
{
    // ── ١١١ تكلفة مقدرة مقابل فعلية ───────────────────────────────────────────
    public async Task<OrderCostVariance?> CostVarianceAsync(int orderId, CancellationToken cancellationToken = default)
    {
        var order = await _db.ProductionOrders.AsNoTracking().Include(o => o.CostLines)
            .FirstOrDefaultAsync(o => o.Id == orderId, cancellationToken);
        if (order is null) return null;

        // join بدل Any مترابطة: الـAny كانت بتعمل استعلام فرعي لكل سطر في ٥٠٠ ألف سطر خامات.
        var issuedMaterials = await (from line in _db.MaterialIssueLines.AsNoTracking()
                                     join issue in _db.MaterialIssues.AsNoTracking() on line.IssueId equals issue.Id
                                     where issue.ProductionOrderId == orderId && issue.Status == "posted"
                                     select (decimal?)line.TotalCost).SumAsync(cancellationToken) ?? 0m;

        var wages = await _db.ProductionLogs.AsNoTracking()
            .Where(l => l.ProductionOrderId == orderId).SumAsync(l => (decimal?)l.Wage, cancellationToken) ?? 0m;

        var waste = await _db.WasteLogs.AsNoTracking()
            .Where(w => w.ProductionOrderId == orderId).SumAsync(w => (decimal?)w.CostValue, cancellationToken) ?? 0m;

        var printing = RoundingPolicy.Money(order.PrintingCostPerPiece * order.Qty);

        var lines = new List<CostVarianceLine>
        {
            new("material", "خامات", RoundingPolicy.Money(order.CostLines.Where(c => c.Category == "material").Sum(c => c.Estimated)),
                RoundingPolicy.Money(issuedMaterials)),
            new("labour", "عمالة", RoundingPolicy.Money(order.CostLines.Where(c => c.Category == "labour").Sum(c => c.Estimated)),
                RoundingPolicy.Money(wages)),
            new("printing", "طباعة", RoundingPolicy.Money(order.CostLines.Where(c => c.Category == "printing").Sum(c => c.Estimated)),
                RoundingPolicy.Money(printing)),
            new("waste", "هالك", RoundingPolicy.Money(order.CostLines.Where(c => c.Category == "waste").Sum(c => c.Estimated)),
                RoundingPolicy.Money(waste))
        };

        var others = order.CostLines
            .Where(c => c.Category is not ("material" or "labour" or "printing" or "waste"))
            .GroupBy(c => c.Category)
            .Select(g => new CostVarianceLine(g.Key, g.Key, RoundingPolicy.Money(g.Sum(c => c.Estimated)),
                RoundingPolicy.Money(g.Sum(c => c.Actual))));
        lines.AddRange(others);

        var estimatedTotal = lines.Count == 0 ? order.EstimatedCost : RoundingPolicy.Money(lines.Sum(l => l.Estimated));
        var actualTotal = RoundingPolicy.Money(lines.Sum(l => l.Actual));
        if (estimatedTotal == 0m) estimatedTotal = RoundingPolicy.Money(order.EstimatedCost);

        return new OrderCostVariance(order.Id, order.OrderNumber, estimatedTotal, actualTotal, lines);
    }

    // ── ١١٢ كارت تشغيل بالباركود ──────────────────────────────────────────────
    /// <summary>كارت التشغيل بكود QR ثابت للأمر — العامل بيمسحه فيسجّل المرحلة.</summary>
    public async Task<Result<WorkCardData>> WorkCardAsync(int orderId, CancellationToken cancellationToken = default)
    {
        var order = await _db.ProductionOrders.Include(o => o.StageProgress)
            .FirstOrDefaultAsync(o => o.Id == orderId && !o.IsDeleted, cancellationToken);
        if (order is null) return Result.Failure<WorkCardData>(new Error("production.order", "أمر التشغيل غير موجود"));

        if (string.IsNullOrWhiteSpace(order.WorkCardToken))
        {
            order.WorkCardToken = Guid.NewGuid().ToString("N");
            await _db.SaveChangesAsync(cancellationToken);
        }

        var customer = await _db.Customers.AsNoTracking().Where(c => c.Id == order.CustomerId)
            .Select(c => c.Name).FirstOrDefaultAsync(cancellationToken) ?? "—";
        var stages = await _db.ProductionStages.AsNoTracking().Where(s => s.IsActive)
            .OrderBy(s => s.SortOrder).ToListAsync(cancellationToken);

        var progress = order.StageProgress.ToDictionary(p => p.StageId);
        var rows = stages.Select(stage => (stage.Id, stage.Name,
            progress.TryGetValue(stage.Id, out var row) ? row.QtyCompleted : 0)).ToList();

        return Result.Success(new WorkCardData(order.Id, order.OrderNumber, customer, order.ProductName,
            order.Department, order.Qty, order.DueDate, order.WorkCardToken!,
            $"ALLAM:WO:{order.Id}:{order.WorkCardToken}", rows));
    }

    /// <summary>
    /// مسح الكارت: start يبدأ المؤقت، stop يوقفه ويحسب الدقائق والكمية من غير إدخال يدوي.
    /// </summary>
    public async Task<Result<StageTimeEntry>> ScanStageAsync(string token, int stageId, string action = "start",
        int? employeeId = null, int? qtyCompleted = null, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
            return Result.Failure<StageTimeEntry>(new Error("scan.token", "كود الكارت مطلوب"));

        var order = await _db.ProductionOrders.FirstOrDefaultAsync(o => o.WorkCardToken == token.Trim(), cancellationToken);
        if (order is null) return Result.Failure<StageTimeEntry>(new Error("scan.card", "كارت التشغيل غير معروف"));
        if (order.Status is "delivered" or "cancelled")
            return Result.Failure<StageTimeEntry>(new Error("scan.closed", "الأمر مُسلَّم أو ملغي"));

        return action switch
        {
            "start" => await StartTimerAsync(order.Id, stageId, employeeId, cancellationToken),
            "stop" => await StopTimerByStageAsync(order.Id, stageId, qtyCompleted, cancellationToken),
            _ => Result.Failure<StageTimeEntry>(new Error("scan.action", "الإجراء لازم يكون start أو stop"))
        };
    }

    // ── ١١٣ مؤقت المرحلة والكفاءة ────────────────────────────────────────────
    public async Task<Result<StageTimeEntry>> StartTimerAsync(int orderId, int stageId, int? employeeId = null,
        CancellationToken cancellationToken = default)
    {
        var stage = await _db.ProductionStages.AsNoTracking().FirstOrDefaultAsync(s => s.Id == stageId, cancellationToken);
        if (stage is null) return Result.Failure<StageTimeEntry>(new Error("timer.stage", "المرحلة غير موجودة"));

        // الإغلاق بيثبّت التكلفة الفعلية: بعد كده مفيش تسجيل مرحلة جديدة على الأمر (نفس قاعدة الصرف).
        var orderStatus = await _db.ProductionOrders.AsNoTracking()
            .Where(o => o.Id == orderId && !o.IsDeleted)
            .Select(o => o.Status)
            .FirstOrDefaultAsync(cancellationToken);
        if (orderStatus is null)
            return Result.Failure<StageTimeEntry>(new Error("timer.order", "أمر التشغيل غير موجود"));
        if (ProductionLate.ClosedStatuses.Contains(orderStatus))
            return Result.Failure<StageTimeEntry>(new Error("timer.orderClosed",
                "الأمر مقفول — مفيش تسجيل مراحل بعد الإغلاق؛ افتحه الأول لو محتاج تسجّل شغل"));

        var running = await _db.StageTimeEntries
            .FirstOrDefaultAsync(t => t.ProductionOrderId == orderId && t.StageId == stageId && t.IsRunning,
                cancellationToken);
        if (running is not null)
            return Result.Failure<StageTimeEntry>(new Error("timer.running", "فيه مؤقت شغال بالفعل على المرحلة دي"));

        var entry = new StageTimeEntry
        {
            ProductionOrderId = orderId,
            StageId = stageId,
            EmployeeId = employeeId,
            StartedAt = _clock.UtcNow,
            IsRunning = true,
            CreatedByUserId = _currentUser.UserId
        };

        _db.StageTimeEntries.Add(entry);
        await _db.SaveChangesAsync(cancellationToken);
        return Result.Success(entry);
    }

    public async Task<Result<StageTimeEntry>> StopTimerAsync(int entryId, int? qtyCompleted = null,
        CancellationToken cancellationToken = default)
    {
        var entry = await _db.StageTimeEntries.FirstOrDefaultAsync(t => t.Id == entryId, cancellationToken);
        if (entry is null) return Result.Failure<StageTimeEntry>(new Error("timer.missing", "المؤقت غير موجود"));
        if (!entry.IsRunning) return Result.Failure<StageTimeEntry>(new Error("timer.stopped", "المؤقت متوقف بالفعل"));

        var minutes = (int)Math.Round((_clock.UtcNow - entry.StartedAt).TotalMinutes, MidpointRounding.AwayFromZero);
        entry.EndedAt = _clock.UtcNow;
        entry.Minutes = Math.Max(0, minutes);
        entry.IsRunning = false;
        entry.QtyCompleted = qtyCompleted;

        await _db.SaveChangesAsync(cancellationToken);
        return Result.Success(entry);
    }

    private async Task<Result<StageTimeEntry>> StopTimerByStageAsync(int orderId, int stageId, int? qtyCompleted,
        CancellationToken cancellationToken)
    {
        var entry = await _db.StageTimeEntries
            .FirstOrDefaultAsync(t => t.ProductionOrderId == orderId && t.StageId == stageId && t.IsRunning,
                cancellationToken);
        if (entry is null)
            return Result.Failure<StageTimeEntry>(new Error("timer.none", "مفيش مؤقت شغال على المرحلة دي"));

        return await StopTimerAsync(entry.Id, qtyCompleted, cancellationToken);
    }

    /// <summary>الكفاءة: الدقائق المعيارية (من طاقة المرحلة) ÷ الدقائق الفعلية المسجلة.</summary>
    public async Task<IReadOnlyList<StageEfficiencyRow>> StageEfficiencyAsync(int? orderId = null,
        CancellationToken cancellationToken = default)
    {
        // التجميع في SQL: تحميل كل سجلات الوقت ثم تجميعها في الذاكرة كان بيكبر مع كل بصمة (قياس ٣٠ ديسمبر).
        var entries = await _db.StageTimeEntries.AsNoTracking()
            .Where(t => !t.IsRunning && (orderId == null || t.ProductionOrderId == orderId))
            .GroupBy(t => t.StageId)
            .Select(g => new { StageId = g.Key, Minutes = g.Sum(x => x.Minutes),
                Qty = g.Sum(x => x.QtyCompleted ?? 0) })
            .ToListAsync(cancellationToken);

        var stages = await _db.ProductionStages.AsNoTracking().ToListAsync(cancellationToken);
        var capacities = await _db.StageCapacities.AsNoTracking().Where(c => c.IsActive)
            .ToListAsync(cancellationToken);

        return entries.Select(entry =>
        {
            var stage = stages.FirstOrDefault(s => s.Id == entry.StageId);
            var standard = capacities.FirstOrDefault(c => c.StageId == entry.StageId)?.StandardMinutesPerPiece ?? 0m;
            var standardMinutes = RoundingPolicy.Quantity(standard * entry.Qty);
            return new StageEfficiencyRow(entry.StageId, stage?.Name ?? "—", standardMinutes,
                entry.Minutes, entry.Qty);
        }).OrderBy(row => row.EfficiencyPct).ToList();
    }

    // ── ١١٤ الهالك بالمرحلة والسبب ───────────────────────────────────────────
    public async Task<Result<WasteLog>> LogWasteAsync(int? orderId, int? stageId, DateOnly workDate, int qty,
        string reasonCode, decimal costValue = 0m, int? responsibleEmployeeId = null, string? notes = null,
        CancellationToken cancellationToken = default)
    {
        if (qty <= 0) return Result.Failure<WasteLog>(new Error("waste.qty", "كمية الهالك لازم تكون أكبر من صفر"));
        if (!WasteReason.All.Contains(reasonCode))
            return Result.Failure<WasteLog>(new Error("waste.reason", "سبب الهالك لازم يكون من القائمة المعتمدة"));

        // الهالك بيدخل التكلفة الفعلية للأمر: تسجيله بعد الإغلاق بيغيّر تكلفة أمر اتقفل واتثبتت،
        // فالرقم المخزّن على الأمر والتقرير اللي بيحسب من الهالك بيبقوا رقمين لنفس الأمر.
        if (orderId is int wasteOrderId)
        {
            var wasteOrderStatus = await _db.ProductionOrders.AsNoTracking()
                .Where(o => o.Id == wasteOrderId && !o.IsDeleted)
                .Select(o => o.Status)
                .FirstOrDefaultAsync(cancellationToken);
            if (wasteOrderStatus is null)
                return Result.Failure<WasteLog>(new Error("waste.order", "أمر التشغيل غير موجود"));
            if (ProductionLate.ClosedStatuses.Contains(wasteOrderStatus))
                return Result.Failure<WasteLog>(new Error("waste.orderClosed",
                    "الأمر مقفول — الهالك بيتسجل قبل الإغلاق؛ افتح الأمر الأول لو محتاج تسجّله"));
        }

        string? responsibleName = null;
        if (responsibleEmployeeId is { } employeeId)
            responsibleName = await _db.Employees.AsNoTracking().Where(e => e.Id == employeeId)
                .Select(e => e.FullName).FirstOrDefaultAsync(cancellationToken);

        var log = new WasteLog
        {
            ProductionOrderId = orderId,
            StageId = stageId,
            WorkDate = workDate,
            Qty = qty,
            Reason = notes ?? WasteReason.Label(reasonCode),
            ReasonCode = reasonCode,
            ResponsibleEmployeeId = responsibleEmployeeId,
            ResponsibleName = responsibleName,
            CostValue = RoundingPolicy.Money(costValue)
        };

        _db.WasteLogs.Add(log);
        await _db.SaveChangesAsync(cancellationToken);
        return Result.Success(log);
    }

    /// <summary>أغلى ٥ أسباب هالك في الشهر بتكلفتها.</summary>
    public async Task<IReadOnlyList<WasteReasonTotal>> TopWasteReasonsAsync(int year, int month, int take = 5,
        CancellationToken cancellationToken = default)
    {
        var from = new DateOnly(year, month, 1);
        var to = from.AddMonths(1).AddDays(-1);

        var rows = await _db.WasteLogs.AsNoTracking()
            .Where(w => w.WorkDate >= from && w.WorkDate <= to)
            .Select(w => new { w.ReasonCode, w.Qty, w.CostValue }).ToListAsync(cancellationToken);

        return rows.GroupBy(r => r.ReasonCode ?? WasteReason.Other)
            .Select(group => new WasteReasonTotal(group.Key, WasteReason.Label(group.Key),
                group.Sum(r => r.Qty), RoundingPolicy.Money(group.Sum(r => r.CostValue)), group.Count()))
            .OrderByDescending(row => row.Cost)
            .Take(take)
            .ToList();
    }

    // ── ١١٥ التسليم الجزئي ───────────────────────────────────────────────────
    /// <summary>تسليم على دفعات: كل دفعة بإيصال، والمتبقي ظاهر، والتسليم الكامل بيقفل الأمر.</summary>
    public async Task<Result<DeliveryNote>> DeliverAsync(int orderId, int qty, DateOnly deliveryDate,
        string? notes = null, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Production, PermissionAction.Create))
            return Result.Failure<DeliveryNote>(new Error("delivery.permission", "لا تملك صلاحية تسجيل تسليم"));
        if (qty <= 0) return Result.Failure<DeliveryNote>(new Error("delivery.qty", "كمية التسليم لازم تكون أكبر من صفر"));

        var order = await _db.ProductionOrders.FirstOrDefaultAsync(o => o.Id == orderId && !o.IsDeleted, cancellationToken);
        if (order is null) return Result.Failure<DeliveryNote>(new Error("delivery.order", "أمر التشغيل غير موجود"));
        if (order.Status is "cancelled") return Result.Failure<DeliveryNote>(new Error("delivery.closed", "الأمر ملغي"));
        if (order.Status is ClosedStatus)
            return Result.Failure<DeliveryNote>(new Error("delivery.orderClosed",
                $"الأمر {order.OrderNumber} مقفول — افتحه الأول لو محتاج تسليم كمان"));

        var remaining = order.Qty - order.DeliveredQty;
        if (qty > remaining)
            return Result.Failure<DeliveryNote>(new Error("delivery.over",
                $"المتبقي على الأمر {remaining} والمطلوب تسليمه {qty}"));

        var number = await _numbers.NextAsync(DocumentNumber.DeliveryNote, deliveryDate.Year, cancellationToken);
        var note = new DeliveryNote
        {
            DeliveryNumber = number,
            ProductionOrderId = orderId,
            DeliveryDate = deliveryDate,
            Qty = qty,
            Notes = notes,
            CreatedAt = _clock.UtcNow
        };

        _db.DeliveryNotes.Add(note);
        order.DeliveredQty += qty;
        order.DeliveryDate = deliveryDate;
        if (order.DeliveredQty >= order.Qty)
        {
            order.Status = "delivered";
            order.ClosedAt = _clock.UtcNow;
        }

        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync("production.deliver", nameof(DeliveryNote), note.Id.ToString(),
            newValueJson: $"order={order.OrderNumber};qty={qty};delivered={order.DeliveredQty}/{order.Qty}",
            cancellationToken: cancellationToken);

        return Result.Success(note);
    }

    public async Task<DeliveryStatus?> DeliveryStatusAsync(int orderId, CancellationToken cancellationToken = default)
    {
        var order = await _db.ProductionOrders.AsNoTracking()
            .FirstOrDefaultAsync(o => o.Id == orderId, cancellationToken);
        if (order is null) return null;

        var notes = await _db.DeliveryNotes.AsNoTracking().Where(n => n.ProductionOrderId == orderId)
            .OrderBy(n => n.DeliveryDate).ThenBy(n => n.Id)
            .Select(n => new { n.DeliveryNumber, n.DeliveryDate, n.Qty }).ToListAsync(cancellationToken);

        return new DeliveryStatus(order.Id, order.OrderNumber, order.Qty, order.DeliveredQty,
            Math.Max(0, order.Qty - order.DeliveredQty), order.Status == "delivered",
            notes.Select(n => (n.DeliveryNumber, n.DeliveryDate, n.Qty)).ToList());
    }

    // ── ١١٨ مكونات الأمر ─────────────────────────────────────────────────────
    /// <summary>مكونات الأمر: قماش + طباعة + خياطة + تغليف، وتكلفتها بتتورّث للمنتج.</summary>
    public async Task<Result<IReadOnlyList<OrderComponent>>> SaveComponentsAsync(int orderId,
        IReadOnlyList<(string Kind, string? Description, decimal Qty, string? Unit, decimal UnitCost, int? ItemId)> lines,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Production, PermissionAction.Edit))
            return Result.Failure<IReadOnlyList<OrderComponent>>(new Error("component.permission", "لا تملك صلاحية تعديل مكونات الأمر"));

        var order = await _db.ProductionOrders.FirstOrDefaultAsync(o => o.Id == orderId && !o.IsDeleted, cancellationToken);
        if (order is null)
            return Result.Failure<IReadOnlyList<OrderComponent>>(new Error("component.order", "أمر التشغيل غير موجود"));

        // المكونات بتغيّر التكلفة المقدرة للأمر، والإغلاق بيثبّت الفعلي مقابلها — فتعديلها بعد الإغلاق
        // بيخلّي انحراف التكلفة المخزّن على أمر مقفول يتغيّر من ورا المستخدم.
        if (ProductionLate.ClosedStatuses.Contains(order.Status))
            return Result.Failure<IReadOnlyList<OrderComponent>>(new Error("component.orderClosed",
                "الأمر مقفول — مكونات الأمر بتتعدل قبل الإغلاق؛ افتحه الأول لو محتاج تعدّلها"));

        var existing = await _db.OrderComponents.Where(c => c.ProductionOrderId == orderId).ToListAsync(cancellationToken);
        _db.OrderComponents.RemoveRange(existing);

        var created = new List<OrderComponent>();
        foreach (var line in lines)
        {
            if (line.Qty < 0m || line.UnitCost < 0m)
                return Result.Failure<IReadOnlyList<OrderComponent>>(new Error("component.values", "الكمية والتكلفة لا تكون سالبة"));

            var component = new OrderComponent
            {
                ProductionOrderId = orderId,
                Kind = string.IsNullOrWhiteSpace(line.Kind) ? "other" : line.Kind,
                Description = line.Description,
                Qty = RoundingPolicy.Quantity(line.Qty),
                Unit = line.Unit,
                UnitCost = RoundingPolicy.Money(line.UnitCost),
                Cost = RoundingPolicy.Money(line.Qty * line.UnitCost),
                SourceType = "manual",
                CreatedAt = _clock.UtcNow
            };
            _db.OrderComponents.Add(component);
            created.Add(component);
        }

        await _db.SaveChangesAsync(cancellationToken);
        await RollUpComponentsAsync(orderId, cancellationToken);

        return Result.Success<IReadOnlyList<OrderComponent>>(created);
    }

    /// <summary>توريث تكلفة المكونات للمنتج: بند تكلفة لكل نوع + التكلفة المقدرة للأمر.</summary>
    public async Task<Result> RollUpComponentsAsync(int orderId, CancellationToken cancellationToken = default)
    {
        var order = await _db.ProductionOrders.Include(o => o.CostLines)
            .FirstOrDefaultAsync(o => o.Id == orderId, cancellationToken);
        if (order is null) return Result.Failure(new Error("component.order", "أمر التشغيل غير موجود"));

        var components = await _db.OrderComponents.AsNoTracking()
            .Where(c => c.ProductionOrderId == orderId).ToListAsync(cancellationToken);
        if (components.Count == 0) return Result.Success();

        foreach (var group in components.GroupBy(c => c.Kind))
        {
            var costLine = order.CostLines.FirstOrDefault(c => c.Category == group.Key && c.ItemId == null);
            if (costLine is null)
            {
                costLine = new OrderCostLine { ProductionOrderId = orderId, Category = group.Key };
                order.CostLines.Add(costLine);
            }

            costLine.Description = string.Join(" + ", group.Select(c => c.Description ?? c.Kind));
            costLine.Qty = RoundingPolicy.Quantity(group.Sum(c => c.Qty));
            costLine.Estimated = RoundingPolicy.Money(group.Sum(c => c.Cost));
        }

        order.EstimatedCost = RoundingPolicy.Money(order.CostLines.Sum(c => c.Estimated));
        await _db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    // ── ١٢٤ مقارنة الأداء بين الأقسام ────────────────────────────────────────
    public async Task<IReadOnlyList<DepartmentPerformanceRow>> DepartmentPerformanceAsync(DateOnly fromDate,
        DateOnly toDate, CancellationToken cancellationToken = default)
    {
        var orders = await _db.ProductionOrders.AsNoTracking()
            .Where(o => !o.IsDeleted && o.OrderDate >= fromDate && o.OrderDate <= toDate)
            // مفيش EstimatedCost/ActualCost هنا: التكلفة بتتحسب من الصرف والأجور والهالك وأوامر الطباعة،
            // مش من العمود المخزّن — العمود ده ممكن يكون صفر أو قديم.
            .Select(o => new { o.Id, o.Department, o.Qty, o.DeliveredQty, o.DueDate, o.Status, o.SalePrice })
            .ToListAsync(cancellationToken);

        if (orders.Count == 0) return Array.Empty<DepartmentPerformanceRow>();

        // نطاق الأوامر بـjoin بدل قائمة مفاتيح: ٦٠ ألف أمر كانت بتعمل "too many SQL variables" (قياس ٣٠ ديسمبر).
        var orderScope = _db.ProductionOrders.AsNoTracking()
            .Where(o => !o.IsDeleted && o.OrderDate >= fromDate && o.OrderDate <= toDate);

        var wages = await (from l in _db.ProductionLogs.AsNoTracking()
                           join o in orderScope on l.ProductionOrderId equals o.Id
                           group l by l.ProductionOrderId into g
                           select new { OrderId = g.Key, Wage = g.Sum(x => x.Wage) }).ToListAsync(cancellationToken);

        // سطور الصرف كانت بتتحمّل ككائنات كاملة (٥٠٠ ألف سطر) — بقى مجموع لكل أمر في SQL.
        var materials = await (from m in _db.MaterialIssues.AsNoTracking()
                               join o in orderScope on m.ProductionOrderId equals o.Id
                               join l in _db.MaterialIssueLines.AsNoTracking() on m.Id equals l.IssueId
                               group l by m.ProductionOrderId into g
                               select new { OrderId = g.Key, Cost = g.Sum(x => x.TotalCost) })
            .ToListAsync(cancellationToken);

        // الهالك بيتحمّل بالفترة ويتوزّع في الذاكرة: الهالك ممكن يكون على أمر إنتاج أو على أمر طباعة
        // (PrintingJobId) — الاستعلام القديم كان بياخد ProductionOrderId بس، فهالك الطباعة ماكانش بيتشاف.
        var waste = await _db.WasteLogs.AsNoTracking()
            .Where(w => w.WorkDate >= fromDate && w.WorkDate <= toDate)
            .Select(w => new { w.ProductionOrderId, w.PrintingJobId, w.Qty, w.CostValue })
            .ToListAsync(cancellationToken);

        // تكلفة أوامر الطباعة (سلك/DTF/سبلميشن) متسجلة على الـPrintingJob مش على أمر الإنتاج.
        // من غير السطور دي قسم الطباعة بيطلع تكلفة صفر وهامش ١٠٠٪ — رقم كدّاب.
        var orderIdsInRange = orderScope.Select(o => o.Id);
        var printingJobs = await _db.PrintingJobs.AsNoTracking()
            .Where(j => !j.IsDeleted && j.ProductionOrderId != null
                        && orderIdsInRange.Contains(j.ProductionOrderId.Value))
            .Select(j => new { j.Id, j.ProductionOrderId, j.ActualCost })
            .ToListAsync(cancellationToken);

        var timeEntries = await (from t in _db.StageTimeEntries.AsNoTracking()
                                 join o in orderScope on t.ProductionOrderId equals o.Id
                                 where !t.IsRunning
                                 select new { t.ProductionOrderId, t.Minutes, t.QtyCompleted }).ToListAsync(cancellationToken);
        var capacities = await _db.StageCapacities.AsNoTracking().Where(c => c.IsActive).ToListAsync(cancellationToken);
        var stages = await _db.ProductionStages.AsNoTracking().ToListAsync(cancellationToken);
        var today = _clock.Today;

        var rows = new List<DepartmentPerformanceRow>();
        foreach (var group in orders.GroupBy(o => string.IsNullOrWhiteSpace(o.Department) ? "sewing" : o.Department))
        {
            var departmentOrders = group.ToList();
            var departmentIds = departmentOrders.Select(o => o.Id).ToHashSet();

            var departmentJobs = printingJobs
                .Where(j => j.ProductionOrderId is { } linked && departmentIds.Contains(linked)).ToList();
            var jobIds = departmentJobs.Select(j => j.Id).ToHashSet();
            var departmentWaste = waste
                .Where(w => (w.ProductionOrderId is { } id && departmentIds.Contains(id))
                            || (w.PrintingJobId is { } jobId && jobIds.Contains(jobId)))
                .ToList();

            var materialCost = materials.Where(m => departmentIds.Contains(m.OrderId)).Sum(m => m.Cost);
            var wageCost = wages.Where(w => departmentIds.Contains(w.OrderId)).Sum(w => w.Wage);
            var jobCost = departmentJobs.Sum(j => j.ActualCost);
            var wasteQty = departmentWaste.Sum(w => w.Qty);

            var minutes = timeEntries.Where(t => departmentIds.Contains(t.ProductionOrderId)).Sum(t => t.Minutes);
            var pieces = timeEntries.Where(t => departmentIds.Contains(t.ProductionOrderId)).Sum(t => t.QtyCompleted ?? 0);
            var standardMinutes = stages
                .Select(stage => capacities.FirstOrDefault(c => c.StageId == stage.Id)?.StandardMinutesPerPiece ?? 0m)
                .DefaultIfEmpty(0m).Max();
            var efficiency = minutes <= 0m ? 0m : RoundingPolicy.Percent(standardMinutes * pieces / minutes * 100m);

            var totalQty = departmentOrders.Sum(o => o.Qty);
            var delivered = departmentOrders.Sum(o => o.DeliveredQty);
            var late = departmentOrders.Count(o => o.DueDate < today && !ProductionLate.IsProductionDone(o.Status));
            // الهالك مابيدخلش التكلفة: الخامة اتصرفت واتحسبت في الصرف أصلاً، وقيمة الهالك مذكرة
            // للعرض (WastePct) مش تكلفة تانية. نفس قاعدة تقرير الشاشة (DepartmentsAsync).
            var totalCost = RoundingPolicy.Money(materialCost + wageCost + jobCost);
            var revenue = RoundingPolicy.Money(departmentOrders.Sum(o => o.SalePrice * o.Qty));

            // قاعدة الهامش واحدة في المشروع كله (MarginMath): تكلفة مش مسجّلة أو سعر لسه ما اتحددش
            // ⇒ «مفيش نسبة» (null ⇒ «—»)، مش ١٠٠٪ ومش ٠٪.
            var revenueKnown = departmentOrders.Any(o => o.SalePrice > 0m);
            var margin = MarginMath.MarginPct(revenue, totalCost, costRecorded: totalCost > 0m,
                revenueKnown: revenueKnown);

            rows.Add(new DepartmentPerformanceRow(group.Key, departmentOrders.Count, totalQty, delivered, efficiency,
                totalQty == 0 ? 0m : RoundingPolicy.Percent(wasteQty * 100m / totalQty), late,
                totalQty == 0 ? 0m : RoundingPolicy.Money(totalCost / totalQty),
                margin,
                revenue));
        }

        return rows.OrderByDescending(row => row.Qty).ToList();
    }
}
