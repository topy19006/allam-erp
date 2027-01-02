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
    private readonly InventoryService _inventory;

    public DemoDataService(IAppDbContext db, IClock clock, InventoryService inventory)
    {
        _db = db;
        _clock = clock;
        _inventory = inventory;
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
        if (warehouses.Count > 0)
        {
            // الكميات زي ما هي (نفس تسلسل الـrandom) — بس بتمر على المسار الحقيقي:
            // أمر شراء لكل مخزن واستلام عليه، فالمسار بيعمل الرصيد والحركة والقيد ورصيد
            // المورد. قبل كده كان الرصيد بيتكتب بإيد + قيد افتتاحي مصطنع، فأي شاشة بتقرا
            // حركة أو تكلفة كانت تشوف صفر أو ما تلاقيش حاجة.
            var qtys = new Dictionary<int, int>(items.Count);
            foreach (var item in items) qtys[item.Id] = random.Next(50, 900);

            var orderDate = today.AddDays(-45);
            var receiptDate = today.AddDays(-30);
            var supplierId = suppliers[0].Id;
            foreach (var group in items.GroupBy(i => warehouses[i.Id % warehouses.Count]))
            {
                var orderLines = group
                    .Select(i => (ItemId: i.Id, Qty: (decimal)qtys[i.Id], UnitPrice: i.AvgCost, VatRatePct: 14m))
                    .ToList();
                var po = await _inventory.CreatePurchaseOrderAsync(supplierId, orderDate, receiptDate, null, null,
                    "sent", orderLines, cancellationToken);
                if (po.IsFailure)
                    return Result.Failure<DemoSeedResult>(po.Error);

                var poLines = await _db.PurchaseOrderLines.AsNoTracking()
                    .Where(l => l.PoId == po.Value.Id).ToListAsync(cancellationToken);
                var receiptLines = poLines
                    .Select(l => new PoReceiptLineRequest(l.Id, l.Qty, l.Qty, 0m, l.UnitPrice, null, null, null))
                    .ToList();
                var receipt = await _inventory.ReceiveAgainstPoAsync(po.Value.Id, group.Key, receiptDate, 0m,
                    receiptLines, cancellationToken);
                if (receipt.IsFailure)
                    return Result.Failure<DemoSeedResult>(receipt.Error);

                stockRows += group.Count();
            }
        }

        // عمال: سجلات الإنتاج بتحتاج عامل — التقييم والمسير بيقروا منه. قبل كده مكانش فيه
        // عمال، فأي سجل إنتاج كان هيبقى بلا صاحب والتقييم يقول «٧٩٫٠» للكل.
        var employees = new List<Employee>();
        if (!await _db.Employees.AnyAsync(cancellationToken))
        {
            for (var i = 1; i <= 8; i++)
            {
                employees.Add(new Employee
                {
                    Code = $"EMP-{i:000}",
                    FullName = $"عامل تدريب {i}",
                    Department = "sewing",
                    JobTitle = "مشغل",
                    PayType = "piece",
                    BaseSalaryOrRate = 2.5m,
                    HireDate = today.AddMonths(-6 - i),
                    Status = "active",
                    BadgeCode = $"BDG-{i:000}"
                });
            }

            _db.Employees.AddRange(employees);
            await _db.SaveChangesAsync(cancellationToken);
        }
        else
        {
            employees = await _db.Employees.AsNoTracking().OrderBy(e => e.Id).Take(8)
                .ToListAsync(cancellationToken);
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
                    // الكمية بتتحسب من سجلات الإنتاج تحت، مش بتتكتب هنا.
                    QtyCompleted = 0
                });
            }

            _db.ProductionOrders.Add(order);
            // حفظ عشان السجلات تحتاج رقم الأمر.
            await _db.SaveChangesAsync(cancellationToken);

            // سجلات إنتاج حقيقية: هي مصدر QtyCompleted (ProductionService.cs:186) وأجور التشغيل
            // (RollUpLabourCostAsync). قبل كده كان السيدر بيكتب QtyCompleted وActualCost بأرقام
            // من عنده، فصفحة الأمر تقول «متبقي ٤٠٠» وشاشة التسجيل اليومي تقول «متبقي ٠».
            var labourTotal = 0m;
            var completedQty = 0;
            if (order.Status is "delivered" or "in_progress" && employees.Count > 0)
            {
                const decimal pieceRate = 2.5m;
                foreach (var progress in order.StageProgress)
                {
                    var doneQty = order.Status == "delivered" ? qty : (int)Math.Round(qty * 0.4);
                    if (doneQty <= 0) continue;

                    var wage = Math.Round(doneQty * pieceRate, 2);
                    _db.ProductionLogs.Add(new ProductionLog
                    {
                        ProductionOrderId = order.Id,
                        StageId = progress.StageId,
                        EmployeeId = employees[(i + progress.StageId) % employees.Count].Id,
                        WorkDate = order.OrderDate,
                        QtyGood = doneQty,
                        PieceRate = pieceRate,
                        Wage = wage,
                        CreatedAt = _clock.UtcNow
                    });

                    progress.QtyCompleted = doneQty;
                    if (progress.QtyCompleted >= order.Qty) progress.Status = "completed";
                    labourTotal += wage;
                    completedQty += doneQty;
                }
            }

            // التكلفة من بنودها: خامات + أجور التشغيل من السجلات، والمجاميع بتتجمّع من البنود —
            // نفس اللي بيحصل في ProductionService.cs:240.
            var materialEstimated = Math.Round(estimated * 0.8m, 2);
            var materialActual = Math.Round(materialEstimated * (0.95m + (decimal)random.NextDouble() * 0.1m), 2);
            order.CostLines.Add(new OrderCostLine
            {
                Category = "material", Description = "خامات", Qty = qty,
                Estimated = materialEstimated, Actual = materialActual
            });
            if (labourTotal > 0m)
            {
                order.CostLines.Add(new OrderCostLine
                {
                    Category = "labour", Description = "أجور التشغيل من سجلات الإنتاج", Qty = completedQty,
                    Estimated = labourTotal, Actual = labourTotal
                });
            }

            order.EstimatedCost = order.CostLines.Sum(c => c.Estimated);
            order.ActualCost = order.CostLines.Sum(c => c.Actual);
            order.Profit = (order.SalePrice - order.ActualCost) * order.Qty;
            order.MarginPct = order.SalePrice == 0 ? 0 : Math.Round(order.Profit / (order.SalePrice * order.Qty) * 100, 2);
            order.Variance = order.ActualCost - order.EstimatedCost;
            order.VariancePct = order.EstimatedCost == 0 ? 0 : Math.Round(order.Variance / order.EstimatedCost * 100, 2);

            await _db.SaveChangesAsync(cancellationToken);
            orderCount++;
        }

        await _db.SaveChangesAsync(cancellationToken);

        return Result.Success(new DemoSeedResult(customers.Count, suppliers.Count, items.Count, orderCount, stockRows, false));
    }
}
