using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>سطر شيت جرد: في الجرد الأعمى رصيد النظام بيكون مخفي (null).</summary>
public sealed record CountSheetRow(int ItemId, string Sku, string Name, string Unit, decimal? SystemQty,
    decimal OnHandQty, decimal AvgCost);

/// <summary>جدول جرد دوري: المخزن والتكرار والاستحقاق القادم.</summary>
public sealed record CountScheduleRow(int Id, int WarehouseId, string WarehouseName, string Frequency,
    DateOnly NextDueDate, DateOnly? LastCountDate, bool IsOverdue);

/// <summary>عمر آخر جرد لكل مخزن: الأيام اللي فاتت من غير جرد.</summary>
public sealed record WarehouseCountAge(int WarehouseId, string WarehouseName, DateOnly? LastCountDate, int DaysSince);

/// <summary>
/// الجرد: وضع أعمى، وقفل المخزن أثناء الجرد، وجرد دوري مجدول بتذكير.
/// (بنود ٩٤، ٩٥، ٩٦)
/// </summary>
public sealed partial class InventoryService
{
    /// <summary>
    /// شيت الجرد. في الوضع الأعمى العامل بيكتب الكمية الفعلية من غير ما يشوف رصيد النظام،
    /// والفرق بيتحسب بعدين — أدق بكتير في اكتشاف العجز.
    /// </summary>
    public async Task<IReadOnlyList<CountSheetRow>> BuildCountSheetAsync(int warehouseId, bool blind,
        CancellationToken cancellationToken = default)
    {
        // شيت الجرد بيخص **مخزن واحد**: الأصناف اللي ليها صف رصيد في المخزن ده بس.
        // قبل كده كان بيجيب كل الأصناف النشطة (١٧ صنف) بينما المخزن فيه ٣ — فالكارت بيقول
        // ١٧ والقايمة فيها أصناف مخازن تانية (DTF في مخزن خياطة)، والفروق بتتحسب على أصناف
        // مش موجودة. الصنف اللي ملهوش صف رصيد في المخزن ده مش من شغله أصلًا.
        // مخزن لسه مالوش أي صف رصيد (مخزن جديد) مفيش حاجة نقيّد بيها الشيت — بنجيب كل الأصناف
        // النشطة وكل واحد يظهر برصيد صفر، لأن ورقة فاضية مش جرد. التقيد باللي له صف رصيد
        // بيفضل شغال في أي مخزن فيه أرصدة، وهو اللي بيمنع أصناف مخزن تاني تظهر هنا.
        var warehouseHasBalances = await _db.StockBalances.AsNoTracking()
            .AnyAsync(b => b.WarehouseId == warehouseId, cancellationToken);

        var items = await _db.Items.AsNoTracking()
            .Where(i => !i.IsDeleted && i.IsActive
                        && (!warehouseHasBalances
                            || _db.StockBalances.Any(b => b.ItemId == i.Id && b.WarehouseId == warehouseId)))
            .OrderBy(i => i.Sku)
            .Select(i => new { i.Id, i.Sku, i.Name, i.BaseUnit, i.AvgCost })
            .ToListAsync(cancellationToken);

        var balances = await _db.StockBalances.AsNoTracking()
            .Where(b => b.WarehouseId == warehouseId)
            .Select(b => new { b.ItemId, b.Qty, b.AvgCost })
            .ToListAsync(cancellationToken);

        // الورقة بتشمل كل الأصناف النشطة، والصنف اللي ملهوش صف رصيد في المخزن ده بيظهر برصيد صفر.
        // قبل كده الورقة كانت بتتبني من الأرصدة بس، فمخزن جديد (أو صنف لسه مااتسجلش فيه) كان
        // بيطلع ورقة فاضية ومفيش طريقة تعدّ اللي موجود فعلًا.
        var onHandByItem = balances.GroupBy(b => b.ItemId)
            .ToDictionary(g => g.Key, g => g.Sum(b => b.Qty));

        // قيمة الفرق في الشيت بتتقيّم بتكلفة المخزن اللي بيتجرد، وإلا متوسط الصنف — نفس قاعدة
        // التسوية اللي بترحّل القيد ونفس قاعدة قيمة المخزون في كل الشاشات. قبل كده الشيت كان
        // بيعرض قيمة بمتوسط الصنف والقيد بيرحّل بمتوسط المخزن، فنفس الفرق كان بيطلع برقمين.
        var costByItem = balances.Where(b => b.AvgCost != null)
            .GroupBy(b => b.ItemId)
            .ToDictionary(g => g.Key, g => g.First().AvgCost!.Value);

        return items.Select(item =>
        {
            var onHand = onHandByItem.TryGetValue(item.Id, out var qty) ? qty : 0m;
            var cost = costByItem.TryGetValue(item.Id, out var warehouseCost) ? warehouseCost : item.AvgCost;
            return new CountSheetRow(item.Id, item.Sku, item.Name, item.BaseUnit ?? "قطعة",
                blind ? null : RoundingPolicy.Quantity(onHand), RoundingPolicy.Quantity(onHand), cost);
        }).ToList();
    }

