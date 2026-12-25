using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>معامل تحويل وحدة لصنف: من وحدة الشراء لوحدة الصرف.</summary>
public sealed record UnitConversionRow(int Id, int ItemId, string ItemName, string FromUnit, string ToUnit,
    decimal Factor, bool IsActive);

/// <summary>
/// معامل تحويل الوحدات (بند ٩٣): الشراء باللفة أو الكجم والصرف بالمتر أو الجرام.
/// كل شاشة إدخال بتحوّل للوحدة الأساسية قبل الحفظ، والتحويل بيتخزن لكل صنف.
/// </summary>
public sealed partial class InventoryService
{
    public async Task<Result<ItemUnitConversion>> SaveUnitConversionAsync(int itemId, string fromUnit, string toUnit,
        decimal factor, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Items, PermissionAction.Edit))
            return Result.Failure<ItemUnitConversion>(new Error("unit.permission", "لا تملك صلاحية تعديل وحدات الصنف"));
        if (string.IsNullOrWhiteSpace(fromUnit) || string.IsNullOrWhiteSpace(toUnit))
            return Result.Failure<ItemUnitConversion>(new Error("unit.names", "وحدة الشراء ووحدة الصرف مطلوبتين"));
        if (factor <= 0m)
            return Result.Failure<ItemUnitConversion>(new Error("unit.factor", "معامل التحويل لازم يكون أكبر من صفر"));
        if (string.Equals(fromUnit.Trim(), toUnit.Trim(), StringComparison.OrdinalIgnoreCase))
            return Result.Failure<ItemUnitConversion>(new Error("unit.same", "الوحدتين متطابقتين، مفيش تحويل"));

        var item = await _db.Items.FirstOrDefaultAsync(i => i.Id == itemId && !i.IsDeleted, cancellationToken);
        if (item is null) return Result.Failure<ItemUnitConversion>(new Error("unit.item", "الصنف غير موجود"));

        var conversion = await _db.ItemUnitConversions
            .FirstOrDefaultAsync(c => c.ItemId == itemId && c.FromUnit == fromUnit.Trim() && c.ToUnit == toUnit.Trim(),
                cancellationToken);
        if (conversion is null)
        {
            conversion = new ItemUnitConversion
            {
                ItemId = itemId, FromUnit = fromUnit.Trim(), ToUnit = toUnit.Trim(), CreatedAt = _clock.UtcNow
            };
            _db.ItemUnitConversions.Add(conversion);
        }

        conversion.Factor = RoundingPolicy.Quantity(factor);
        conversion.IsActive = true;

        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("stock.unit.save", nameof(ItemUnitConversion), conversion.Id.ToString(),
            newValueJson: $"item={itemId};{conversion.FromUnit}->{conversion.ToUnit};factor={conversion.Factor}",
            cancellationToken: cancellationToken);

        return Result.Success(conversion);
    }

    public async Task<IReadOnlyList<UnitConversionRow>> ListUnitConversionsAsync(int? itemId = null,
        CancellationToken cancellationToken = default)
    {
        var query = from conversion in _db.ItemUnitConversions.AsNoTracking()
                    join item in _db.Items.AsNoTracking() on conversion.ItemId equals item.Id
                    where itemId == null || conversion.ItemId == itemId
                    orderby item.Name, conversion.FromUnit
                    select new UnitConversionRow(conversion.Id, conversion.ItemId, item.Name, conversion.FromUnit,
                        conversion.ToUnit, conversion.Factor, conversion.IsActive);

        return await query.ToListAsync(cancellationToken);
    }

    /// <summary>يحوّل كمية من وحدة الإدخال للوحدة الأساسية للصنف.</summary>
    public async Task<Result<decimal>> ToBaseUnitAsync(int itemId, decimal qty, string? unit,
        CancellationToken cancellationToken = default)
    {
        if (qty <= 0m) return Result.Failure<decimal>(new Error("unit.qty", "الكمية لازم تكون أكبر من صفر"));
        if (string.IsNullOrWhiteSpace(unit)) return Result.Success(RoundingPolicy.Quantity(qty));

        var item = await _db.Items.AsNoTracking().FirstOrDefaultAsync(i => i.Id == itemId, cancellationToken);
        if (item is null) return Result.Failure<decimal>(new Error("unit.item", "الصنف غير موجود"));

        if (string.Equals(unit.Trim(), item.BaseUnit, StringComparison.OrdinalIgnoreCase))
            return Result.Success(RoundingPolicy.Quantity(qty));

        var conversion = await _db.ItemUnitConversions.AsNoTracking()
            .FirstOrDefaultAsync(c => c.ItemId == itemId && c.FromUnit == unit.Trim() && c.IsActive, cancellationToken);
        if (conversion is null)
            return Result.Failure<decimal>(new Error("unit.missing",
                $"مفيش معامل تحويل من {unit} للوحدة الأساسية ({item.BaseUnit}) للصنف {item.Name}"));

        return Result.Success(RoundingPolicy.Quantity(qty * conversion.Factor));
    }

    /// <summary>يرجّع الكمية بالوحدة الأساسية لوحدة العرض (مثلاً متر ← لفة) للتقارير.</summary>
    public async Task<Result<decimal>> FromBaseUnitAsync(int itemId, decimal qty, string? unit,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(unit)) return Result.Success(RoundingPolicy.Quantity(qty));

        var conversion = await _db.ItemUnitConversions.AsNoTracking()
            .FirstOrDefaultAsync(c => c.ItemId == itemId && c.ToUnit == unit.Trim() && c.IsActive, cancellationToken);
        if (conversion is null || conversion.Factor <= 0m)
            return Result.Failure<decimal>(new Error("unit.missing", $"مفيش معامل تحويل لوحدة {unit}"));

        return Result.Success(RoundingPolicy.Quantity(qty / conversion.Factor));
    }

    public async Task<Result> DeleteUnitConversionAsync(int id, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Items, PermissionAction.Edit))
            return Result.Failure(new Error("unit.permission", "لا تملك صلاحية تعديل وحدات الصنف"));

        var conversion = await _db.ItemUnitConversions.FirstOrDefaultAsync(c => c.Id == id, cancellationToken);
        if (conversion is null) return Result.Failure(new Error("unit.missing", "معامل التحويل غير موجود"));

        conversion.IsActive = false;
        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("stock.unit.delete", nameof(ItemUnitConversion), conversion.Id.ToString(),
            oldValueJson: $"item={conversion.ItemId};{conversion.FromUnit}->{conversion.ToUnit};factor={conversion.Factor}",
            cancellationToken: cancellationToken);
        return Result.Success();
    }
}
