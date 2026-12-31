using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;

namespace AllamErp.PurchasesBench;

public sealed record BenchProfile(string Name, int Suppliers, int Items, int Orders, int Lines, int Receipts,
    int Bills, int Returns)
{
    public static BenchProfile Of(string name) => name switch
    {
        "small" => new BenchProfile("small", 500, 300, 1000, 8_000, 400, 2_500, 500),
        "med" => new BenchProfile("med", 5_000, 1_500, 15_000, 125_000, 5_000, 37_000, 7_500),
        "large" => new BenchProfile("large", 20_000, 5_000, 60_000, 500_000, 20_000, 150_000, 30_000),
        _ => throw new ArgumentException($"unknown profile {name}")
    };
}

/// <summary>
/// بيانات المشتريات بحجم الإنتاج: موردين وأصناف وأوامر شراء بسطورها، واستلامات،
/// وفواتير موردين مربوطة بأوامر، ومرتجعات. الأرقام كلها مربوطة ببعضها (فاتورة على أمر،
/// استلام على أمر) عشان المطابقة الثلاثية وكشف الحساب يشتغلوا على بيانات حقيقية.
/// </summary>
public sealed class PurchasesSeeder
{
    private readonly SqlSeeder _sql;
    private readonly BenchProfile _profile;

    public PurchasesSeeder(SqlSeeder sql, BenchProfile profile)
    {
        _sql = sql;
        _profile = profile;
    }

    // الموردين والأصناف بيبدأوا من 1001 عشان مايتلخبطوش مع اللي DbSeeder بيدخله.
    private const int Offset = 1_000;
    public int SupplierId(int i) => Offset + i;
    public int ItemId(int i) => Offset + i;

    public void Seed()
    {
        SeedSuppliers();
        SeedItems();
        SeedStockBalances();
        SeedOrders();
        SeedReceipts();
        SeedBills();
        SeedReturns();
        SeedSupplierItemLastPrices();
    }

    private static DateOnly Day(int i, int spanDays) =>
        new DateOnly(2024, 1, 1).AddDays((int)((uint)Mix(i, 7) % (uint)spanDays));

    private static decimal Money(int seed, int salt, decimal max) =>
        Math.Round((decimal)(Mix(seed, salt) % 100000) / 100000m * max, 2);

    private static uint Mix(int seed, int salt)
    {
        unchecked
        {
            var value = (uint)(seed * 2654435761u + salt * 40503u + 17u);
            value ^= value >> 13;
            value *= 2246822519u;
            value ^= value >> 16;
            return value;
        }
    }

    private void SeedSuppliers()
    {
        _sql.Insert("Suppliers", _profile.Suppliers, i => new Dictionary<string, object?>
        {
            ["Id"] = SupplierId(i),
            ["Code"] = $"SUP-{i:D5}",
            ["Name"] = i % 2 == 0 ? "مورد أقمشة " + i : "Supplier Textile " + i,
            ["Phone"] = $"011{Mix(i, 2) % 100000000:D8}",
            ["Address"] = "القاهرة",
            ["Balance"] = 0m,
            ["PaymentTermsDays"] = 30,
            ["WhtRatePct"] = 0m,
            ["WhtApplicable"] = false,
            ["IsActive"] = true,
            ["IsDeleted"] = false,
            ["Category"] = "fabric",
            ["CreatedAt"] = new DateTime(2024, 1, 1)
        });
    }

    private void SeedItems()
    {
        _sql.Insert("Items", _profile.Items, i => new Dictionary<string, object?>
        {
            ["Id"] = ItemId(i),
            ["Sku"] = $"FAB-{i:D5}",
            ["Name"] = "خامة " + i,
            ["NameEn"] = "Fabric " + i,
            ["BaseUnit"] = "متر",
            ["SalePrice"] = Math.Round(50m + Mix(i, 3) % 5000, 2),
            ["AvgCost"] = Math.Round(20m + Mix(i, 4) % 2000, 2),
            ["MinQty"] = 10m,
            ["IsActive"] = true,
            ["IsDeleted"] = false,
            ["MaterialKind"] = i % 4 == 0 ? "ink" : "fabric",
            ["CreatedAt"] = new DateTime(2024, 1, 1)
        });
    }

    /// <summary>رصيد مخزون لكل صنف (في مخزن ١) — عشان تقرير خامات الطباعة يتقاس على بيانات حقيقية الحجم.</summary>
    private void SeedStockBalances()
    {
        _sql.Insert("StockBalances", _profile.Items, i => new Dictionary<string, object?>
        {
            ["Id"] = Offset + i,
            ["ItemId"] = ItemId(i),
            ["WarehouseId"] = 1,
            ["Qty"] = (decimal)(Mix(i, 7) % 900),
            ["AvgCost"] = Math.Round(20m + Mix(i, 4) % 2000, 2),
            ["UpdatedAt"] = new DateTime(2025, 6, 1),
            ["RowVersion"] = new byte[8]
        });
    }