    /// <summary>
    /// جرد أعمى: الكميات بتتسجل من غير رصيد النظام، والمخزن بيتقفل للحركة من لحظة البدء
    /// لحد اعتماد التسوية (بند ٩٥).
    /// </summary>
    public async Task<Result<StockCount>> CreateBlindCountAsync(int warehouseId, DateOnly countDate,
        IReadOnlyList<(int ItemId, decimal CountedQty, string? Reason)> lines,
        CancellationToken cancellationToken = default)
    {
        var created = await CreateCountAsync(warehouseId, countDate, isBlind: true, lines, cancellationToken);
        if (created.IsFailure) return created;

        var count = created.Value;
        count.LockWarehouse = true;
        count.LockedAt = _clock.UtcNow;
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync("stock.count.blind", nameof(StockCount), count.Id.ToString(),
            newValueJson: $"warehouse={warehouseId};lines={count.Lines.Count};locked=true",
            cancellationToken: cancellationToken);

        return created;
    }

    /// <summary>المخزن مقفول لو فيه جرد مفتوح (مسودة) وقافل الحركة.</summary>
    public async Task<bool> IsWarehouseLockedAsync(int warehouseId, CancellationToken cancellationToken = default)
    {
        var lockDuringCount = await _settings.GetBoolAsync("Stock.LockDuringCount", true, cancellationToken);
        if (!lockDuringCount) return false;

        return await _db.StockCounts.AsNoTracking().AnyAsync(
            c => c.WarehouseId == warehouseId && c.LockWarehouse && c.UnlockedAt == null && c.Status != "approved",
            cancellationToken);
    }

    /// <summary>المخازن المقفولة دلوقتي بسبب جرد جاري.</summary>
    public async Task<IReadOnlyList<int>> LockedWarehousesAsync(CancellationToken cancellationToken = default) =>
        await _db.StockCounts.AsNoTracking()
            .Where(c => c.LockWarehouse && c.UnlockedAt == null && c.Status != "approved")
            .Select(c => c.WarehouseId).Distinct().ToListAsync(cancellationToken);

    /// <summary>يفتح قفل المخزن بعد اعتماد التسوية أو إلغاء الجرد.</summary>
    public async Task<Result> UnlockWarehouseAsync(int stockCountId, string? reason = null,
        CancellationToken cancellationToken = default)
    {
        var count = await _db.StockCounts.FirstOrDefaultAsync(c => c.Id == stockCountId, cancellationToken);
        if (count is null) return Result.Failure(new Error("count.missing", "الجرد غير موجود"));
        if (count.UnlockedAt is not null) return Result.Success();

        count.LockWarehouse = false;
        count.UnlockedAt = _clock.UtcNow;
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync("stock.count.unlock", nameof(StockCount), count.Id.ToString(),
            newValueJson: reason ?? "فتح المخزن بعد الجرد", cancellationToken: cancellationToken);

        return Result.Success();
    }

