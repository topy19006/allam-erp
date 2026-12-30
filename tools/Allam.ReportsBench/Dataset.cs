using AllamErp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.ReportsBench;

/// <summary>حجم بيانات القياس. factor بيضرب الأعداد الأساسية عشان نقيس صغير وكبير بنفس الكود.</summary>
public sealed record BenchProfile(string Name, int Factor)
{
    public static BenchProfile Of(string name) => name switch
    {
        "small" => new BenchProfile("small", 1),
        "med" => new BenchProfile("med", 20),
        "large" => new BenchProfile("large", 100),
        // رقم صريح = معامل الحجم (factor) — بيستخدم لما نطلب حجم معيّن، زي ١٠ آلاف فاتورة.
        _ when int.TryParse(name, out var factor) && factor > 0 => new BenchProfile(name, factor),
        _ => new BenchProfile("small", 1)
    };

    public int N(int baseCount) => Math.Max(1, baseCount * Factor);
}

/// <summary>
/// بيانات قياس واقعية: عملاء وموردين وأصناف بأسماء عربي وإنجليزي، فواتير على سنتين،
/// حركة مخزون كبيرة، إنتاج وهالك، قيود متوازنة، مشتريات، أجور، وأرقام بالمليار.
/// </summary>
public sealed class Dataset
{
    public const int ArabicOnly = 0;

    private static readonly string[] ArabicNames =
    {
        "مصنع النور للغزل", "شركة الأمل للتجارة", "مؤسسة الرواد", "مجموعة الدلتا", "بيت الأزياء الحديث",
        "ورشة السلام", "شركة القاهرة للنسيج", "متجر الحرية", "مصنع الإخلاص", "شركة النصر للتصدير"
    };

    private static readonly string[] LatinNames =
    {
        "Al Noor Textiles", "Delta Trading Co", "Modern Fashion House", "Nile Cotton", "Cairo Weaving",
        "El Salam Workshop", "Horizon Apparel", "Crescent Export", "Atlas Garments", "Blue Nile Mills"
    };

    private static readonly string[] ItemNames =
    {
        "تيشيرت قطن أبيض", "قميص بولو أسود", "هودي رمادي", "بنطلون جينز", "جاكيت شتوي",
        "شاشة سلك ٤٣", "حبر بلاستيسول أبيض", "فيلم شفاف", "مستحلب حساس", "خيط خياطة ٤٠"
    };

    private static readonly string[] StageNames = { "قص", "طباعة", "تجفيف", "خياطة", "كي", "تغليف" };

    private static readonly string[] WasteReasons = { "عيب طباعة", "اختلاف لون", "عيب قماش", "مقاس غلط", "تلف أثناء النقل" };

    private readonly AppDbContext _db;
    private readonly SqlSeeder _sql;
    private readonly BenchProfile _profile;

    public Dataset(AppDbContext db, SqlSeeder sql, BenchProfile profile)
    {
        _db = db;
        _sql = sql;
        _profile = profile;
        // الإدخال الخام لازم يعرف عدد منازل كل عمود decimal من الموديل نفسه.
        _scales = DecimalScales(db);
        _sql.Scales = _scales;
    }

    public int Customers { get; private set; }
    public int Suppliers { get; private set; }
    public int Items { get; private set; }
    public int Stages { get; private set; }
    public int Warehouses { get; private set; }
    public List<int> AccountIds { get; private set; } = new();

    /// <summary>مجاميع كل فاتورة محسوبة من سطورها — الترويسة والقيد المحاسبي بيقروا منها.</summary>
    private decimal[] _invoiceSubtotal = Array.Empty<decimal>();
    private decimal[] _invoiceVat = Array.Empty<decimal>();
    private decimal[] _invoiceTotal = Array.Empty<decimal>();

    /// <summary>منازل كل عمود decimal في الموديل — الإدخال الخام بيخزّن 10^scale.</summary>
    private Dictionary<(string Table, string Column), int> _scales = new();

    /// <summary>مولّد أرقام ثابت — نفس البذرة كل مرة عشان قبل/بعد يبقوا على نفس الداتا.</summary>
    /// <summary>
    /// خريطة (جدول، عمود) → عدد المنازل العشرية لكل عمود decimal في الموديل.
    /// الأعمدة دي بتتخزن في SQLite كعدد صحيح مضروب في 10^scale، والإدخال الخام لازم يمشي
    /// على نفس القاعدة وإلا EF بيقرا القيمة مقسومة على 10000.
    /// </summary>
    private static decimal Pow10(int scale)
    {
        var factor = 1m;
        for (var i = 0; i < scale; i++) factor *= 10m;
        return factor;
    }

    private static Dictionary<(string Table, string Column), int> DecimalScales(AppDbContext db)
    {
        var map = new Dictionary<(string, string), int>();
        foreach (var entity in db.Model.GetEntityTypes())
        {
            var table = entity.GetTableName();
            if (string.IsNullOrEmpty(table)) continue;
            foreach (var property in entity.GetProperties())
            {
                if (property.ClrType != typeof(decimal) && property.ClrType != typeof(decimal?)) continue;
                var scale = property.GetScale();
                if (scale is > 0) map[(table!, property.GetColumnName())] = scale.Value;
            }
        }

        return map;
    }

