using System;
using Microsoft.EntityFrameworkCore;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;

namespace AllamErp.ProductionBench;

/// <summary>حجم قاعدة القياس: الحجم الكبير هو اللي المطلوب نقيس عليه، والصغير للتشغيل السريع.</summary>
public sealed record BenchProfile(string Name, int Customers, int Items, int Employees, int Stages, int Orders,
    int StageProgress, int ProductionLogs, int WasteLogs, int CostLines, int MaterialIssues, int MaterialLines,
    int PrintingJobs, int QualityIssues, int Designs, int DesignUsages, int DeliveryNotes, int SublimationOrders,
    int SublimationRolls)
{
    public static BenchProfile Of(string scale) => scale switch
    {
        "small" => new BenchProfile("small", 500, 200, 40, 8, 2000, 8000, 8000, 800, 16000, 800, 16000, 800, 800,
            800, 1600, 1000, 800, 100),
        _ => new BenchProfile("large", 15000, 2000, 200, 12, 60000, 300000, 300000, 20000, 500000, 20000, 500000,
            20000, 20000, 20000, 40000, 30000, 20000, 500)
    };
}

/// <summary>
/// بيانات محرك الإنتاج على الحجم الكبير: عملاء، أصناف، مراحل، أوامر إنتاج، تقدم مراحل، سجلات إنتاج،
/// هالك، سطور تكلفة/خامات، أوامر طباعة وجودتها، تصميمات، تسليمات، وأوامر سبليميشن ورولات.
/// كل الإدخال بـSQL مباشر لأن الإدخال بـEF على ٢ مليون صف بياخد ساعات.
/// </summary>
public sealed class ProductionDataset
{
    private static readonly string[] Products =
    {
        "تيشيرت قطن", "هودي", "بنطلون جينز", "قميص بولو", "جاكيت", "يونيفورم مدرسة", "طقم رياضي",
        "كاب", "شورت", "بلوزة", "سويت شيرت", "بدلة عمل"
    };

    private static readonly string[] WasteReasons = { "قص", "طباعة", "خياطة", "عيب قماش", "تجهيز", "نقل" };
    private static readonly string[] IssueTypes = { "طباعة مقلوبة", "لون غلط", "شبلونة بايظة", "عيب قماش" };

    private readonly AppDbContext _db;
    private readonly SqlSeeder _sql;
    private readonly BenchProfile _p;

    public ProductionDataset(AppDbContext db, SqlSeeder sql, BenchProfile profile)
    {
        _db = db;
        _sql = sql;
        _p = profile;
    }

    private string T<TEntity>() where TEntity : class =>
        _db.Model.FindEntityType(typeof(TEntity))?.GetTableName() ?? typeof(TEntity).Name;

    private static int Mix(int i, int salt) => Math.Abs((i * 2654435761L + salt * 40503L).GetHashCode());

    private static DateOnly Day(int i, int year) => new DateOnly(year, 1, 1).AddDays(Mix(i, 1) % 700);


    /// <summary>بيسجّل نوع كل عمود من موديل EF قبل أي إدخال.</summary>
    private void RegisterModelTypes()
    {
        foreach (var entity in _db.Model.GetEntityTypes())
        {
            var table = entity.GetTableName();
            if (table is null) continue;
            var map = new Dictionary<string, string>();
            foreach (var property in entity.GetProperties())
            {
                var type = property.ClrType;
                map[property.GetColumnName()] = type == typeof(decimal) ? "decimal"
                    : type == typeof(DateTime) ? "datetime"
                    : type == typeof(DateOnly) ? "dateonly"
                    : type == typeof(bool) ? "bool"
                    : type == typeof(int) || type == typeof(long) || type == typeof(short) ? "int"
                    : type == typeof(byte[]) ? "bytes"
                    : "string";
            }

            _sql.RegisterTypes(table, map);
        }
    }

    /// <summary>
    /// بيرجع مفاتيح الجدول المطلوبة: اللي موجود بالفعل (زي المخازن والمراحل الافتراضية) + اللي ناقص بإدخال جديد.
    /// كده إدخال القياس عمره ما يصطدم بمفتاح موجود.
    /// </summary>
    private async Task<List<int>> EnsureIdsAsync<TEntity>(int wanted,
        Func<int, IReadOnlyDictionary<string, object?>> row) where TEntity : class
    {
        var ids = await _db.Set<TEntity>().AsNoTracking().Select(e => EF.Property<int>(e, "Id")).ToListAsync();
        if (ids.Count >= wanted) return ids.Take(wanted).ToList();

        var start = ids.Count == 0 ? 1 : ids.Max() + 1;
        var add = wanted - ids.Count;
        var fresh = Enumerable.Range(start, add).ToList();
        _sql.Insert(T<TEntity>(), add, i => row(fresh[i - 1]));
        ids.AddRange(fresh);
        return ids;
    }

