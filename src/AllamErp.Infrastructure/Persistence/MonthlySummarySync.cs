using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace AllamErp.Infrastructure.Persistence;

/// <summary>
/// تحديث الملخصات الشهرية مع كل حركة مخزون أو فاتورة، من غير ما كل خدمة تفتكر تحدّثها.
/// الطريقة: بنقرا التغييرات من الـChangeTracker نفسه (مش من القاعدة) وبنحوّلها لزيادات
/// (+ للجديد، − للمسح، والفرق للتعديل)، وبعدين بنضيف/بنعدّل صفوف الملخص في نفس الحفظ —
/// فالحفظ والملخص بيقفلوا مع بعض: لو الحفظ فشل مفيش ملخص نصّه اتحدّث.
///
/// مفيش استعلام لكل حركة: استعلام واحد بيرجع صفوف الملخص المتأثرة بس (مفاتيح مفهرسة).
/// الملخص بيتحدّث مرة واحدة لكل حفظ — الحفظ التاني بيلاقي الحركات Unchanged فمفيش تطبيق تاني.
/// </summary>
public partial class AppDbContext
{
    private static readonly string[] IncomingTypes = { "in" };

    /// <summary>بيتنفّذ جوه SaveChanges قبل الحفظ الفعلي.</summary>
    private void SyncMonthlySummaries()
    {
        SyncStockFlow();
        SyncCustomerBalances();
    }

    private void SyncStockFlow()
    {
        var deltas = new Dictionary<(string Month, int ItemId, int WarehouseId), FlowDelta>();

        foreach (var entry in ChangeTracker.Entries<StockMovement>())
        {
            if (entry.State == EntityState.Unchanged || entry.State == EntityState.Detached) continue;

            if (entry.State == EntityState.Modified)
            {
                AddFlow(deltas, entry.OriginalValues, -1m);
                AddFlow(deltas, entry.CurrentValues, 1m);
                continue;
            }

            AddFlow(deltas, entry.CurrentValues, entry.State == EntityState.Added ? 1m : -1m);
        }

        if (deltas.Count == 0) return;

        var months = deltas.Keys.Select(key => key.Month).Distinct().ToList();
        var itemIds = deltas.Keys.Select(key => key.ItemId).Distinct().ToList();
        var warehouseIds = deltas.Keys.Select(key => key.WarehouseId).Distinct().ToList();

        var existing = MonthlyItemFlowSummaries
            .Where(row => months.Contains(row.Month) && itemIds.Contains(row.ItemId) &&
                          warehouseIds.Contains(row.WarehouseId))
            .ToDictionary(row => (row.Month, row.ItemId, row.WarehouseId));

        var now = DateTime.UtcNow;
        foreach (var (key, delta) in deltas)
        {
            if (!existing.TryGetValue(key, out var row))
            {
                row = new MonthlyItemFlowSummary
                {
                    Month = key.Month, ItemId = key.ItemId, WarehouseId = key.WarehouseId
                };
                MonthlyItemFlowSummaries.Add(row);
                existing[key] = row;
            }

            row.PurchasedQty += delta.PurchasedQty;
            row.PurchasedValue += delta.PurchasedValue;
            row.ConsumedQty += delta.ConsumedQty;
            row.ConsumedValue += delta.ConsumedValue;
            row.UpdatedAt = now;
        }
    }

    private void SyncCustomerBalances()
    {
        var deltas = new Dictionary<(string Month, int CustomerId), BalanceDelta>();

        foreach (var entry in ChangeTracker.Entries<Invoice>())
        {
            if (entry.State == EntityState.Unchanged || entry.State == EntityState.Detached) continue;

            if (entry.State == EntityState.Modified)
            {
                AddBalance(deltas, entry.OriginalValues, -1m);
                AddBalance(deltas, entry.CurrentValues, 1m);
                continue;
            }

            AddBalance(deltas, entry.CurrentValues, entry.State == EntityState.Added ? 1m : -1m);
        }

        // التحصيل بيتسجل في سندات القبض مش في PaidAmount، فالسند هو اللي بيحرّك «المحصّل»
        // عشان كشف الحساب والملخص يقولوا نفس الرقم.
        foreach (var entry in ChangeTracker.Entries<Voucher>())
        {
            if (entry.State == EntityState.Unchanged || entry.State == EntityState.Detached) continue;

            if (entry.State == EntityState.Modified)
            {
                AddReceipt(deltas, entry.OriginalValues, -1m);
                AddReceipt(deltas, entry.CurrentValues, 1m);
                continue;
            }

            AddReceipt(deltas, entry.CurrentValues, entry.State == EntityState.Added ? 1m : -1m);
        }

        foreach (var entry in ChangeTracker.Entries<CreditNote>())
        {
            if (entry.State == EntityState.Unchanged || entry.State == EntityState.Detached) continue;

            if (entry.State == EntityState.Modified)
            {
                AddCredit(deltas, entry.OriginalValues, -1m);
                AddCredit(deltas, entry.CurrentValues, 1m);
                continue;
            }

            AddCredit(deltas, entry.CurrentValues, entry.State == EntityState.Added ? 1m : -1m);
        }

        if (deltas.Count == 0) return;

        var months = deltas.Keys.Select(key => key.Month).Distinct().ToList();
        var customerIds = deltas.Keys.Select(key => key.CustomerId).Distinct().ToList();

        var existing = MonthlyCustomerBalanceSummaries
            .Where(row => months.Contains(row.Month) && customerIds.Contains(row.CustomerId))
            .ToDictionary(row => (row.Month, row.CustomerId));

        var now = DateTime.UtcNow;
        foreach (var (key, delta) in deltas)
        {
            if (!existing.TryGetValue(key, out var row))
            {
                row = new MonthlyCustomerBalanceSummary { Month = key.Month, CustomerId = key.CustomerId };
                MonthlyCustomerBalanceSummaries.Add(row);
                existing[key] = row;
            }

            row.Invoiced += delta.Invoiced;
            row.Collected += delta.Collected;
            row.Credited += delta.Credited;
            row.Documents += delta.Documents;
            row.Remaining = row.Invoiced - row.Collected - row.Credited;
            row.UpdatedAt = now;
        }
    }

