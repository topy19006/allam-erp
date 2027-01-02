using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>
/// إغلاق أمر التشغيل وإعادة فتحه. الإغلاق خطوة حقيقية في المطبعة: بعدها التكلفة الفعلية بتتثبّت،
/// ومحدش يقدر يصرف خامات على الأمر ولا يسجّل مرحلة ولا يعدّل تكلفته. الإعادة صلاحية مدير بسبب مكتوب
/// وكلها بتتسجل في سجل التدقيق.
/// </summary>
public sealed partial class ProductionService
{
    /// <summary>حالة الأمر بعد الإغلاق.</summary>
    public const string ClosedStatus = "closed";

    public async Task<Result<ProductionOrder>> CloseOrderAsync(int orderId, string? notes = null,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Production, PermissionAction.Edit))
            return Result.Failure<ProductionOrder>(new Error("production.permission", "إغلاق الأمر يحتاج صلاحية تعديل الإنتاج"));

        var order = await _db.ProductionOrders.FirstOrDefaultAsync(o => o.Id == orderId && !o.IsDeleted,
            cancellationToken);
        if (order is null)
            return Result.Failure<ProductionOrder>(new Error("production.order", "أمر التشغيل غير موجود"));
        if (string.Equals(order.Status, ClosedStatus, StringComparison.OrdinalIgnoreCase))
            return Result.Failure<ProductionOrder>(new Error("production.alreadyClosed",
                $"الأمر {order.OrderNumber} مقفول بالفعل"));
        if (string.Equals(order.Status, "cancelled", StringComparison.OrdinalIgnoreCase))
            return Result.Failure<ProductionOrder>(new Error("production.cancelled",
                $"الأمر {order.OrderNumber} ملغي — مينفعش يتقفل"));

        // ما يتقفلش وأمر ناقص التسليم: الكمية المطلوبة لازم تكون اتسلّمت كلها.
        if (order.DeliveredQty < order.Qty)
            return Result.Failure<ProductionOrder>(new Error("production.undelivered",
                $"متبقي {order.Qty - order.DeliveredQty} قطعة من {order.Qty} مااتسلّمتش — سلّم الأمر كله قبل الإغلاق"));

        // ولا وفيه صرف خامات لسه مسودة: التكلفة الفعلية مش هتبقى كاملة.
        var drafts = await _db.MaterialIssues.AsNoTracking()
            .Where(m => m.ProductionOrderId == order.Id
                        && m.Status != "posted" && m.Status != "cancelled")
            .Select(m => m.IssueNumber)
            .ToListAsync(cancellationToken);
        if (drafts.Count > 0)
            return Result.Failure<ProductionOrder>(new Error("production.draftIssues",
                "فيه صرف خامات لسه مش مرحّل: " + string.Join("، ", drafts)));

        var (cost, revenue) = await ActualFiguresAsync(order, cancellationToken);
        var previousStatus = order.Status;
        var previousCost = order.ActualCost;

        order.ActualCost = cost;
        order.Variance = RoundingPolicy.Money(cost - order.EstimatedCost);
        order.VariancePct = order.EstimatedCost > 0m
            ? RoundingPolicy.Percent(order.Variance / order.EstimatedCost * 100m)
            : 0m;
        order.Profit = RoundingPolicy.Money(revenue - cost);
        // ⚠️ القيمة المخزّنة صفر معناها «مفيش إيراد» أو «مفيش تكلفة مسجّلة» — **مش** «تكلفة صفر».
        // العرض بيعرض «—» لما CostMissing (DepartmentOrdersViewModel)، وأي حد بيقرا MarginPct
        // من الـDomain مباشرة لازم يتأكد من ActualCost الأول. الحقل decimal مش nullable،
        // فمفيش طريقة يخزّن «مش معروف» — القرار على العرض (MarginMath.MarginPct).
        order.MarginPct = revenue > 0m ? RoundingPolicy.Percent(order.Profit / revenue * 100m) : 0m;
        order.Status = ClosedStatus;
        order.ClosedAt = _clock.UtcNow;
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync("production.close", nameof(ProductionOrder), order.Id.ToString(),
            oldValueJson: $"status={previousStatus};actualCost={previousCost}",
            newValueJson: $"status={order.Status};actualCost={order.ActualCost};revenue={revenue};" +
                          $"profit={order.Profit};margin={order.MarginPct};delivered={order.DeliveredQty}/{order.Qty}",
            reason: string.IsNullOrWhiteSpace(notes) ? "إغلاق أمر التشغيل" : notes,
            cancellationToken: cancellationToken);

        return Result.Success(order);
    }

    public async Task<Result<ProductionOrder>> ReopenOrderAsync(int orderId, string reason,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(reason))
            return Result.Failure<ProductionOrder>(new Error("production.reason", "سبب إعادة فتح الأمر مطلوب"));

        if (!_currentUser.HasPermission(Modules.Settings, PermissionAction.Edit))
            return Result.Failure<ProductionOrder>(new Error("production.permission",
                "إعادة فتح أمر مقفول صلاحية مدير فقط"));

        var order = await _db.ProductionOrders.FirstOrDefaultAsync(o => o.Id == orderId && !o.IsDeleted,
            cancellationToken);
        if (order is null)
            return Result.Failure<ProductionOrder>(new Error("production.order", "أمر التشغيل غير موجود"));
        if (!string.Equals(order.Status, ClosedStatus, StringComparison.OrdinalIgnoreCase))
            return Result.Failure<ProductionOrder>(new Error("production.notClosed",
                $"الأمر {order.OrderNumber} مش مقفول — مفيش إغلاق يتراجع عنه"));

        var previousCost = order.ActualCost;
        var previousProfit = order.Profit;
        order.Status = "in_progress";
        order.ClosedAt = null;
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync("production.reopen", nameof(ProductionOrder), order.Id.ToString(),
            oldValueJson: $"status={ClosedStatus};actualCost={previousCost};profit={previousProfit}",
            newValueJson: $"status={order.Status};by={_currentUser.UserName}",
            reason: reason, cancellationToken: cancellationToken);

        return Result.Success(order);
    }

    /// <summary>التكلفة الفعلية والإيراد وقت الإغلاق: خامات + أجور + هالك + طباعة مربوطة، والإيراد من سعر الأمر.</summary>
    private async Task<(decimal Cost, decimal Revenue)> ActualFiguresAsync(ProductionOrder order,
        CancellationToken cancellationToken)
    {
        var materials = await (from line in _db.MaterialIssueLines
                               join issue in _db.MaterialIssues on line.IssueId equals issue.Id
                               where issue.ProductionOrderId == order.Id && issue.Status == "posted"
                               select line.TotalCost).SumAsync(cancellationToken);
        var wages = await _db.ProductionLogs.Where(l => l.ProductionOrderId == order.Id)
            .SumAsync(l => l.Wage, cancellationToken);
        var waste = await _db.WasteLogs.Where(w => w.ProductionOrderId == order.Id)
            .SumAsync(w => w.CostValue, cancellationToken);

        var jobIds = await _db.PrintingJobs.Where(j => j.ProductionOrderId == order.Id && !j.IsDeleted)
            .Select(j => j.Id).ToListAsync(cancellationToken);
        var printing = 0m;
        if (jobIds.Count > 0)
        {
            // أجور الشغلانات بقت على ProductionLogs بتاعة الأمر نفسه (فوق) — مش هنا،
            // عشان ما تتعدّدش. جدول PrintingStageLogs مالوش كاتب من الشاشة.
            printing = await _db.PrintingCostLines.Where(c => jobIds.Contains(c.JobId))
                            .SumAsync(c => c.Amount, cancellationToken)
                        // خامات الطباعة من جداول صرف الطباعة (+ صرف المخزن على الأمر)،
                        // مش من جدول صرف أوامر الإنتاج — نفس مصدر شاشة الربحية.
                        + (await PrintingMaterialCost.ByJobAsync(_db, jobIds, cancellationToken)).Values.Sum();
        }

        // شغل السبليميشن المرتبط بالأمر: تكلفته من ورقة تكلفة أمر السبليميشن (خامات + عمالة +
        // مصاريف + هالك للقسم). كانت مش داخلة في التكلفة الفعلية خالص، فأي أمر بيعدي على
        // السبليميشن كان بيتقفل بتكلفة ناقصة وربح أعلى من الحقيقة.
        var sublimation = await _db.SublimationOrders
            .Where(o => o.ProductionOrderId == order.Id && !o.IsDeleted
                        && o.Status != SublimationStatus.Cancelled)
            .SumAsync(o => (decimal?)o.TotalCost, cancellationToken) ?? 0m;

        // مكن الأمر: نفس اللي تقرير الأقسام و`DepartmentOrderSources` بيضيفوه (إهلاك داخلي
        // أو مصنعية خارجية للقطعة). قبل كده الإغلاق كان بيحسب خامات وأجور وهالك وطباعة بس،
        // فالتكلفة الفعلية المخزّنة على الأمر كانت أقل من تكلفة نفس الأمر في تقرير الأقسام
        // بنسبة المكن، والربح المخزّن أعلى من الحقيقة.
        var machineRate = order.MachineOwned ? order.MachineDepreciationPerUnit : order.MachineOutsourcePerUnit;
        var machine = RoundingPolicy.Money(machineRate * order.Qty);

        var cost = RoundingPolicy.Money(materials + wages + waste + printing + machine
                                        + RoundingPolicy.Money(sublimation));
        var revenue = RoundingPolicy.Money(order.DeliveredQty * order.SalePrice);
        return (cost, revenue);
    }
}