    private static int Mix(int seed, int salt)
    {
        unchecked
        {
            var x = (uint)(seed * 1103515245 + salt * 12345 + 1013904223);
            x ^= x >> 13;
            x *= 2654435761u;
            x ^= x >> 16;
            return (int)(x & 0x7FFFFFFF);
        }
    }

    private static decimal Money(int seed, int salt, decimal max) => Math.Round((decimal)(Mix(seed, salt) % 100000) / 100000m * max, 2);

    /// <summary>إعادة استخدام قاعدة موجودة: نقرأ المفاتيح المرجعية بس.</summary>
    public void AdoptExisting()
    {
        Customers = _sql.Count("Customers");
        Suppliers = _sql.Count("Suppliers");
        Items = _sql.Count("Items");
    }

    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        var p = _profile;
        Customers = p.N(120);
        Suppliers = p.N(40);
        Items = p.N(150);

        SeedParties();
        SeedItems();
        var stageIds = ReadIds("SELECT Id FROM ProductionStages ORDER BY Id");
        var warehouseIds = ReadIds("SELECT Id FROM Warehouses ORDER BY Id");
        Stages = Math.Max(1, stageIds.Count);
        Warehouses = Math.Max(1, warehouseIds.Count);
        SeedEmployees();
        var employeeIds = ReadIds("SELECT Id FROM Employees ORDER BY Id");
        var accounts = ReadIds("SELECT Id FROM Accounts WHERE IsHeader = 0 ORDER BY Id");
        AccountIds = accounts.Count >= 2 ? accounts : SeedFallbackAccounts();

