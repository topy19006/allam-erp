using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>بيانات صنف من الشاشة — نفس الحقول اللي المستخدم بيكتبها، مفيش رقم ثابت في الكود.</summary>
public sealed record ItemDraft(
    string Sku, string Name, string? NameEn, string? BaseUnit, int? CategoryId,
    decimal SalePrice, decimal MinQty, decimal AvgCost, bool IsActive = true, string? ChangeReason = null);

/// <summary>
/// إضافة وتعديل الأصناف من جوه البرنامج. قبل كده الأصناف كانت بتتضاف باستيراد Excel بس،
/// ومكانش فيه أي طريقة لتعديل اسم أو وحدة أو سعر بعد الاستيراد (خدمة تغيير الأسعار كانت موجودة
/// بس مفيش شاشة بتنادي عليها). أي تعديل في سعر البيع أو التكلفة بيمشي على
/// <see cref="PriceChangeService"/> عشان يتسجل في سجل تغيير الأسعار.
/// </summary>
public sealed class ItemService
{
    private readonly IAppDbContext _db;
    private readonly PriceChangeService _prices;
    private readonly IAuditWriter _audit;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;

    public ItemService(IAppDbContext db, PriceChangeService prices, IAuditWriter audit,
        ICurrentUser currentUser, IClock clock)
    {
        _db = db;
        _prices = prices;
        _audit = audit;
        _currentUser = currentUser;
        _clock = clock;
    }