    private static void AddFlow(Dictionary<(string, int, int), FlowDelta> deltas,
        PropertyValues values, decimal sign)
    {
        if (values[nameof(StockMovement.CreatedAt)] is not DateTime createdAt) return;

        var itemId = values[nameof(StockMovement.ItemId)] is int item ? item : 0;
        var warehouseId = values[nameof(StockMovement.WarehouseId)] is int warehouse ? warehouse : 0;
        if (itemId <= 0 || warehouseId <= 0) return;

        var month = createdAt.ToString("yyyy-MM");
        var key = (month, itemId, warehouseId);
        if (!deltas.TryGetValue(key, out var delta))
        {
            delta = new FlowDelta();
            deltas[key] = delta;
        }

        var type = values[nameof(StockMovement.MovementType)] as string ?? "in";
        var qty = Math.Abs(values[nameof(StockMovement.Qty)] is decimal rawQty ? rawQty : 0m) * sign;
        var cost = (values[nameof(StockMovement.TotalCost)] is decimal rawCost ? rawCost : 0m) * sign;

        if (IncomingTypes.Contains(type))
        {
            delta.PurchasedQty += qty;
            delta.PurchasedValue += cost;
        }
        else
        {
            delta.ConsumedQty += qty;
            delta.ConsumedValue += cost;
        }
    }

    private static void AddBalance(Dictionary<(string, int), BalanceDelta> deltas,
        PropertyValues values, decimal sign)
    {
        if (values[nameof(Invoice.InvoiceDate)] is not DateOnly invoiceDate) return;
        var customerId = values[nameof(Invoice.CustomerId)] is int customer ? customer : 0;
        if (customerId <= 0) return;

        var total = values[nameof(Invoice.BaseTotal)] is decimal baseTotal ? baseTotal : 0m;
        if (total == 0m) total = values[nameof(Invoice.Total)] is decimal rawTotal ? rawTotal : 0m;

        var delta = Delta(deltas, invoiceDate, customerId);
        delta.Invoiced += total * sign;
        delta.Documents += sign > 0 ? 1 : -1;
    }

    private static void AddReceipt(Dictionary<(string, int), BalanceDelta> deltas,
        PropertyValues values, decimal sign)
    {
        if (values[nameof(Voucher.VoucherType)] as string != "receipt") return;
        if (values[nameof(Voucher.PartyType)] as string != "customer") return;
        if (values[nameof(Voucher.Status)] as string == "cancelled") return;

        if (values[nameof(Voucher.VoucherDate)] is not DateOnly date) return;
        var partyId = values[nameof(Voucher.PartyId)] is int party ? party : 0;
        if (partyId <= 0) return;

        var amount = values[nameof(Voucher.BaseAmount)] is decimal baseAmount && baseAmount != 0m
            ? baseAmount
            : values[nameof(Voucher.Amount)] is decimal raw ? raw : 0m;

        Delta(deltas, date, partyId).Collected += amount * sign;
    }

    private static void AddCredit(Dictionary<(string, int), BalanceDelta> deltas,
        PropertyValues values, decimal sign)
    {
        if (values[nameof(CreditNote.IssueDate)] is not DateOnly issueDate) return;
        var customerId = values[nameof(CreditNote.CustomerId)] is int customer ? customer : 0;
        if (customerId <= 0) return;

        Delta(deltas, issueDate, customerId).Credited +=
            (values[nameof(CreditNote.Total)] is decimal total ? total : 0m) * sign;
    }

    private static BalanceDelta Delta(Dictionary<(string, int), BalanceDelta> deltas, DateOnly date, int customerId)
    {
        var key = (date.ToString("yyyy-MM"), customerId);
        if (!deltas.TryGetValue(key, out var delta))
        {
            delta = new BalanceDelta();
            deltas[key] = delta;
        }

        return delta;
    }

    private sealed class FlowDelta
    {
        public decimal PurchasedQty;
        public decimal PurchasedValue;
        public decimal ConsumedQty;
        public decimal ConsumedValue;
    }

    private sealed class BalanceDelta
    {
        public decimal Invoiced;
        public decimal Collected;
        public decimal Credited;
        public int Documents;
    }
}