    /// <summary>جدول جرد دوري لمخزن: شهري أو ربع سنوي، بتاريخ الاستحقاق القادم.</summary>
    public async Task<Result<StockCountSchedule>> SaveCountScheduleAsync(int warehouseId, string frequency,
        DateOnly nextDueDate, string? notes = null, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Stock, PermissionAction.Edit))
            return Result.Failure<StockCountSchedule>(new Error("count.permission", "لا تملك صلاحية ضبط جدول الجرد"));
        if (frequency is not ("monthly" or "quarterly" or "semiannual"))
            return Result.Failure<StockCountSchedule>(new Error("count.frequency", "التكرار لازم يكون شهري أو ربع سنوي أو نصف سنوي"));

        var warehouse = await _db.Warehouses.FirstOrDefaultAsync(w => w.Id == warehouseId, cancellationToken);
        if (warehouse is null)
            return Result.Failure<StockCountSchedule>(new Error("count.warehouse", "المخزن غير موجود"));

        var schedule = await _db.StockCountSchedules
            .FirstOrDefaultAsync(s => s.WarehouseId == warehouseId, cancellationToken);
        if (schedule is null)
        {
            schedule = new StockCountSchedule { WarehouseId = warehouseId, CreatedAt = _clock.UtcNow };
            _db.StockCountSchedules.Add(schedule);
        }

        schedule.Frequency = frequency;
        schedule.NextDueDate = nextDueDate;
        schedule.Notes = notes;
        schedule.IsActive = true;

        await _db.SaveChangesAsync(cancellationToken);
        return Result.Success(schedule);
    }

    /// <summary>الجرد المستحق اليوم أو المتأخر — تذكير للمخزن اللي لسه ما اتجردش.</summary>
    public async Task<IReadOnlyList<CountScheduleRow>> DueCountSchedulesAsync(DateOnly today,
        CancellationToken cancellationToken = default)
    {
        var rows = await (from schedule in _db.StockCountSchedules.AsNoTracking()
                          join warehouse in _db.Warehouses.AsNoTracking() on schedule.WarehouseId equals warehouse.Id
                          where schedule.IsActive && schedule.NextDueDate <= today
                          orderby schedule.NextDueDate
                          select new CountScheduleRow(schedule.Id, schedule.WarehouseId, warehouse.NameAr,
                              schedule.Frequency, schedule.NextDueDate, schedule.LastCountDate,
                              schedule.NextDueDate < today)).ToListAsync(cancellationToken);

        return rows;
    }

    /// <summary>يسجّل إن المخزن اتجرد ويرحّل الاستحقاق القادم حسب التكرار.</summary>
    public async Task<Result> MarkCountedAsync(int warehouseId, DateOnly countDate,
        CancellationToken cancellationToken = default)
    {
        var schedule = await _db.StockCountSchedules.FirstOrDefaultAsync(s => s.WarehouseId == warehouseId,
            cancellationToken);
        if (schedule is null) return Result.Success();

        schedule.LastCountDate = countDate;
        schedule.NextDueDate = schedule.Frequency switch
        {
            "quarterly" => countDate.AddMonths(3),
            "semiannual" => countDate.AddMonths(6),
            _ => countDate.AddMonths(1)
        };

        await _db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    /// <summary>تقرير «مخازن ما اتجردتش من ٩٠ يوم» (أو المدة المطلوبة).</summary>
    public async Task<IReadOnlyList<WarehouseCountAge>> WarehousesNotCountedSinceAsync(int days,
        CancellationToken cancellationToken = default)
    {
        var today = _clock.Today;
        var warehouses = await _db.Warehouses.AsNoTracking().Where(w => !w.IsDeleted)
            .Select(w => new { w.Id, w.NameAr }).ToListAsync(cancellationToken);

        var lastCounts = await _db.StockCounts.AsNoTracking()
            .Where(c => c.Status == "approved")
            .GroupBy(c => c.WarehouseId)
            .Select(g => new { WarehouseId = g.Key, LastDate = g.Max(c => c.CountDate) })
            .ToListAsync(cancellationToken);

        return warehouses
            .Select(w =>
            {
                var last = lastCounts.FirstOrDefault(c => c.WarehouseId == w.Id)?.LastDate;
                var age = last is null ? int.MaxValue : today.DayNumber - last.Value.DayNumber;
                return new WarehouseCountAge(w.Id, w.NameAr, last, last is null ? -1 : age);
            })
            .Where(row => row.LastCountDate is null || row.DaysSince >= days)
            .OrderByDescending(row => row.DaysSince)
            .ToList();
    }
}