    public async Task<Result<Item>> CreateAsync(ItemDraft draft, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Items, PermissionAction.Create))
            return Result.Failure<Item>(new Error("item.permission", "لا تملك صلاحية إضافة أصناف"));

        var error = await ValidateAsync(draft, null, cancellationToken);
        if (error is not null) return Result.Failure<Item>(error);

        var item = new Item
        {
            Sku = draft.Sku.Trim(),
            Name = draft.Name.Trim(),
            NameEn = NullIfEmpty(draft.NameEn),
            BaseUnit = NullIfEmpty(draft.BaseUnit),
            CategoryId = draft.CategoryId,
            SalePrice = RoundingPolicy.Money(draft.SalePrice),
            MinQty = RoundingPolicy.Quantity(draft.MinQty),
            AvgCost = RoundingPolicy.Money(draft.AvgCost),
            IsActive = draft.IsActive,
            CreatedAt = _clock.UtcNow
        };
        _db.Items.Add(item);
        await _db.SaveChangesAsync(cancellationToken);

        // صنف جديد بسعر أو تكلفة: البداية بتتسجل كتغيير من صفر عشان السجل يبقى كامل من أول يوم.
        if (item.SalePrice != 0m)
            await _prices.RecordAsync(item.Id, "sale", 0m, item.SalePrice, draft.ChangeReason, cancellationToken);
        if (item.AvgCost != 0m)
            await _prices.RecordAsync(item.Id, "cost", 0m, item.AvgCost, draft.ChangeReason, cancellationToken);

        await _audit.WriteAsync("item.create", nameof(Item), item.Id.ToString(),
            newValueJson: $"sku={item.Sku};name={item.Name};unit={item.BaseUnit};sale={item.SalePrice};cost={item.AvgCost}",
            cancellationToken: cancellationToken);

        return Result.Success(item);
    }

    public async Task<Result<Item>> UpdateAsync(int itemId, ItemDraft draft,
        CancellationToken cancellationToken = default, bool allowBelowCost = false)
    {
        if (!_currentUser.HasPermission(Modules.Items, PermissionAction.Edit))
            return Result.Failure<Item>(new Error("item.permission", "لا تملك صلاحية تعديل الأصناف"));

        var item = await _db.Items.FirstOrDefaultAsync(i => i.Id == itemId && !i.IsDeleted, cancellationToken);
        if (item is null) return Result.Failure<Item>(new Error("item.missing", "الصنف غير موجود"));

        var error = await ValidateAsync(draft, itemId, cancellationToken);
        if (error is not null) return Result.Failure<Item>(error);

        var oldSku = item.Sku;
        var oldName = item.Name;

        item.Sku = draft.Sku.Trim();
        item.Name = draft.Name.Trim();
        item.NameEn = NullIfEmpty(draft.NameEn);
        item.BaseUnit = NullIfEmpty(draft.BaseUnit);
        item.CategoryId = draft.CategoryId;
        item.MinQty = RoundingPolicy.Quantity(draft.MinQty);
        item.IsActive = draft.IsActive;
        await _db.SaveChangesAsync(cancellationToken);

        // السعر والتكلفة بيمشوا على خدمة تغيير الأسعار — هي اللي بتسجل القديم والجديد ومين غيّر.
        if (RoundingPolicy.Money(draft.SalePrice) != item.SalePrice ||
            RoundingPolicy.Money(draft.AvgCost) != item.AvgCost)
        {
            // الحماية بتتفعّل افتراضيًا، والتجاوز بييجي من شاشة الصنف بعد ما المستخدم يشوف الفرق ويوافق.
            var prices = await _prices.UpdatePricesAsync(itemId, draft.SalePrice, draft.AvgCost,
                draft.ChangeReason, allowBelowCost: allowBelowCost, cancellationToken: cancellationToken);
            if (prices.IsFailure) return Result.Failure<Item>(prices.Error);
            item = prices.Value;
        }

        await _audit.WriteAsync("item.update", nameof(Item), item.Id.ToString(),
            oldValueJson: $"sku={oldSku};name={oldName}",
            newValueJson: $"sku={item.Sku};name={item.Name};unit={item.BaseUnit};sale={item.SalePrice};cost={item.AvgCost}",
            reason: draft.ChangeReason, cancellationToken: cancellationToken);

        return Result.Success(item);
    }

    public Task<Item?> FindAsync(int itemId, CancellationToken cancellationToken = default) =>
        _db.Items.AsNoTracking().FirstOrDefaultAsync(i => i.Id == itemId && !i.IsDeleted, cancellationToken);

    public async Task<IReadOnlyList<ItemCategory>> CategoriesAsync(CancellationToken cancellationToken = default) =>
        await _db.ItemCategories.AsNoTracking().Where(c => !c.IsDeleted).OrderBy(c => c.Name)
            .ToListAsync(cancellationToken);

    private async Task<Error?> ValidateAsync(ItemDraft draft, int? excludeItemId, CancellationToken cancellationToken)
    {
        var sku = draft.Sku?.Trim() ?? string.Empty;
        if (sku.Length == 0) return new Error("item.sku", "كود الصنف مطلوب");
        if (string.IsNullOrWhiteSpace(draft.Name)) return new Error("item.name", "اسم الصنف مطلوب");
        if (draft.SalePrice < 0m) return new Error("item.sale", "سعر البيع لا يكون سالبًا");
        if (draft.MinQty < 0m) return new Error("item.min", "حد الطلب لا يكون سالبًا");
        if (draft.AvgCost < 0m) return new Error("item.cost", "متوسط التكلفة لا يكون سالبًا");

        var lowered = sku.ToLower();
        var duplicate = await _db.Items.AnyAsync(i => !i.IsDeleted && i.Sku.ToLower() == lowered &&
                                                      (excludeItemId == null || i.Id != excludeItemId),
            cancellationToken);
        if (duplicate) return new Error("item.duplicate", $"كود الصنف «{sku}» مستخدم بالفعل في صنف تاني");

        if (draft.CategoryId is int categoryId &&
            !await _db.ItemCategories.AnyAsync(c => c.Id == categoryId && !c.IsDeleted, cancellationToken))
            return new Error("item.category", "التصنيف غير موجود");

        return null;
    }

    private static string? NullIfEmpty(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
