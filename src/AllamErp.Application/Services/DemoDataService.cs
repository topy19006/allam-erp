using AllamErp.Application.Abstractions;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>نتيجة توليد بيانات التدريب (بند ١٧٤).</summary>
public sealed record DemoSeedResult(int Customers, int Suppliers, int Items, int ProductionOrders, int StockRows, bool Skipped)
{
    public string Summary => Skipped
        ? "القاعدة فيها بيانات بالفعل — مفيش حاجة اتضافت"
        : $"اتعمل {Customers} عميل · {Suppliers} مورد · {Items} صنف · {ProductionOrders} أمر تشغيل · {StockRows} رصيد مخزن";
}

/// <summary>
/// بيانات تدريب واقعية: ٥٠ عميل، ٢٠ مورد، ٢٠٠ صنف، ٣٠٠ أمر تشغيل وأرصدة مخزون —
/// عشان أي تدريب أو تجربة ميزة تبقى على قاعدة تجريبية مش على بيانات الشغل (بند ١٧٤ و٢٠٠).
/// </summary>
public sealed class DemoDataService
{
    private static readonly string[] CustomerNames =
    {
        "مصنع النيل للملابس", "شركة الدلتا للتجارة", "معرض الشرق", "مؤسسة الأمل", "بيت التصميم",
        "مصنع الحرية", "شركة الرياض للملابس الجاهزة", "معرض النخبة", "مؤسسة الصفا", "شركة الوفاء"
    };

    private static readonly string[] ItemNames =
    {
        "قماش قطن ١٨٠ جرام", "قماش بوليستر", "حبر سلك سكرين أبيض", "حبر سلك سكرين أسود", "إيمولشن حساس",
        "فيلم شفاف A4", "شبلونة ٦٠×٨٠", "خيط خياطة", "سحاب معدني", "زرار بلاستيك", "تيشيرت خام", "تيشيرت مطبوع"
    };

    private readonly IAppDbContext _db;
    private readonly IClock _clock;
    private readonly JournalPostingService _posting;

    public DemoDataService(IAppDbContext db, IClock clock, JournalPostingService posting)
    {
        _db = db;
        _clock = clock;
        _posting = posting;
    }