    /// <summary>ملخص «آخر سعر» من السطور المولّدة — نفس الـSQL اللي بيستخدم في ترقية القواعد القديمة.</summary>
    private void SeedSupplierItemLastPrices()
    {
        _sql.Exec(@"
INSERT INTO SupplierItemLastPrices (SupplierId, ItemId, LastPrice, LastDate, LastPoLineId, UpdatedAt)
SELECT po.SupplierId, l.ItemId, l.UnitPrice, po.OrderDate, l.Id, '2026-01-01'
FROM PurchaseOrderLines l
JOIN PurchaseOrders po ON po.Id = l.PoId
WHERE po.IsDeleted = 0 AND po.Status <> 'cancelled'
  AND l.Id = (SELECT MAX(l2.Id) FROM PurchaseOrderLines l2
              JOIN PurchaseOrders po2 ON po2.Id = l2.PoId
              WHERE l2.ItemId = l.ItemId AND po2.SupplierId = po.SupplierId
                AND po2.IsDeleted = 0 AND po2.Status <> 'cancelled')");
    }

    private void SeedOrders()
    {
        var suppliers = _profile.Suppliers;
        var linesPerOrder = Math.Max(1, _profile.Lines / _profile.Orders);

        // الترويسة بتتحسب من السطور (زي ما البرنامج بيعمل)، ما عدا ١٪ من الأوامر
        // بنكسرها عن قصد عشان أداة فحص التكامل يبقى عندها حالات تكتشفها.
        var linesPerOrderForHeader = linesPerOrder;
        decimal OrderSubtotal(int order)
        {
            var first = (order - 1) * linesPerOrderForHeader + 1;
            var total = 0m;
            for (var line = first; line < first + linesPerOrderForHeader; line++)
            {
                var qty = (decimal)(1 + Mix(line, 42) % 1000);
                var price = Math.Round(5m + Mix(line, 43) % 400, 2);
                total += Math.Round(qty * price, 2);
            }

            return Math.Round(total, 2);
        }

        _sql.Insert("PurchaseOrders", _profile.Orders, i =>
        {
            var subtotal = OrderSubtotal(i);
            var vat = Math.Round(subtotal * 0.14m, 2);
            var broken = i % 100 == 7;   // ١٪ ترويسة مكسورة عن قصد
            var status = i % 5 == 0 ? "received" : i % 3 == 0 ? "partially_received" : "open";
            return new Dictionary<string, object?>
            {
                ["Id"] = Offset + i,
                ["PoNumber"] = $"PUR-{i:D6}",
                ["SupplierId"] = SupplierId(1 + i % suppliers),
                ["OrderDate"] = Day(i, 700),
                ["ExpectedDate"] = Day(i, 700).AddDays(14),
                ["Status"] = status,
                ["Subtotal"] = broken ? subtotal - 100m : subtotal,
                ["VatAmount"] = vat,
                ["Total"] = broken ? subtotal - 100m + vat : subtotal + vat,
                ["IsDeleted"] = false,
                ["CreatedAt"] = new DateTime(2024, 1, 1)
            };
        });

        var lines = _profile.Orders * linesPerOrder;
        _sql.Insert("PurchaseOrderLines", lines, i =>
        {
            var order = 1 + (i - 1) / linesPerOrder;
            var qty = (decimal)(1 + Mix(i, 42) % 1000);
            var price = Math.Round(5m + Mix(i, 43) % 400, 2);
            var received = order % 5 == 0 ? qty : order % 3 == 0 ? Math.Round(qty / 2m, 2) : 0m;
            return new Dictionary<string, object?>
            {
                ["Id"] = Offset + i,
                ["PoId"] = Offset + order,
                ["ItemId"] = ItemId(1 + i % _profile.Items),
                ["Qty"] = qty,
                ["ReceivedQty"] = received,
                ["UnitPrice"] = price,
                ["VatRatePct"] = 14m
            };
        });
    }

    private void SeedReceipts()
    {
        var orders = _profile.Orders;
        var perReceipt = Math.Max(1, _profile.Receipts > 0 ? 3 : 1);
        _sql.Insert("GoodsReceipts", _profile.Receipts, i => new Dictionary<string, object?>
        {
            ["Id"] = Offset + i,
            ["ReceiptNumber"] = $"GRN-{i:D6}",
            ["PoId"] = Offset + (1 + i % orders),
            ["SupplierId"] = SupplierId(1 + i % _profile.Suppliers),
            ["ReceiptDate"] = Day(i, 700),
            ["LandedCostTotal"] = Money(i, 51, 2_000m),
            ["Status"] = "posted",
            ["CreatedAt"] = new DateTime(2024, 1, 1)
        });

        _sql.Insert("GoodsReceiptLines", _profile.Receipts * perReceipt, i =>
        {
            var receipt = 1 + (i - 1) / perReceipt;
            var qty = (decimal)(1 + Mix(i, 52) % 500);
            return new Dictionary<string, object?>
            {
                ["Id"] = Offset + i,
                ["ReceiptId"] = Offset + receipt,
                ["ItemId"] = ItemId(1 + i % _profile.Items),
                ["ReceivedQty"] = qty,
                ["AcceptedQty"] = qty,
                ["RejectedQty"] = 0m,
                ["UnitPrice"] = Math.Round(5m + Mix(i, 53) % 400, 2),
                ["AllocatedLandedCost"] = 0m
            };
        });
    }

    private void SeedBills()
    {
        var orders = _profile.Orders;
        _sql.Insert("SupplierBills", _profile.Bills, i =>
        {
            var subtotal = Money(i, 61, 300_000m);
            var vat = Math.Round(subtotal * 0.14m, 2);
            return new Dictionary<string, object?>
            {
                ["Id"] = Offset + i,
                ["BillNumber"] = $"BILL-{i:D6}",
                ["SupplierId"] = SupplierId(1 + i % _profile.Suppliers),
                ["BillDate"] = Day(i, 700),
                ["DueDate"] = Day(i, 700).AddDays(30),
                ["Subtotal"] = subtotal,
                ["VatAmount"] = vat,
                ["Total"] = subtotal + vat,
                ["BaseTotal"] = subtotal + vat,
                ["PaidAmount"] = i % 4 == 0 ? Math.Round(subtotal * 0.5m, 2) : 0m,
                ["Status"] = i % 4 == 0 ? "paid" : "open",
                ["CreatedAt"] = new DateTime(2024, 1, 1)
            };
        });

        _sql.Insert("SupplierBillMatches", _profile.Bills, i =>
        {
            var receivedValue = Money(i, 62, 100_000m);
            var invoiceValue = Money(i, 63, 100_000m);
            return new Dictionary<string, object?>
        {
            ["Id"] = Offset + i,
            ["BillId"] = Offset + i,
            ["PoId"] = Offset + (1 + i % orders),
            ["OrderedQty"] = 100m,
            ["ReceivedQty"] = 100m,
            ["InvoicedQty"] = 100m,
            ["ReceivedValue"] = receivedValue,
            ["InvoiceValue"] = invoiceValue,
            ["QtyVariance"] = 0m,
            ["PriceVariance"] = invoiceValue - receivedValue,
            ["Status"] = "matched",
            ["CreatedAt"] = new DateTime(2024, 1, 1)
        };
        });
    }

    private void SeedReturns()
    {
        _sql.Insert("SupplierReturns", _profile.Returns, i =>
        {
            var qty = (decimal)(1 + Mix(i, 71) % 100);
            return new Dictionary<string, object?>
            {
                ["Id"] = Offset + i,
                ["ReturnNumber"] = $"SRET-{i:D6}",
                ["ReceiptId"] = Offset + (1 + i % Math.Max(1, _profile.Receipts)),
                ["SupplierId"] = SupplierId(1 + i % _profile.Suppliers),
                ["ItemId"] = ItemId(1 + i % _profile.Items),
                ["Qty"] = qty,
                ["UnitCost"] = Math.Round(10m + Mix(i, 72) % 200, 2),
                ["Reason"] = "عيب خامة",
                ["ReturnDate"] = Day(i, 700)
            };
        });
    }
}

public sealed record MeasureRow(string Operation, string Path, long Ms, bool Ok, string? Note, int Rows);

public sealed record CheckRow(string Check, bool Pass, string Expected, string Actual);

public sealed class FakeUser : ICurrentUser
{
    public int? UserId => 7;
    public string? UserName => "bench";
    public string? FullName => "قياس";
    public string? RoleName => "مدير";
    public bool CanViewCost => true;
    public bool HasPermission(string moduleKey, PermissionAction action) => true;
    public void SignIn(SessionUser user) { }
    public void SignOut() { }
}

public sealed class BenchClock : IClock
{
    public DateTime UtcNow { get; set; } = new(2026, 12, 30, 9, 0, 0, DateTimeKind.Utc);
    public DateOnly Today => new(2026, 12, 30);
}

public sealed class RecordingAudit : IAuditWriter
{
    public Task WriteAsync(string action, string entityName, string? entityId, string? oldValueJson = null,
        string? newValueJson = null, string? reason = null, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    public void Stage(string action, string entityName, string? entityId, string? oldValueJson = null,
        string? newValueJson = null, string? reason = null)
    {
    }
}
