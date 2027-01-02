using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>
/// كل أمر سلك بيبقى له أمر إنتاج بأربع مراحل (تحضير · طباعة · تجفيف · تشطيب) مربوط بيه.
/// السبب: سلسلة المراحل في النظام واحدة (ProductionService). لو عملنا سلسلة تانية جوه السلك
/// هيبقى عندنا نظامين مراحل ورقمين للعمالة لنفس الأمر.
/// المراحل بتتعمل من غير أجر — الأجر بيتسجل لما العمل يتسجل، والتحذير بيفضل شغال لحد ما يتسجل.
/// </summary>
public sealed class SilkProductionOrderLinker
{
    /// <summary>مراحل أمر السلك بالترتيب.</summary>
    public static readonly string[] StageNames = { "تحضير", "طباعة", "تجفيف", "تشطيب" };

    private readonly IAppDbContext _db;
    private readonly IClock _clock;
    private readonly IDocumentSequenceService? _numbers;

    public SilkProductionOrderLinker(IAppDbContext db, IClock clock, IDocumentSequenceService? numbers = null)
    {
        _db = db;
        _clock = clock;
        _numbers = numbers;
    }

    /// <summary>بيرجّع أمر الإنتاج المربوط بالأمر، وينشئه لو مش موجود. آمن يتنادى أكتر من مرة.</summary>
    public async Task<ProductionOrder> EnsureAsync(PrintingJob job, CancellationToken cancellationToken = default)
    {
        if (job.ProductionOrderId is int existingId)
        {
            var existing = await _db.ProductionOrders.FirstOrDefaultAsync(o => o.Id == existingId, cancellationToken);
            if (existing is not null) return existing;
        }

        var stages = new List<ProductionStage>();
        var sort = 200;
        foreach (var name in StageNames)
        {
            var stage = await _db.ProductionStages.FirstOrDefaultAsync(s => s.Name == name, cancellationToken);
            if (stage is null)
            {
                stage = new ProductionStage { Name = name, SortOrder = sort, IsActive = true, DepartmentKey = Departments.Silk };
                _db.ProductionStages.Add(stage);
                await _db.SaveChangesAsync(cancellationToken);
            }
            stages.Add(stage);
            sort++;
        }

        var today = _clock.Today;
        var order = new ProductionOrder
        {
            OrderNumber = await NextNumberAsync(today.Year, cancellationToken),
            Department = Departments.Silk,
            CustomerId = job.CustomerId,
            Qty = job.QtyRequired,
            SalePrice = job.SalePricePerPiece,
            // تاريخ أمر الإنتاج = تاريخ أمر العميل: التقارير والمسير بيقروا منه، فلو اتسجل بتاريخ
            // النهارده كان شغل الشهر اللي فات بيتحسب في الشهر الغلط.
            OrderDate = job.OrderDate.Year >= 1900 ? job.OrderDate : today,
            DueDate = today.AddDays(7),
            Status = "new",
            ProductionMode = "print",
            ProductName = job.DesignName,
            CreatedAt = _clock.UtcNow
        };
        foreach (var stage in stages)
            order.StageProgress.Add(new OrderStageProgress { StageId = stage.Id, QtyCompleted = 0, Status = "pending" });

        _db.ProductionOrders.Add(order);
        await _db.SaveChangesAsync(cancellationToken);

        job.ProductionOrderId = order.Id;
        await _db.SaveChangesAsync(cancellationToken);
        return order;
    }

    /// <summary>
    /// الأوامر القديمة اللي اتعملت قبل الربط: بتاخد أمر إنتاج بأربع مراحل زي الجديدة.
    /// بتتنادى من الترقية مرة واحدة — عشان محمد يفتح البرنامج يلاقي أوامره القديمة بمراحلها.
    /// </summary>
    public async Task<int> BackfillAsync(CancellationToken cancellationToken = default)
    {
        var jobs = await _db.PrintingJobs
            .Where(j => !j.IsDeleted && j.ProductionOrderId == null)
            .ToListAsync(cancellationToken);
        foreach (var job in jobs) await EnsureAsync(job, cancellationToken);
        return jobs.Count;
    }

    /// <summary>إلغاء أمر السلك بيلغي أمر الإنتاج بتاعه — أمر إنتاج شغال لأمر ملغي يبوّظ تقارير الإنتاج.</summary>
    public async Task CancelLinkedAsync(int? productionOrderId, CancellationToken cancellationToken = default)
    {
        if (productionOrderId is not int orderId) return;
        var order = await _db.ProductionOrders.FirstOrDefaultAsync(o => o.Id == orderId, cancellationToken);
        if (order is null || order.Status == "cancelled") return;
        order.Status = "cancelled";
        await _db.SaveChangesAsync(cancellationToken);
    }

    private async Task<string> NextNumberAsync(int year, CancellationToken cancellationToken)
    {
        if (_numbers is not null) return await _numbers.NextAsync(DocumentNumber.ProductionOrder, year, cancellationToken);

        // مسار الترقية (backfill) ممعاه خدمة التسلسل — بنكمّل من آخر رقم موجود بنفس السنة.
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