        SeedInvoices(p.N(1500));
        SeedStockMovements(p.N(4000), warehouseIds);
        SeedStockBalances(warehouseIds);
        var orderIds = SeedProductionOrders(p.N(600));
        SeedProductionLogs(p.N(4000), orderIds, stageIds, employeeIds);
        SeedWaste(p.N(500), orderIds, stageIds, employeeIds);
        SeedMaterialIssues(p.N(600), orderIds);
        SeedDeliveryNotes(p.N(800), orderIds);
        var jobIds = SeedPrintingJobs(p.N(400));
        SeedQualityIssues(p.N(200), jobIds);
        SeedCreditNotes(p.N(60));
        SeedVouchers(p.N(500));
        SeedPurchases(p.N(200));
        SeedPayroll(p.N(3));
        SeedJournal(p.N(2000));
        await _db.SaveChangesAsync(cancellationToken);
    }

    private List<int> ReadIds(string sql)
    {
        var ids = new List<int>();
        using var command = _db.Database.GetDbConnection().CreateCommand();
        command.CommandText = sql;
        using var reader = command.ExecuteReader();
        while (reader.Read()) ids.Add(reader.GetInt32(0));
        return ids;
    }

    private List<int> SeedFallbackAccounts()
    {
        _sql.Insert("Accounts", 2, i => new Dictionary<string, object?>
        {
            ["Id"] = i,
            ["Code"] = i == 1 ? "1100" : "4100",
            ["Name"] = i == 1 ? "الصندوق" : "المبيعات",
            ["AccountType"] = i == 1 ? "asset" : "revenue",
            ["NormalSide"] = i == 1 ? "debit" : "credit",
            ["IsActive"] = true,
            ["IsHeader"] = false,
            ["Balance"] = 0m
        });
        return new List<int> { 1, 2 };
    }

    private void SeedParties()
    {
        _sql.Insert("Customers", Customers, i => new Dictionary<string, object?>
        {
            ["Id"] = i,
            ["Code"] = $"C{i:D5}",
            ["Name"] = i % 3 == 0 ? LatinNames[i % LatinNames.Length] : ArabicNames[i % ArabicNames.Length] + " " + i,
            ["Phone"] = $"010{Mix(i, 1) % 100000000:D8}",
            ["Address"] = i % 4 == 0 ? "Cairo, Egypt" : "بلبيس - الشرقية",
            ["OpeningBalance"] = 0m,
            ["CreditBalance"] = 0m,
            ["Balance"] = 0m,
            ["CreditLimit"] = 100000m,
            ["CreditWarningPct"] = 80m,
            ["PaymentTermsDays"] = 30,
            ["GraceDays"] = 0,
            ["DefaultVatTreatment"] = "standard",
            ["Category"] = "retail",
            ["IsDeleted"] = false,
            ["IsOnHold"] = false,
            ["CreatedAt"] = new DateTime(2025, 1, 1)
        });

        _sql.Insert("Suppliers", Suppliers, i => new Dictionary<string, object?>
        {
            ["Id"] = i,
            ["Code"] = $"S{i:D4}",
            ["Name"] = i % 2 == 0 ? "مورد " + ArabicNames[i % ArabicNames.Length] : "Supplier " + LatinNames[i % LatinNames.Length],
            ["Phone"] = $"011{Mix(i, 2) % 100000000:D8}",
            ["Address"] = "القاهرة",
            ["Balance"] = 0m,
            ["PaymentTermsDays"] = 30,
            ["WhtRatePct"] = 0m,
            ["WhtApplicable"] = false,
            ["IsActive"] = true,
            ["IsDeleted"] = false,
            ["Category"] = "fabric",
            ["CreatedAt"] = new DateTime(2025, 1, 1)
        });
    }

    private void SeedItems()
    {
        _sql.Insert("Items", Items, i => new Dictionary<string, object?>
        {
            ["Id"] = i,
            ["Sku"] = $"ITM-{i:D5}",
            ["Name"] = ItemNames[i % ItemNames.Length] + " " + i,
            ["NameEn"] = (i % 3 == 0 ? "Item " : "صنف ") + i,
            ["BaseUnit"] = i % 5 == 0 ? "كجم" : "قطعة",
            ["SalePrice"] = Math.Round(50m + Mix(i, 3) % 5000, 2),
            ["AvgCost"] = Math.Round(20m + Mix(i, 4) % 2000, 2),
            ["MinQty"] = 10m,
            ["IsActive"] = true,
            ["IsDeleted"] = false,
            ["MaterialKind"] = i % 4 == 0 ? "ink" : "fabric",
            ["CreatedAt"] = new DateTime(2025, 1, 1)
        });
    }

    private void SeedEmployees()
    {
        _sql.Insert("Employees", _profile.N(60), i => new Dictionary<string, object?>
        {
            ["Id"] = i,
            ["Code"] = $"E{i:D4}",
            ["BadgeCode"] = $"B{i:D4}",
            ["FullName"] = i % 4 == 0 ? "Worker " + i : "عامل " + i,
            ["JobTitle"] = StageNames[i % StageNames.Length],
            ["Department"] = "sewing",
            ["PayType"] = "monthly",
            ["BaseSalaryOrRate"] = 6000m + Mix(i, 5) % 4000,
            ["FixedAllowance"] = 500m,
            ["HireDate"] = new DateOnly(2024, 1, 1),
            ["Status"] = "active",
            ["IsDeleted"] = false,
            ["CreatedAt"] = new DateTime(2025, 1, 1)
        });
    }

    /// <summary>
    /// السطور هي المصدر: الترويسة بتتحسب منها بالظبط (الصافي = مجموع صافي السطور،
    /// الضريبة = مجموع ضريبة السطور، الإجمالي = مجموعهما)، والسطور نفسها بتتحفظ
    /// بنفس القيم — عشان المولّد يطلع بيانات سليمة زي اللي البرنامج بيكتبها،
    /// ويبقى صالح كمرجع في فحص التكامل بدل ما يطلع آلاف الفروق الوهمية.
    /// </summary>
    private void SeedInvoices(int count)
    {
        var lineCount = count * 4;
        var qty = new int[lineCount + 1];
        var price = new decimal[lineCount + 1];
        var net = new decimal[lineCount + 1];
        var vat = new decimal[lineCount + 1];
        _invoiceSubtotal = new decimal[count + 1];
        _invoiceVat = new decimal[count + 1];
        _invoiceTotal = new decimal[count + 1];

        for (var i = 1; i <= lineCount; i++)
        {
            var invoice = 1 + (i - 1) % count;
            var big = invoice % 997 == 0;
            qty[i] = 1 + Mix(i, 7) % 500;
            price[i] = big
                ? Math.Round(2_000_000m + Mix(i, 8) % 3_000_000m, 2)
                : Math.Round(20m + Mix(i, 8) % 900, 2);
            net[i] = Math.Round(qty[i] * price[i], 2);
            // الضريبة بأعداد صحيحة: قاعدة البيانات بتقارن الـdecimal كـREAL في قيد
            // CK_Invoices_Total، فأي كسور بتخلّي الإجمالي يطلع مش مطابق ويترفض الإدخال.
            vat[i] = Math.Round(net[i] * 0.14m, 0, MidpointRounding.AwayFromZero);
            _invoiceSubtotal[invoice] += net[i];
            _invoiceVat[invoice] += vat[i];
            _invoiceTotal[invoice] += net[i] + vat[i];
        }

        _sql.Insert("Invoices", count, i => new Dictionary<string, object?>
        {
            ["Id"] = i,
            ["InvoiceNumber"] = $"INV-{2025 + i % 2}-{i:D6}",
            ["CustomerId"] = 1 + i % Customers,
            ["InvoiceDate"] = Day(i, 2025),
            ["DueDate"] = Day(i, 2025).AddDays(30),
            ["Status"] = i % 50 == 0 ? "cancelled" : "posted",
            ["Kind"] = "sale",
            ["IsDeleted"] = i % 500 == 0,
            ["Subtotal"] = _invoiceSubtotal[i],
            ["BaseTotal"] = _invoiceSubtotal[i],
            ["Total"] = _invoiceTotal[i],
            ["VatAmount"] = _invoiceVat[i],
            ["VatRatePct"] = 14m,
            ["PaidAmount"] = i % 3 == 0 ? _invoiceTotal[i] : Math.Round(_invoiceTotal[i] / 2, 2),
            ["DiscountAmount"] = 0m,
            ["DiscountValue"] = 0m,
            ["DiscountKind"] = "amount",
            ["AdditionAmount"] = 0m,
            ["CommissionAmount"] = 0m,
            ["CommissionPct"] = 0m,
            ["FxRate"] = 1m,
            ["CurrencyCode"] = "EGP",
            ["InstallmentCount"] = 1,
            ["CogsAmount"] = 0m,
            ["CogsPosted"] = false,
            ["CommissionPosted"] = false,
            ["ProductionOrderId"] = i % 2 == 0 ? 1 + i % _profile.N(600) : null,
            ["CreatedAt"] = new DateTime(2025, 1, 1)
        });

        _sql.Insert("InvoiceLines", lineCount, i => new Dictionary<string, object?>
        {
            ["Id"] = i,
            ["InvoiceId"] = 1 + (i - 1) % count,
            ["LineNo"] = 1 + (i - 1) / count,
            ["ItemId"] = 1 + i % Items,
            ["Description"] = ItemNames[i % ItemNames.Length],
            ["Qty"] = (decimal)qty[i],
            ["DeliveredQty"] = (decimal)qty[i],
            ["UnitPrice"] = price[i],
            ["Discount"] = 0m,
            ["Net"] = net[i],
            // إجمالي السطر = صافيه + ضريبته: ده اللي بيخلي مجموع السطور يساوي إجمالي الفاتورة.
            ["Total"] = net[i] + vat[i],
            ["Vat"] = vat[i],
            ["VatRatePct"] = 14m
        });
    }

    private static DateOnly Day(int i, int startYear)
    {
        var start = new DateOnly(startYear, 1, 1);
        return start.AddDays(Mix(i, 9) % 720);
    }

    private void SeedStockMovements(int count, List<int> warehouses)
    {
        _sql.Insert("StockMovements", count, i =>
        {
            var qty = (decimal)(1 + Mix(i, 10) % 1000);
            var unit = Math.Round(5m + Mix(i, 11) % 500, 2);
            var item = 1 + i % Items;
            var warehouse = warehouses.Count == 0 ? 1 : warehouses[i % warehouses.Count];
            return new Dictionary<string, object?>
            {
                ["Id"] = i,
                ["ItemId"] = item,
                ["WarehouseId"] = warehouse,
                ["MovementType"] = i % 2 == 0 ? "in" : "out",
                ["Qty"] = qty,
                ["UnitCost"] = unit,
                ["TotalCost"] = Math.Round(qty * unit, 2),
                ["CreatedAt"] = Day(i, 2025).ToDateTime(new TimeOnly(9, 0)),
                ["Reason"] = i % 7 == 0 ? "صرف إنتاج" : "توريد",
                ["ReferenceType"] = i % 2 == 0 ? "purchase" : "issue",
                ["ReferenceId"] = i
            };
        });
    }

    /// <summary>
    /// الرصيد = مجموع **كل** حركات (الصنف، المخزن) اللي في القاعدة — بما فيها اللي البذرة
    /// الرسمية كتبتها — عشان الرصيد يطابق الحركات بالظبط مهما كان مصدرها، ومايبقاش فيه
    /// رصيد من غير حركة ولا حركة من غير رصيد.
    /// </summary>
    private void SeedStockBalances(List<int> warehouses)
    {
        // الكمية متخزنة كعدد صحيح مضروب في 10^scale، فمجموع SQL بيرجع بالقيمة دي —
        // بنفكها قبل ما نكتبها من جديد (الإدخال بيعيد يضربها لوحده).
        var scale = _scales.TryGetValue(("StockBalances", "Qty"), out var known) && known > 0
            ? known
            : 3;
        var factor = Pow10(scale);
        var totals = new List<(int ItemId, int WarehouseId, decimal Qty)>();
        using (var command = _db.Database.GetDbConnection().CreateCommand())
        {
            command.CommandText =
                "SELECT ItemId, WarehouseId, SUM(Qty) FROM StockMovements " +
                "GROUP BY ItemId, WarehouseId ORDER BY ItemId, WarehouseId";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var stored = Convert.ToDecimal(reader.GetValue(2), System.Globalization.CultureInfo.InvariantCulture);
                totals.Add((reader.GetInt32(0), reader.GetInt32(1), stored / factor));
            }
        }

        var existing = new Dictionary<(int ItemId, int WarehouseId), int>();
        using (var command = _db.Database.GetDbConnection().CreateCommand())
        {
            command.CommandText = "SELECT Id, ItemId, WarehouseId FROM StockBalances";
            using var reader = command.ExecuteReader();
            while (reader.Read())
                existing[(reader.GetInt32(1), reader.GetInt32(2))] = reader.GetInt32(0);
        }

        var fresh = new List<(int ItemId, int WarehouseId, decimal Qty)>();
        foreach (var total in totals)
        {
            if (existing.TryGetValue((total.ItemId, total.WarehouseId), out var id))
            {
                _db.Database.ExecuteSqlRaw("UPDATE StockBalances SET Qty = {0} WHERE Id = {1}",
                    (total.Qty * factor).ToString(System.Globalization.CultureInfo.InvariantCulture), id);
            }
            else
            {
                fresh.Add(total);
            }
        }

        var nextId = existing.Count == 0 ? 1 : existing.Values.Max() + 1;
        _sql.Insert("StockBalances", fresh.Count, i =>
        {
            var pair = fresh[i - 1];
            return new Dictionary<string, object?>
            {
                ["Id"] = nextId + i - 1,
                ["ItemId"] = pair.ItemId,
                ["WarehouseId"] = pair.WarehouseId,
                ["Qty"] = pair.Qty,
                ["AvgCost"] = Math.Round(20m + Mix(i, 13) % 2000, 2),
                ["UpdatedAt"] = new DateTime(2026, 12, 1)
            };
        });
    }

    private List<int> SeedProductionOrders(int count)
    {
        _sql.Insert("ProductionOrders", count, i => new Dictionary<string, object?>
        {
            ["Id"] = i,
            ["OrderNumber"] = $"PO-{2025 + i % 2}-{i:D5}",
            ["CustomerId"] = 1 + i % Customers,
            ["OrderDate"] = Day(i, 2025),
            ["DueDate"] = Day(i, 2025).AddDays(21),
            ["DeliveryDate"] = i % 3 == 0 ? Day(i, 2025).AddDays(18) : null,
            ["Status"] = i % 10 == 0 ? "completed" : "in_production",
            ["Department"] = i % 3 == 0 ? "printing" : "sewing",
            ["ProductName"] = ItemNames[i % ItemNames.Length],
            ["Qty"] = 100 + Mix(i, 14) % 20000,
            ["DeliveredQty"] = i % 3 == 0 ? 100 + Mix(i, 14) % 20000 : 0,
            ["SalePrice"] = Math.Round(10m + Mix(i, 15) % 500, 2),
            ["EstimatedCost"] = Math.Round(1000m + Mix(i, 16) % 100000, 2),
            ["ActualCost"] = Math.Round(900m + Mix(i, 17) % 100000, 2),
            ["IsDeleted"] = i % 400 == 0,
            ["WastePercent"] = 2m,
            ["MarginPct"] = 20m,
            ["TargetMarginPct"] = 25m,
            ["CustomerGoodsPerUnit"] = 0m,
            ["MachineDepreciationPerUnit"] = 0m,
            ["MachineOutsourcePerUnit"] = 0m,
            ["MachineOwned"] = true,
            ["Mode"] = 0,
            ["PrintingCostPerPiece"] = 0m,
            ["Profit"] = 0m,
            ["Variance"] = 0m,
            ["VariancePct"] = 0m,
            ["ProductionMode"] = "standard",
            ["CreatedAt"] = new DateTime(2025, 1, 1)
        });
        return Enumerable.Range(1, count).ToList();
    }

    private void SeedProductionLogs(int count, List<int> orders, List<int> stages, List<int> employees)
    {
        _sql.Insert("ProductionLogs", count, i =>
        {
            var good = Mix(i, 18) % 2000;
            return new Dictionary<string, object?>
            {
                ["Id"] = i,
                ["ProductionOrderId"] = orders[(i - 1) % orders.Count],
                ["StageId"] = stages.Count == 0 ? null : stages[i % stages.Count],
                ["EmployeeId"] = employees.Count == 0 ? null : employees[i % employees.Count],
                ["WorkDate"] = Day(i, 2025),
                ["QtyGood"] = good,
                ["QtyDefect"] = i % 9 == 0 ? Mix(i, 19) % 50 : 0,
                ["QtyRework"] = 0,
                ["PieceRate"] = Math.Round(1m + Mix(i, 20) % 20, 2),
                ["Wage"] = Math.Round(50m + Mix(i, 21) % 900, 2),
                ["MinutesWorked"] = 480,
                ["DefectReason"] = i % 9 == 0 ? WasteReasons[i % WasteReasons.Length] : null,
                ["CreatedAt"] = new DateTime(2025, 1, 1)
            };
        });
    }

    private void SeedWaste(int count, List<int> orders, List<int> stages, List<int> employees)
    {
        _sql.Insert("WasteLogs", count, i =>
        {
            var qty = 1 + Mix(i, 22) % 200;
            return new Dictionary<string, object?>
            {
                ["Id"] = i,
                ["ProductionOrderId"] = orders[(i - 1) % orders.Count],
                ["StageId"] = stages.Count == 0 ? null : stages[i % stages.Count],
                ["ResponsibleEmployeeId"] = employees.Count == 0 ? null : employees[i % employees.Count],
                ["WorkDate"] = Day(i, 2025),
                ["Qty"] = qty,
                ["CostValue"] = Math.Round(qty * (5m + Mix(i, 23) % 100), 2),
                ["Reason"] = WasteReasons[i % WasteReasons.Length],
                ["ReasonCode"] = "W" + (i % WasteReasons.Length),
                ["ResponsibleName"] = "عامل " + (i % 20)
            };
        });
    }

    private void SeedMaterialIssues(int count, List<int> orders)
    {
        _sql.Insert("MaterialIssues", count, i => new Dictionary<string, object?>
        {
            ["Id"] = i,
            ["IssueNumber"] = $"MI-{i:D6}",
            ["ProductionOrderId"] = orders[(i - 1) % orders.Count],
            ["IssueDate"] = Day(i, 2025),
            ["Status"] = "posted",
            ["CreatedAt"] = new DateTime(2025, 1, 1)
        });

        var lines = count * 4;
        _sql.Insert("MaterialIssueLines", lines, i =>
        {
            var issue = 1 + (i - 1) % count;
            var qty = (decimal)(1 + Mix(i, 24) % 500);
            var unit = Math.Round(5m + Mix(i, 25) % 300, 2);
            return new Dictionary<string, object?>
            {
                ["Id"] = i,
                ["IssueId"] = issue,
                ["ItemId"] = 1 + i % Items,
                ["Qty"] = qty,
                ["UnitCost"] = unit,
                ["TotalCost"] = Math.Round(qty * unit, 2),
                ["Note"] = "صرف خامات"
            };
        });
    }

    private void SeedDeliveryNotes(int count, List<int> orders)
    {
        _sql.Insert("DeliveryNotes", count, i => new Dictionary<string, object?>
        {
            ["Id"] = i,
            ["DeliveryNumber"] = $"DN-{i:D6}",
            ["ProductionOrderId"] = orders[(i - 1) % orders.Count],
            ["DeliveryDate"] = Day(i, 2025),
            ["Qty"] = 10 + Mix(i, 26) % 500,
            ["Notes"] = "تسليم",
            ["CreatedAt"] = new DateTime(2025, 1, 1)
        });
    }

    private List<int> SeedPrintingJobs(int count)
    {
        _sql.Insert("PrintingJobs", count, i => new Dictionary<string, object?>
        {
            ["Id"] = i,
            ["JobNumber"] = $"JOB-{i:D5}",
            ["CustomerId"] = 1 + i % Customers,
            ["DesignName"] = i % 5 == 0 ? "Design " + i : "تصميم " + i,
            ["Status"] = i % 7 == 0 ? "closed" : "in_progress",
            ["Department"] = "printing",
            ["QtyRequired"] = 100 + Mix(i, 27) % 5000,
            ["QtyPrinted"] = Mix(i, 28) % 5000,
            ["DefectQty"] = Mix(i, 29) % 100,
            ["SalePricePerPiece"] = Math.Round(5m + Mix(i, 30) % 100, 2),
            ["ActualCost"] = Math.Round(500m + Mix(i, 31) % 50000, 2),
            ["EstimatedCostTotal"] = Math.Round(500m + Mix(i, 32) % 50000, 2),
            ["CostPerPiece"] = Math.Round(2m + Mix(i, 33) % 50, 2),
            ["CostVariance"] = 0m,
            ["CostVariancePct"] = 0m,
            ["MaterialActualCost"] = 0m,
            ["CustomerGoodsPerUnit"] = 0m,
            ["MachineDepreciationPerUnit"] = 0m,
            ["MachineOutsourcePerUnit"] = 0m,
            ["MachineOwned"] = true,
            ["SettlementDifference"] = 0m,
            ["SettlementDiscount"] = 0m,
            ["WastePercent"] = 1m,
            ["ColorsCount"] = 3,
            ["ScreensCount"] = 3,
            ["Mode"] = 0,
            ["IsDeleted"] = false,
            ["IsSettled"] = false,
            ["FilmReady"] = true,
            ["ScreensReady"] = true,
            ["CreatedAt"] = new DateTime(2025, 1, 1)
        });
        return Enumerable.Range(1, count).ToList();
    }

    private void SeedQualityIssues(int count, List<int> jobs)
    {
        _sql.Insert("PrintingQualityIssues", count, i => new Dictionary<string, object?>
        {
            ["Id"] = i,
            ["JobId"] = jobs[(i - 1) % jobs.Count],
            ["PrintingJobId"] = jobs[(i - 1) % jobs.Count],
            ["IssueDate"] = Day(i, 2025),
            ["IssueType"] = i % 3 == 0 ? "color" : i % 3 == 1 ? "print" : "fabric",
            ["Qty"] = 1 + Mix(i, 34) % 100,
            ["Cost"] = Math.Round(50m + Mix(i, 35) % 5000, 2, MidpointRounding.AwayFromZero),
            ["ReprintQty"] = Mix(i, 36) % 50,
            ["ReprintCost"] = Math.Round((decimal)(Mix(i, 37) % 3000), 2),
            ["Reason"] = WasteReasons[i % WasteReasons.Length],
            ["Action"] = "إعادة طباعة"
        });
    }

    private void SeedCreditNotes(int count)
    {
        _sql.Insert("CreditNotes", count, i => new Dictionary<string, object?>
        {
            ["Id"] = i,
            ["NoteNumber"] = $"CN-{i:D5}",
            ["CustomerId"] = 1 + i % Customers,
            ["InvoiceId"] = 1 + i % _profile.N(1500),
            ["IssueDate"] = Day(i, 2025),
            ["Status"] = "posted",
            ["Reason"] = "مرتجع",
            ["Subtotal"] = Math.Round(100m + Mix(i, 38) % 20000, 2),
            ["VatAmount"] = Math.Round((decimal)(Mix(i, 39) % 2000), 2),
            // الإجمالي = الصافي + الضريبة (كان بيطلع رقم تالت مستقل).
            ["Total"] = Math.Round(100m + Mix(i, 38) % 20000, 2) + Math.Round((decimal)(Mix(i, 39) % 2000), 2),
            ["StockReturned"] = true,
            ["CreatedAt"] = new DateTime(2025, 1, 1)
        });

        // سطر واحد لكل إشعار بمبلغ الصافي — عشان «الصافي = مجموع السطور» يتحقق فعليًا.
        _sql.Insert("CreditNoteLines", count, i => new Dictionary<string, object?>
        {
            ["Id"] = i,
            ["CreditNoteId"] = i,
            ["Description"] = "مرتجع",
            ["Amount"] = Math.Round(100m + Mix(i, 38) % 20000, 2),
            ["Qty"] = 1m
        });
    }

    private void SeedVouchers(int count)
    {
        _sql.Insert("Vouchers", count, i => new Dictionary<string, object?>
        {
            ["Id"] = i,
            ["VoucherNumber"] = $"RV-{i:D5}",
            ["VoucherType"] = i % 4 == 0 ? "payment" : "receipt",
            ["VoucherDate"] = Day(i, 2025),
            ["PartyType"] = "customer",
            ["PartyId"] = 1 + i % Customers,
            ["Amount"] = Math.Round(100m + Mix(i, 40) % 50000, 2),
            ["BaseAmount"] = Math.Round(100m + Mix(i, 40) % 50000, 2),
            ["CashBoxId"] = 1,
            ["CurrencyCode"] = "EGP",
            ["FxRate"] = 1m,
            ["PaymentMethod"] = "cash",
            ["Status"] = "posted",
            ["WhtAmount"] = 0m,
            ["WhtRatePct"] = 0m,
            ["CreatedAt"] = new DateTime(2025, 1, 1)
        });
    }

    /// <summary>
    /// أمر الشراء من سطوره: بنكتب الترويسة بأصفار، بعدين السطور، بعدين نقراها بالـEF
    /// (اللي بيعرف يحوّل التخزين لأرقام صحيحة مضروبة في 10^scale) ونكتب الترويسة من المجموع —
    /// عشان الصافي والضريبة والإجمالي يطابقوا السطور بالظبط.
    /// </summary>
    private void SeedPurchases(int count)
    {
        var lineCount = count * 3;
        _sql.Insert("PurchaseOrders", count, i => new Dictionary<string, object?>
        {
            ["Id"] = i,
            ["PoNumber"] = $"PUR-{i:D5}",
            ["SupplierId"] = 1 + i % Suppliers,
            ["OrderDate"] = Day(i, 2025),
            ["ExpectedDate"] = i % 2 == 0 ? Day(i, 2025).AddDays(14) : null,
            ["Status"] = i % 5 == 0 ? "received" : "open",
            ["Subtotal"] = 0m,
            ["VatAmount"] = 0m,
            ["Total"] = 0m,
            ["IsDeleted"] = false,
            ["CreatedAt"] = new DateTime(2025, 1, 1)
        });

        _sql.Insert("PurchaseOrderLines", lineCount, i => new Dictionary<string, object?>
        {
            ["Id"] = i,
            ["PoId"] = 1 + (i - 1) % count,
            ["ItemId"] = 1 + i % Items,
            ["Qty"] = (decimal)(1 + Mix(i, 42) % 1000),
            ["ReceivedQty"] = i % 3 == 0 ? (decimal)(1 + Mix(i, 42) % 1000) : 0m,
            ["UnitPrice"] = Math.Round(5m + Mix(i, 43) % 400, 2),
            ["VatRatePct"] = 14m
        });

        var lines = _db.PurchaseOrderLines.AsNoTracking()
            .Select(l => new { l.PoId, l.Qty, l.UnitPrice })
            .ToList();
        var subtotal = new decimal[count + 1];
        foreach (var line in lines)
        {
            if (line.PoId < 1 || line.PoId > count) continue;
            subtotal[line.PoId] += Math.Round(line.Qty * line.UnitPrice, 2, MidpointRounding.AwayFromZero);
        }

        var moneyScale = _scales.TryGetValue(("PurchaseOrders", "Subtotal"), out var known) && known > 0 ? known : 4;
        var factor = Pow10(moneyScale);
        long Stored(decimal value) => (long)Math.Round(value * factor, MidpointRounding.AwayFromZero);
        // كل التحديثات في معاملة واحدة: ٢٠ ألف جملة UPDATE من غير معاملة بتاخد دقايق.
        using var transaction = _db.Database.BeginTransaction();
        for (var i = 1; i <= count; i++)
        {
            var vat = Math.Round(subtotal[i] * 14m / 100m, 2, MidpointRounding.AwayFromZero);
            _db.Database.ExecuteSqlRaw(
                "UPDATE PurchaseOrders SET Subtotal = {0}, VatAmount = {1}, Total = {2} WHERE Id = {3}",
                Stored(subtotal[i]), Stored(vat), Stored(subtotal[i] + vat), i);
        }

        transaction.Commit();
    }

    private void SeedPayroll(int runs)
    {
        var employees = _profile.N(60);
        // إجمالي كل مسير = مجموع سطور موظفيه (نفس اللي بيحصل وقت الحفظ).
        var runGross = new decimal[runs + 1];
        for (var i = 1; i <= runs * employees; i++)
            runGross[1 + (i - 1) % runs] += Math.Round(3000m + Mix(i, 44) % 6000, 2);

        _sql.Insert("PayrollRuns", runs, i => new Dictionary<string, object?>
        {
            ["Id"] = i,
            ["Month"] = new DateOnly(2026, 1, 1).AddMonths(i - 1).ToString("yyyy-MM"),
            ["Status"] = "approved",
            ["TotalGross"] = runGross[i],
            ["TotalNet"] = runGross[i],
            ["TotalTax"] = 0m,
            ["TotalEmployeeInsurance"] = 0m,
            ["TotalEmployerInsurance"] = 0m,
            ["GrossTotal"] = runGross[i],
            ["IncomeTaxTotal"] = 0m,
            ["SocialInsuranceTotal"] = 0m,
            ["EndOfServiceTotal"] = 0m,
            ["CreatedAt"] = new DateTime(2026, 1, 1)
        });

        _sql.Insert("PayrollLines", runs * employees, i =>
        {
            var run = 1 + (i - 1) % runs;
            var employee = 1 + (i - 1) / runs % employees;
            var net = Math.Round(3000m + Mix(i, 44) % 6000, 2);
            return new Dictionary<string, object?>
            {
                ["Id"] = i,
                ["PayrollRunId"] = run,
                ["EmployeeId"] = employee,
                ["BaseAmount"] = net,
                ["GrossAmount"] = net,
                ["NetPay"] = net,
                ["AllowanceAmount"] = 0m,
                ["OvertimeAmount"] = 0m,
                ["BonusAmount"] = 0m,
                ["AbsenceDeduction"] = 0m,
                ["LoanDeduction"] = 0m,
                ["OtherDeductions"] = 0m,
                ["IncomeTaxAmount"] = 0m,
                ["SocialInsuranceEmployee"] = 0m,
                ["SocialInsuranceEmployer"] = 0m,
                ["EmployeeInsuranceAmount"] = 0m,
                ["EmployerInsuranceAmount"] = 0m,
                ["EndOfServiceProvision"] = 0m,
                ["PieceworkAmount"] = 0m,
                ["DisbursedAmount"] = 0m
            };
        });
    }

    /// <summary>
    /// القيود متوازنة دايمًا: قيد لكل فاتورة (مدين عميل = الإجمالي، دائن إيراد = الصافي،
    /// دائن ضريبة = الضريبة) وكل قيد مرتبط بفاتورته، وبعدهم قيود عامة بسطرين متساويين.
    /// </summary>
    private void SeedJournal(int count)
    {
        var invoiceCount = Math.Max(0, _invoiceTotal.Length - 1);
        var entryCount = invoiceCount + count;
        _sql.Insert("JournalEntries", entryCount, i => new Dictionary<string, object?>
        {
            ["Id"] = i,
            ["EntryNumber"] = $"JE-{i:D6}",
            ["EntryDate"] = Day(i, 2025),
            ["Description"] = i <= invoiceCount
                ? "قيد فاتورة " + i
                : (i % 4 == 0 ? "Sales entry " + i : "قيد مبيعات " + i),
            ["IsPosted"] = i % 20 != 0,
            ["FiscalYear"] = Day(i, 2025).Year,
            ["JournalType"] = "general",
            ["CreatedAt"] = new DateTime(2025, 1, 1)
        });

        var lineCount = invoiceCount * 3 + count * 2;
        _sql.Insert("JournalLines", lineCount, i =>
        {
            if (i <= invoiceCount * 3)
            {
                var entry = (i - 1) / 3 + 1;
                var slot = (i - 1) % 3;
                return new Dictionary<string, object?>
                {
                    ["Id"] = i,
                    ["JournalEntryId"] = entry,
                    ["AccountId"] = AccountIds[slot == 0 ? 0 : 1],
                    ["Debit"] = slot == 0 ? _invoiceTotal[entry] : 0m,
                    ["Credit"] = slot == 1 ? _invoiceSubtotal[entry] : slot == 2 ? _invoiceVat[entry] : 0m,
                    ["Description"] = "قيد فاتورة " + entry
                };
            }

            var generic = i - invoiceCount * 3;
            var genericEntry = invoiceCount + (generic - 1) / 2 + 1;
            var debit = (generic - 1) % 2 == 0;
            // نفس المبلغ للسطرين: القيد بيطلع متوازن دايمًا.
            var amount = Math.Round(100m + Mix(genericEntry, 45) % 100000, 2);
            return new Dictionary<string, object?>
            {
                ["Id"] = i,
                ["JournalEntryId"] = genericEntry,
                ["AccountId"] = AccountIds[debit ? 0 : 1],
                ["Debit"] = debit ? amount : 0m,
                ["Credit"] = debit ? 0m : amount,
                ["Description"] = "قيد " + genericEntry
            };
        });

        if (invoiceCount > 0)
        {
            // كل فاتورة مصدرة ليها قيدها — الأرقام متطابقة (قيد الفاتورة رقمه = رقمها).
            _db.Database.ExecuteSqlRaw($"UPDATE Invoices SET JournalEntryId = Id WHERE Id <= {invoiceCount}");
        }
    }
}
