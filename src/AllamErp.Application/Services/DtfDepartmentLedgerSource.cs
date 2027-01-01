using AllamErp.Domain.Common;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>
/// أرقام قسم DTF في تقرير أرباح الأقسام: أوامر DTF مش في أوامر التشغيل ولا أوامر الطباعة،
/// فالقسم بيقدّم أرقامه من جداوله: إيراد · مواد (صرف فعلي لو موجود وإلا التقدير) · عمالة · هالك ·
/// مصاريف مباشرة (كهرباء وصيانة وإهلاك/تطبيع وإيجار) · دقايق تشغيل من سجلات الشيتات.
/// </summary>
public sealed class DtfDepartmentLedgerSource : IDepartmentLedgerSource
{
    private readonly IAppDbContext _db;

    public DtfDepartmentLedgerSource(IAppDbContext db) => _db = db;

    public async Task<IReadOnlyList<DepartmentLedger>> ReadAsync(DateOnly fromDate, DateOnly toDate,
        CancellationToken cancellationToken = default)
    {
        var start = LocalDayRange.StartUtc(fromDate);
        var end = LocalDayRange.EndUtcInclusive(toDate);

        var orders = await _db.DtfOrders.AsNoTracking()
            .Where(o => !o.IsDeleted && o.Status != DtfStatus.Cancelled && o.Status != DtfStatus.Draft
                        && o.CreatedAt >= start && o.CreatedAt <= end)
            .Select(o => new { o.Id, o.SellingPriceTotal, o.ProductionOrderId })
            .ToListAsync(cancellationToken);

        if (orders.Count == 0) return Array.Empty<DepartmentLedger>();

        var ids = orders.Select(o => o.Id).ToList();
        var lines = await _db.DtfOrderCostLines.AsNoTracking()
            .Where(l => ids.Contains(l.OrderId))
            .Select(l => new { l.Category, l.Amount })
            .ToListAsync(cancellationToken);

        decimal Sum(params string[] categories)
        {
            var set = categories.ToHashSet(StringComparer.Ordinal);
            return lines.Where(l => set.Contains(l.Category)).Sum(l => l.Amount);
        }

        var actualMaterials = Sum(DtfCostCategory.MaterialIssue);
        var materials = actualMaterials > 0m ? actualMaterials : Sum(DtfCostCategory.Materials);
        var expenses = Sum(DtfCostCategory.Electricity, DtfCostCategory.Maintenance, DtfCostCategory.Machine,
            DtfCostCategory.Rent);

        var sheetIds = await _db.DtfSheets.AsNoTracking()
            .Where(s => !s.IsDeleted && s.CreatedAt >= start && s.CreatedAt <= end)
            .Select(s => s.Id)
            .ToListAsync(cancellationToken);

        var operatingMinutes = sheetIds.Count == 0
            ? 0m
            : await _db.DtfSheetLogs.AsNoTracking()
                .Where(l => sheetIds.Contains(l.SheetId))
                .SumAsync(l => (decimal?)l.CuringMinutes, cancellationToken) ?? 0m;

        // العمالة الفعلية: أجور سجلات الإنتاج على أوامر الإنتاج المربوطة بأوامر DTF في الفترة.
        // التقدير بالساعة اللي في بنود التكلفة مش أجر — مكانه التسعير، مش تقرير ربح القسم.
        // مفيش سجل → صفر، والشاشة بتقول «مش مسجلة» بدل ما تعرض تقدير على إنه فعلي.
        // العمالة من مكان واحد (DtfLabour): أجر مسجّل → الفعلي، مفيش → التقديري ومعلّم.
        // ربحية الأوامر بتقرا نفس الدالة، فمستحيل رقمين لنفس الأمر.
        var labourFigures = await DtfLabour.ByOrderAsync(_db,
            orders.Select(o => (o.Id, o.ProductionOrderId)).ToList(), fromDate, toDate, cancellationToken);
        var labour = RoundingPolicy.Money(labourFigures.Values.Sum(f => f.Amount));
        var labourSource = labourFigures.Values.Any(f => f.Source == DtfLabourFigure.Estimated)
            ? DtfLabourFigure.Estimated
            : labourFigures.Values.Any(f => f.Source == DtfLabourFigure.Actual)
                ? DtfLabourFigure.Actual
                : DtfLabourFigure.None;

        var ledger = new DepartmentLedger(Departments.Dtf,
            RoundingPolicy.Money(orders.Sum(o => o.SellingPriceTotal)),
            RoundingPolicy.Money(materials),
            RoundingPolicy.Money(labour),
            RoundingPolicy.Money(Sum(DtfCostCategory.Waste)),
            RoundingPolicy.Money(expenses),
            operatingMinutes,
            labourSource);

        return new[] { ledger };
    }
}
