using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>
/// كل أمر DTF بيبقى له أمر إنتاج بأربع مراحل مربوط بيه — نفس مسار السلك بالحرف.
/// السبب واحد: سلسلة المراحل والأجور في النظام مصدرها واحد (<see cref="ProductionService"/>)
/// و<see cref="ProductionLog"/>، والمسير بيقرا منها. لو عملنا لأمر DTF سلسلة تانية،
/// هيبقى عندنا مصدرين للأجور ورقمين لنفس الشغل.
/// المراحل بتتعمل من غير أجر — الأجر بيتسجل لما العمل يتسجل على العامل.
/// </summary>
public sealed class DtfProductionOrderLinker
{
    /// <summary>مراحل أمر DTF بالترتيب — نفس أسماء <see cref="DtfStage.Label"/> عشان الشاشة والتقارير تتكلم بلغة واحدة.</summary>
    public static readonly string[] StageNames =
    {
        "تصميم معتمد", "طباعة الفيلم", "بودر وتحريض", "كبس على القطعة"
    };

    private readonly IAppDbContext _db;
    private readonly IClock _clock;
    private readonly IDocumentSequenceService? _numbers;

    public DtfProductionOrderLinker(IAppDbContext db, IClock clock, IDocumentSequenceService? numbers = null)
    {
        _db = db;
        _clock = clock;
        _numbers = numbers;
    }

    /// <summary>بيرجّع أمر الإنتاج المربوط بالأمر، وينشئه لو مش موجود. آمن يتنادى أكتر من مرة.</summary>
    public async Task<ProductionOrder> EnsureAsync(DtfOrder order, CancellationToken cancellationToken = default)
    {
        if (order.ProductionOrderId is int existingId)
        {
            var existing = await _db.ProductionOrders.FirstOrDefaultAsync(o => o.Id == existingId, cancellationToken);
            if (existing is not null) return existing;
        }

        var stages = new List<ProductionStage>();
        var sort = 300;
        foreach (var name in StageNames)
        {
            // البحث بالاسم + القسم: مراحل السلك أسماؤها مختلفة، والقيد بالاسم لوحده كان
            // ممكن يخطف مرحلة قسم تاني لو الأسماء اتشابهت يوم.
            var stage = await _db.ProductionStages
                .FirstOrDefaultAsync(s => s.Name == name && s.DepartmentKey == Departments.Dtf, cancellationToken);
            if (stage is null)
            {
                stage = new ProductionStage
                {
                    Name = name, SortOrder = sort, IsActive = true, DepartmentKey = Departments.Dtf
                };
                _db.ProductionStages.Add(stage);
                await _db.SaveChangesAsync(cancellationToken);
            }
            stages.Add(stage);
            sort++;
        }

        var today = _clock.Today;
        var qty = order.QtyRequired > 0 ? order.QtyRequired : order.QtyProduced;
        var unitPrice = qty > 0 ? RoundingPolicy.Round(order.SellingPriceTotal / qty, 4) : 0m;

        var productionOrder = new ProductionOrder
        {
            OrderNumber = await NextNumberAsync(today.Year, cancellationToken),
            Department = Departments.Dtf,
            CustomerId = order.CustomerId,
            Qty = qty,
            SalePrice = unitPrice,
            OrderDate = order.OrderDate == default ? today : order.OrderDate,
            DueDate = order.DueDate ?? today.AddDays(7),
            Status = "new",
            ProductionMode = "print",
            ProductName = order.JobName,
            CreatedAt = _clock.UtcNow
        };
        foreach (var stage in stages)
            productionOrder.StageProgress.Add(new OrderStageProgress { StageId = stage.Id, QtyCompleted = 0, Status = "pending" });

        _db.ProductionOrders.Add(productionOrder);
        await _db.SaveChangesAsync(cancellationToken);

        order.ProductionOrderId = productionOrder.Id;
        await _db.SaveChangesAsync(cancellationToken);
        return productionOrder;
    }

    private async Task<string> NextNumberAsync(int year, CancellationToken cancellationToken)
    {
        if (_numbers is not null) return await _numbers.NextAsync(DocumentNumber.ProductionOrder, year, cancellationToken);

        var prefix = $"{DocumentNumber.ProductionOrder}-{year}-";
        var numbers = await _db.ProductionOrders.AsNoTracking()
            .Where(o => o.OrderNumber.StartsWith(prefix))
            .Select(o => o.OrderNumber)
            .ToListAsync(cancellationToken);
        var last = numbers
            .Select(n => int.TryParse(n[prefix.Length..], out var value) ? value : 0)
            .DefaultIfEmpty(0).Max();
        return $"{prefix}{last + 1:0000}";
    }
}