    public async Task SeedAsync()
    {
        RegisterModelTypes();

        var customers = await EnsureIdsAsync<Customer>(_p.Customers, i => new Dictionary<string, object?>
        {
            ["Id"] = i,
            ["Code"] = $"C-{i:D6}",
            ["Name"] = i % 4 == 0 ? $"Customer {i}" : $"عميل {i}",
            ["Phone"] = $"010{Mix(i, 2) % 100000000:D8}",
            ["IsDeleted"] = false,
            ["CreatedAt"] = new DateTime(2024, 1, 1)
        });

        var items = await EnsureIdsAsync<Item>(_p.Items, i => new Dictionary<string, object?>
        {
            ["Id"] = i,
            ["Sku"] = $"SKU-{i:D6}",
            ["Name"] = i % 3 == 0 ? $"Item {i}" : $"صنف {i}",
            ["SalePrice"] = Math.Round(10m + Mix(i, 3) % 900, 2),
            ["AvgCost"] = Math.Round(5m + Mix(i, 4) % 500, 2),
            ["IsDeleted"] = false,
            ["CreatedAt"] = new DateTime(2024, 1, 1)
        });

        var stages = await EnsureIdsAsync<ProductionStage>(_p.Stages, i => new Dictionary<string, object?>
        {
            ["Id"] = i,
            ["Name"] = i <= 4 ? $"خياطة {i}" : i <= 8 ? $"طباعة {i}" : $"تجهيز {i}",
            ["SortOrder"] = i,
            ["IsActive"] = true,
            ["DepartmentKey"] = i <= 4 ? "sewing" : i <= 8 ? "printing" : null
        });

        var employees = await EnsureIdsAsync<Employee>(_p.Employees, i => new Dictionary<string, object?>
        {
            ["Id"] = i,
            ["Code"] = $"E-{i:D4}",
            ["Name"] = $"عامل {i}",
            ["Status"] = "active",
            ["IsDeleted"] = false
        });

        var orders = Enumerable.Range(1, _p.Orders).ToList();
        _sql.Insert(T<ProductionOrder>(), _p.Orders, i => new Dictionary<string, object?>
        {
            ["Id"] = i,
            ["OrderNumber"] = $"PO-{2025 + i % 2}-{i:D6}",
            ["CustomerId"] = customers[i % customers.Count],
            ["OrderDate"] = Day(i, 2025),
            ["DueDate"] = Day(i, 2025).AddDays(21),
            ["DeliveryDate"] = i % 3 == 0 ? Day(i, 2025).AddDays(18) : null,
            ["Status"] = i % 10 == 0 ? "completed" : "in_production",
            ["Department"] = i % 3 == 0 ? "printing" : "sewing",
            ["ProductName"] = Products[i % Products.Length],
            ["Qty"] = 100 + Mix(i, 5) % 20000,
            ["DeliveredQty"] = i % 3 == 0 ? 100 + Mix(i, 5) % 20000 : 0,
            ["SalePrice"] = Math.Round(10m + Mix(i, 6) % 500, 2),
            ["EstimatedCost"] = Math.Round(1000m + Mix(i, 7) % 100000, 2),
            ["ActualCost"] = Math.Round(900m + Mix(i, 8) % 100000, 2),
            ["IsDeleted"] = i % 500 == 0,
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

        // تقدم المراحل: ٥ مراحل لكل أمر في المتوسط، والمنجز عمره ما يعدّي كمية الأمر.
        var orderQty = new Dictionary<int, int>();
        for (var i = 1; i <= _p.Orders; i++) orderQty[i] = 100 + Mix(i, 5) % 20000;

        _sql.Insert(T<OrderStageProgress>(), _p.StageProgress, i =>
        {
            var orderId = orders[(i - 1) % orders.Count];
            var qty = orderQty[orderId];
            var completed = (int)(qty * ((Mix(i, 9) % 100) / 100.0));
            return new Dictionary<string, object?>
            {
                ["Id"] = i,
                ["ProductionOrderId"] = orderId,
                ["StageId"] = stages[((i - 1) / orders.Count) % stages.Count],
                ["QtyCompleted"] = completed,
                ["Status"] = completed >= qty ? "done" : completed == 0 ? "pending" : "in_progress",
                ["StartDate"] = Day(i, 2025)
            };
        });

        _sql.Insert(T<ProductionLog>(), _p.ProductionLogs, i =>
        {
            var good = Mix(i, 10) % 2000;
            return new Dictionary<string, object?>
            {
                ["Id"] = i,
                ["ProductionOrderId"] = orders[(i - 1) % orders.Count],
                ["StageId"] = stages[i % stages.Count],
                ["EmployeeId"] = employees[i % employees.Count],
                ["WorkDate"] = Day(i, 2025),
                ["QtyGood"] = good,
                ["QtyDefect"] = i % 9 == 0 ? Mix(i, 11) % 50 : 0,
                ["QtyRework"] = 0,
                ["PieceRate"] = Math.Round(1m + Mix(i, 12) % 20, 2),
                ["Wage"] = Math.Round(50m + Mix(i, 13) % 900, 2),
                ["MinutesWorked"] = 480,
                ["DefectReason"] = i % 9 == 0 ? WasteReasons[i % WasteReasons.Length] : null,
                ["CreatedAt"] = new DateTime(2025, 1, 1)
            };
        });

        _sql.Insert(T<WasteLog>(), _p.WasteLogs, i =>
        {
            var qty = 1 + Mix(i, 14) % 200;
            return new Dictionary<string, object?>
            {
                ["Id"] = i,
                ["ProductionOrderId"] = orders[(i - 1) % orders.Count],
                ["StageId"] = stages[i % stages.Count],
                ["ResponsibleEmployeeId"] = employees[i % employees.Count],
                ["WorkDate"] = Day(i, 2025),
                ["Qty"] = qty,
                ["CostValue"] = Math.Round(qty * (5m + Mix(i, 15) % 100), 2),
                ["Reason"] = WasteReasons[i % WasteReasons.Length],
                ["ReasonCode"] = "W" + (i % WasteReasons.Length),
                ["ResponsibleName"] = "عامل " + (i % 20)
            };
        });

        // سطور التكلفة: خامات (material) + تشغيل (labour) لكل أمر.
        _sql.Insert(T<OrderCostLine>(), _p.CostLines, i =>
        {
            var orderId = orders[(i - 1) % orders.Count];
            var material = i % 4 != 0;
            var qty = (decimal)(1 + Mix(i, 16) % 500);
            var estimated = Math.Round(qty * (5m + Mix(i, 17) % 300), 2);
            return new Dictionary<string, object?>
            {
                ["Id"] = i,
                ["ProductionOrderId"] = orderId,
                ["Category"] = material ? "material" : "labour",
                ["Description"] = material ? "خامة" : "أجر تشغيل",
                ["ItemId"] = material ? items[i % items.Count] : null,
                ["Qty"] = qty,
                ["Estimated"] = estimated,
                ["Actual"] = Math.Round(estimated * (1m + (Mix(i, 18) % 20 - 10) / 100m), 2)
            };
        });

        _sql.Insert(T<MaterialIssue>(), _p.MaterialIssues, i => new Dictionary<string, object?>
        {
            ["Id"] = i,
            ["IssueNumber"] = $"MI-{i:D6}",
            ["ProductionOrderId"] = orders[(i - 1) % orders.Count],
            ["IssueDate"] = Day(i, 2025),
            ["Status"] = "posted",
            ["CreatedAt"] = new DateTime(2025, 1, 1)
        });

        _sql.Insert(T<MaterialIssueLine>(), _p.MaterialLines, i =>
        {
            var issue = 1 + (i - 1) % Math.Max(1, _p.MaterialIssues);
            var qty = (decimal)(1 + Mix(i, 19) % 500);
            var unit = Math.Round(5m + Mix(i, 20) % 300, 2);
            return new Dictionary<string, object?>
            {
                ["Id"] = i,
                ["IssueId"] = issue,
                ["ItemId"] = items[i % items.Count],
                ["Qty"] = qty,
                ["UnitCost"] = unit,
                ["TotalCost"] = Math.Round(qty * unit, 2),
                ["Note"] = "صرف خامات"
            };
        });

        var jobs = Enumerable.Range(1, _p.PrintingJobs).ToList();
        _sql.Insert(T<PrintingJob>(), _p.PrintingJobs, i => new Dictionary<string, object?>
        {
            ["Id"] = i,
            ["JobNumber"] = $"PJ-{i:D6}",
            ["Title"] = $"طباعة {i}",
            ["CustomerId"] = customers[i % customers.Count],
            ["Status"] = i % 5 == 0 ? "done" : "in_progress",
            ["QtyRequired"] = 100 + Mix(i, 21) % 5000,
            ["QtyPrinted"] = Mix(i, 22) % 5000,
            ["DefectQty"] = i % 7 == 0 ? Mix(i, 23) % 50 : 0,
            ["ColorsCount"] = 1 + i % 6,
            ["ScreensCount"] = 1 + i % 6,
            ["CreatedAt"] = new DateTime(2025, 1, 1),
            ["IsDeleted"] = false
        });

        _sql.Insert(T<PrintingQualityIssue>(), _p.QualityIssues, i => new Dictionary<string, object?>
        {
            ["Id"] = i,
            ["JobId"] = jobs[i % jobs.Count],
            ["IssueDate"] = Day(i, 2025),
            ["IssueType"] = IssueTypes[i % IssueTypes.Length],
            ["Qty"] = 1 + Mix(i, 24) % 300,
            ["ReprintQty"] = i % 3 == 0 ? Mix(i, 25) % 100 : 0,
            ["Cost"] = Math.Round(10m + Mix(i, 26) % 2000, 2),
            ["ReprintCost"] = i % 3 == 0 ? Math.Round(5m + Mix(i, 27) % 500, 2) : 0m,
            ["Reason"] = WasteReasons[i % WasteReasons.Length],
            ["Action"] = i % 2 == 0 ? "reprint" : "scrap"
        });

        _sql.Insert(T<Design>(), _p.Designs, i => new Dictionary<string, object?>
        {
            ["Id"] = i,
            ["Code"] = $"D-{i:D6}",
            ["Name"] = i % 3 == 0 ? $"Design {i}" : $"تصميم {i}",
            ["CustomerId"] = customers[i % customers.Count],
            ["Version"] = 1,
            ["WidthCm"] = 20m + Mix(i, 28) % 30,
            ["HeightCm"] = 20m + Mix(i, 29) % 30,
            ["ColorCount"] = 1 + i % 6,
            ["Placement"] = "صدر",
            ["FilePath"] = $"designs/{i}.png",
            ["OriginalFileName"] = $"{i}.png",
            ["ContentType"] = "image/png",
            ["FileSizeBytes"] = 1024L * (1 + Mix(i, 30) % 500),
            ["IsActive"] = true,
            ["CreatedAt"] = new DateTime(2025, 1, 1)
        });

        _sql.Insert(T<DesignUsage>(), _p.DesignUsages, i => new Dictionary<string, object?>
        {
            ["Id"] = i,
            ["DesignId"] = 1 + (i - 1) % _p.Designs,
            ["PrintingJobId"] = jobs[i % jobs.Count],
            ["Version"] = 1,
            ["UsedAt"] = new DateTime(2025, 1, 1)
        });

        _sql.Insert(T<DeliveryNote>(), _p.DeliveryNotes, i => new Dictionary<string, object?>
        {
            ["Id"] = i,
            ["DeliveryNumber"] = $"DN-{i:D6}",
            ["ProductionOrderId"] = orders[(i - 1) % orders.Count],
            ["DeliveryDate"] = Day(i, 2025),
            ["Qty"] = 10 + Mix(i, 31) % 500,
            ["Notes"] = "تسليم",
            ["CreatedAt"] = new DateTime(2025, 1, 1)
        });

        var statuses = new[] { "design", "printing", "pressing", "finishing", "done" };
        _sql.Insert(T<SublimationOrder>(), _p.SublimationOrders, i => new Dictionary<string, object?>
        {
            ["Id"] = i,
            ["OrderNumber"] = $"SB-{i:D6}",
            ["CustomerId"] = customers[i % customers.Count],
            ["Status"] = statuses[i % statuses.Length],
            ["OrderDate"] = Day(i, 2025),
            ["DueDate"] = Day(i, 2025).AddDays(10),
            ["CreatedAt"] = new DateTime(2025, 1, 1),
            ["IsDeleted"] = false,
            ["DesignName"] = $"تصميم سبليميشن {i}"
        });

        _sql.Insert(T<SublimationRoll>(), _p.SublimationRolls, i => new Dictionary<string, object?>
        {
            ["Id"] = i,
            ["RollNumber"] = $"R-{i:D4}",
            ["WidthCm"] = 60m + Mix(i, 32) % 100,
            ["MetresAvailable"] = 10m + Mix(i, 33) % 500,
            ["GramsPerSqm"] = 90m + Mix(i, 34) % 60,
            ["PricePerMetre"] = Math.Round(20m + Mix(i, 35) % 200, 2),
            ["Status"] = "available",
            ["IsDeleted"] = false
        });

        await Task.CompletedTask;
    }
}
