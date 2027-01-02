using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>
/// المستحق للموردين: مصدر واحد لكل الشاشات اللي بتعرضه (لوحة المالك · شاشة المشتريات · أعمار ديون الموردين).
/// </summary>
public sealed record SupplierPayables(decimal Total, decimal OpenBills, decimal StoredBalances, int BillCount)
{
    /// <summary>الرقم جه من أرصدة الموردين المخزّنة لأن مفيش فواتير مسجّلة خالص.</summary>
    public bool FromStoredBalances => BillCount == 0;
}

/// <summary>فاتورة مورد مفتوحة: تاريخ استحقاقها والمتبقي عليها.</summary>
public sealed record SupplierPayableBill(DateOnly DueDate, decimal Remaining);

/// <summary>سطر مورد واحد: فواتيره المفتوحة ورصيده المخزّن.</summary>
public sealed record SupplierPayableLine(int SupplierId, int BillCount, decimal OpenBills, decimal StoredBalance,
    IReadOnlyList<SupplierPayableBill> Bills)
{
    /// <summary>المورد مالوش أي فاتورة مسجّلة — رقمه جه من الرصيد المخزّن (رصيد افتتاحي).</summary>
    public bool FromStoredBalance => BillCount == 0;

    /// <summary>القاعدة: الفواتير المفتوحة، وبالرصيد المخزّن بس لو المورد مالوش فواتير خالص.</summary>
    public decimal Total => BillCount > 0 ? OpenBills : Math.Max(0m, StoredBalance);
}

/// <summary>
/// القاعدة المكتوبة مرة واحدة: المستحق = فواتير المورد المفتوحة (الإجمالي − المدفوع لكل فاتورة،
/// بحد أدنى صفر). وبيرجع لرصيد المورد المخزّن **بس** لو المورد مالوش فواتير مسجّلة خالص — مش لما
/// مجموع الفواتير يطلع صفر. قبل كده شاشة المشتريات كانت بتجمع أرصدة الموردين، ولوحة المالك كانت
/// بتجمع الفواتير، وتقرير الأعمار كان بيحسب بقاعدة تالتة — تلات أرقام لنفس الاسم.
/// </summary>
public static class SupplierPayablesLedger
{
    /// <summary>سطر لكل مورد عنده فواتير أو رصيد — الأساس اللي كل الشاشات بتجمّع منه.</summary>
    public static async Task<IReadOnlyList<SupplierPayableLine>> LinesAsync(IAppDbContext db,
        CancellationToken cancellationToken = default)
    {
        var suppliers = await db.Suppliers.AsNoTracking().Where(s => !s.IsDeleted)
            .Select(s => new { s.Id, s.Balance, s.PaymentTermsDays })
            .ToListAsync(cancellationToken);
        if (suppliers.Count == 0) return Array.Empty<SupplierPayableLine>();

        var bills = await db.SupplierBills.AsNoTracking()
            .Where(b => b.Status != "cancelled")
            .Select(b => new { b.SupplierId, b.BillDate, b.DueDate, b.Total, b.PaidAmount, b.FxRate })
            .ToListAsync(cancellationToken);

        var bySupplier = bills.GroupBy(b => b.SupplierId).ToDictionary(g => g.Key, g => g.ToList());
        var lines = new List<SupplierPayableLine>(suppliers.Count);
        foreach (var supplier in suppliers)
        {
            var own = bySupplier.TryGetValue(supplier.Id, out var found) ? found : null;
            var billCount = own?.Count ?? 0;

            var documents = billCount == 0
                ? new List<SupplierPayableBill>()
                : own!.Select(b => new SupplierPayableBill(
                        b.DueDate ?? b.BillDate.AddDays(supplier.PaymentTermsDays),
                        // المتبقي بالعملة الأساسية: فاتورة مورد بعملة أجنبية كانت بتتحسب بعملتها،
                        // فكل الشاشات اللي بتجمّع من هنا (المشتريات، لوحة المالك، الأعمار) بتخلط عملات.
                        RoundingPolicy.Money(AllamErp.Domain.Calculators.MoneySums.ToBase(
                            b.Total - b.PaidAmount, b.FxRate))))
                    .Where(b => b.Remaining > 0m)
                    .ToList();

            if (billCount == 0 && supplier.Balance == 0m) continue;

            lines.Add(new SupplierPayableLine(supplier.Id, billCount,
                RoundingPolicy.Money(documents.Sum(b => b.Remaining)), RoundingPolicy.Money(supplier.Balance),
                documents));
        }

        return lines;
    }

    /// <summary>إجمالي المستحق للموردين — مجموع نفس السطور اللي الشاشات بتعرضها.</summary>
    public static async Task<SupplierPayables> ComputeAsync(IAppDbContext db,
        CancellationToken cancellationToken = default)
    {
        var lines = await LinesAsync(db, cancellationToken);
        return new SupplierPayables(
            RoundingPolicy.Money(lines.Sum(l => l.Total)),
            RoundingPolicy.Money(lines.Sum(l => l.OpenBills)),
            RoundingPolicy.Money(lines.Sum(l => l.FromStoredBalance ? Math.Max(0m, l.StoredBalance) : 0m)),
            lines.Count(l => l.BillCount > 0));
    }
}