    public async Task<Result<DemoSeedResult>> SeedAsync(bool force = false, CancellationToken cancellationToken = default)
    {
        var existing = await _db.Customers.CountAsync(cancellationToken);
        if (existing > 0 && !force)
            return Result.Success(new DemoSeedResult(0, 0, 0, 0, 0, true));

        var random = new Random(20261223);
        var today = _clock.Today;
        var customers = new List<Customer>(50);
        var suppliers = new List<Supplier>(20);
        var items = new List<Item>(200);

        for (var i = 1; i <= 50; i++)
        {
            customers.Add(new Customer
            {
                Code = $"C{i:0000}",
                Name = $"{CustomerNames[(i - 1) % CustomerNames.Length]} {i}",
                Phone = $"010{random.Next(10000000, 99999999)}",
                Address = "بلبيس - الشرقية",
                Category = i % 3 == 0 ? "brand" : "factory",
                PaymentTermsDays = i % 4 == 0 ? 45 : 30,
                CreditLimit = 50000m + i * 2500m,
                Balance = 0m
            });
        }

        for (var i = 1; i <= 20; i++)
        {
            suppliers.Add(new Supplier
            {
                Code = $"S{i:0000}",
                Name = $"مورد خامات {i}",
                Phone = $"011{random.Next(10000000, 99999999)}",
                Address = "القاهرة",
                PaymentTermsDays = 30,
                LeadTimeDays = 3 + i % 7,
                Balance = 0m
            });
        }

        for (var i = 1; i <= 200; i++)
        {
            var cost = 10m + random.Next(0, 400);
            items.Add(new Item
            {
                Sku = $"ITM-{i:0000}",
                Name = $"{ItemNames[(i - 1) % ItemNames.Length]} {i}",
                BaseUnit = i % 5 == 0 ? "كجم" : "متر",
                SalePrice = Math.Round(cost * 1.35m, 2),
                MinQty = 10m + i % 40,
                AvgCost = cost,
                IsActive = true,
                CreatedAt = _clock.UtcNow
            });
        }

        _db.Customers.AddRange(customers);
        _db.Suppliers.AddRange(suppliers);
        _db.Items.AddRange(items);
        await _db.SaveChangesAsync(cancellationToken);

        var warehouses = await _db.Warehouses.AsNoTracking().Select(w => w.Id).ToListAsync(cancellationToken);
        var stockRows = 0;
        var stockValue = 0m;
        var stockQtyByItem = new Dictionary<int, decimal>();
        if (warehouses.Count > 0)
        {
            foreach (var item in items)
            {
                var warehouseId = warehouses[item.Id % warehouses.Count];
                var qty = random.Next(50, 900);
                stockQtyByItem[item.Id] = qty;
                _db.StockBalances.Add(new StockBalance
                {
                    ItemId = item.Id,
                    WarehouseId = warehouseId,
                    Qty = qty,
                    // متوسط تكلفة المخزن = متوسط الصنف. من غيرها سطر الرصيد كان بيبقى بتكلفة صفر،
                    // فالقيمة الدفترية في شاشة المخزون تطلع صفر بينما كارت الصنف يقول ٧٥٬٤٤٠.
                    AvgCost = item.AvgCost,
                    UpdatedAt = _clock.UtcNow
                });
                stockValue += qty * item.AvgCost;
                stockRows++;
            }

            await _db.SaveChangesAsync(cancellationToken);

            // الرصيد لازم يبقى له شراء حقيقي وراه: أمر شراء + استلام بنفس الكمية والتكلفة.
            // من غيرهم «آخر شراء» فاضي والقيمة الدفترية بلا سند — بيانات مستحيلة في أول دقيقة.
            var supplierId = suppliers[0].Id;
            var po = new PurchaseOrder
            {
                PoNumber = "PO-DEMO-1", SupplierId = supplierId,
                OrderDate = _clock.Today.AddDays(-45), ExpectedDate = _clock.Today.AddDays(-30),
                Status = "received", CreatedAt = _clock.UtcNow
            };
            _db.PurchaseOrders.Add(po);
            await _db.SaveChangesAsync(cancellationToken);

            var receipt = new GoodsReceipt
            {
                ReceiptNumber = "GR-DEMO-1", PoId = po.Id, SupplierId = supplierId,
                ReceiptDate = _clock.Today.AddDays(-30), Status = "posted", CreatedAt = _clock.UtcNow
            };
            _db.GoodsReceipts.Add(receipt);
            await _db.SaveChangesAsync(cancellationToken);

            foreach (var item in items)
            {
                var qty = stockQtyByItem.TryGetValue(item.Id, out var seeded) ? seeded : random.Next(50, 900);
                _db.PurchaseOrderLines.Add(new PurchaseOrderLine
                {
                    PoId = po.Id, ItemId = item.Id, Qty = qty, UnitPrice = item.AvgCost,
                    VatRatePct = 14m, ReceivedQty = qty, ExpectedDate = _clock.Today.AddDays(-30)
                });
                _db.GoodsReceiptLines.Add(new GoodsReceiptLine
                {
                    ReceiptId = receipt.Id, ItemId = item.Id, ReceivedQty = qty, AcceptedQty = qty,
                    RejectedQty = 0m, UnitPrice = item.AvgCost
                });
            }

            await _db.SaveChangesAsync(cancellationToken);

            // المخزون اللي اتزرع فوق لازم يبقى له قيد — وإلا الفواتير اللي بتصرف مخزون (تكلفة مبيعات)
            // بتخلّي حساب المخزون سالب في الميزانية. قيد افتتاحي: مخزون مدين / أرصدة افتتاحية دائن.
            if (stockValue > 0m)
            {
                var inventoryId = await _posting.ResolveAccountIdAsync(AccountKeys.Inventory, cancellationToken);
                var openingId = await _posting.ResolveAccountIdAsync(AccountKeys.OpeningBalanceEquity, cancellationToken);
                if (inventoryId is int inv && openingId is int opening)
                {
                    var openingStock = await _posting.PostAsync(new PostJournalRequest(_clock.Today,
                        new[]
                        {
                            new JournalLineRequest(inv, stockValue, 0m, null, "مخزون افتتاحي — بيانات تدريب"),
                            new JournalLineRequest(opening, 0m, stockValue, null, "مخزون افتتاحي — بيانات تدريب")
                        },
                        "system", "مخزون افتتاحي لبيانات التدريب", nameof(Item), null, "مخزون افتتاحي"),
                        cancellationToken);
                    if (openingStock.IsFailure)
                        return Result.Failure<DemoSeedResult>(openingStock.Error);
                }
            }
        }

        var stages = await _db.ProductionStages.AsNoTracking().OrderBy(s => s.SortOrder)
            .Select(s => s.Id).ToListAsync(cancellationToken);
        var orderCount = 0;

        for (var i = 1; i <= 300; i++)
        {
            var customer = customers[i % customers.Count];
            var qty = 50 + random.Next(0, 950);
            var salePrice = 40m + random.Next(0, 160);
            var estimated = Math.Round(salePrice * 0.72m, 2);
            var order = new ProductionOrder
            {
                OrderNumber = $"PO-DEMO-{i:0000}",
                CustomerId = customer.Id,
                Department = i % 4 == 0 ? "printing" : "sewing",
                ProductionMode = i % 3 == 0 ? "full" : "cmt",
                ProductName = $"تيشيرت مطبوع {i}",
                Status = i % 7 == 0 ? "delivered" : i % 5 == 0 ? "in_progress" : "new",
                OrderDate = today.AddDays(-random.Next(1, 120)),
                DueDate = today.AddDays(random.Next(-10, 40)),
                Qty = qty,
                SalePrice = salePrice,
                EstimatedCost = estimated,
                ActualCost = Math.Round(estimated * (0.9m + (decimal)random.NextDouble() * 0.3m), 2),
                TargetMarginPct = 20m,
                CreatedAt = _clock.UtcNow
            };

            order.Profit = (order.SalePrice - order.ActualCost) * order.Qty;
            order.MarginPct = order.SalePrice == 0 ? 0 : Math.Round(order.Profit / (order.SalePrice * order.Qty) * 100, 2);
            order.Variance = order.ActualCost - order.EstimatedCost;
            order.VariancePct = order.EstimatedCost == 0 ? 0 : Math.Round(order.Variance / order.EstimatedCost * 100, 2);

            foreach (var stageId in stages)
            {
                order.StageProgress.Add(new OrderStageProgress
                {
                    StageId = stageId,
                    Status = order.Status == "delivered" ? "done" : order.Status == "in_progress" ? "in_progress" : "pending",
                    QtyCompleted = order.Status == "delivered" ? qty : 0
                });
            }

            _db.ProductionOrders.Add(order);
            orderCount++;
        }

        await _db.SaveChangesAsync(cancellationToken);

        return Result.Success(new DemoSeedResult(customers.Count, suppliers.Count, items.Count, orderCount, stockRows, false));
    }
}
