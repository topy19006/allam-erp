using System.Globalization;
using System.Diagnostics;
using AllamErp.Application.Abstractions;
using AllamErp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Persistence;

/// <summary>قياس فهرس واحد: قبل وبعد (بند ٧٣).</summary>
public sealed record IndexMeasure(string Probe, double BeforeMs, double AfterMs)
{
    public double SavedMs => Math.Round(BeforeMs - AfterMs, 2);

    public string Summary => $"{Probe}: {(BeforeMs).ToString("N2", CultureInfo.InvariantCulture)}ms ← {(AfterMs).ToString("N2", CultureInfo.InvariantCulture)}ms (توفير {(SavedMs).ToString("N2", CultureInfo.InvariantCulture)}ms)";
}

/// <summary>
/// فهارس الأداء (بند ٧٣ و٨٩): بتتأكد إن الفهارس المركبة موجودة على أي قاعدة (حتى قاعدة قديمة
/// اتعملت قبل الفهارس)، وبتقيس زمن استعلامات التقارير قبل وبعد عشان الفرق يبقى رقم مش رأي.
/// </summary>
public sealed class DatabaseIndexService
{
    /// <summary>الفهارس المركبة المطلوبة — الأسماء نفسها اللي EF بيولّدها من الموديل.</summary>
    public static readonly (string Name, string Table, string[] Columns)[] Indexes =
    {
        ("IX_Invoices_InvoiceDate_CustomerId", "Invoices", new[] { "InvoiceDate", "CustomerId" }),
        ("IX_Invoices_Status_InvoiceDate", "Invoices", new[] { "Status", "InvoiceDate" }),
        ("IX_Invoices_CustomerId_Status_InvoiceDate", "Invoices", new[] { "CustomerId", "Status", "InvoiceDate" }),
        ("IX_InvoicePayments_PaymentDate_InvoiceId", "InvoicePayments", new[] { "PaymentDate", "InvoiceId" }),
        ("IX_JournalEntries_EntryDate_IsPosted", "JournalEntries", new[] { "EntryDate", "IsPosted" }),
        ("IX_JournalEntries_EntryDate_JournalType", "JournalEntries", new[] { "EntryDate", "JournalType" }),
        ("IX_Vouchers_VoucherDate_CashBoxId", "Vouchers", new[] { "VoucherDate", "CashBoxId" }),
        ("IX_Vouchers_VoucherType_VoucherDate", "Vouchers", new[] { "VoucherType", "VoucherDate" }),
        ("IX_StockMovements_WarehouseId_CreatedAt", "StockMovements", new[] { "WarehouseId", "CreatedAt" }),
        ("IX_StockMovements_CreatedAt_ItemId", "StockMovements", new[] { "CreatedAt", "ItemId" }),
        ("IX_PurchaseOrders_OrderDate_SupplierId", "PurchaseOrders", new[] { "OrderDate", "SupplierId" }),
        ("IX_PurchaseOrders_Status_ExpectedDate", "PurchaseOrders", new[] { "Status", "ExpectedDate" }),
        ("IX_Expenses_ExpenseDate_CashBoxId", "Expenses", new[] { "ExpenseDate", "CashBoxId" }),
        ("IX_Cheques_DueDate_Status", "Cheques", new[] { "DueDate", "Status" }),
        ("IX_ProductionOrders_CustomerId_OrderDate", "ProductionOrders", new[] { "CustomerId", "OrderDate" }),
        ("IX_DocSequences_Year_DocType", "DocSequences", new[] { "Year", "DocType" }),
        ("IX_Warehouses_BranchId", "Warehouses", new[] { "BranchId" }),
        ("IX_CashBoxes_BranchId", "CashBoxes", new[] { "BranchId" })
    };

    /// <summary>
    /// فهارس مراجعة الموديل (٢٥ ديسمبر ٢٠٢٦). القاعدة اللي عند العميل اتعملت بـEnsureCreated،
    /// فالـmigration لوحده مش بيوصلها — دي نفس طريقة باقي الفهارس في الملف: تتأكد عند الإقلاع.
    /// الأسماء هي نفسها اللي EF بيولّدها من الموديل (AppDbContextIndexes.HotPathIndexes).
    /// </summary>
    public static readonly (string Name, string Table, string[] Columns)[] HotPathIndexes =
        AppDbContextIndexes.HotPathIndexes;

    /// <summary>الاستعلامات اللي بنقيس عليها — نفس شكل استعلامات التقارير (تاريخ + طرف/حالة).</summary>
    private static readonly (string Probe, string Sql)[] Probes =
    {
        ("فواتير بالفترة والعميل",
            "SELECT COUNT(*) FROM \"Invoices\" WHERE \"InvoiceDate\" >= '2025-01-01' AND \"CustomerId\" = 7"),
        ("حركة مخزن بالمخزن والفترة",
            "SELECT COUNT(*) FROM \"StockMovements\" WHERE \"WarehouseId\" = 1 AND \"CreatedAt\" >= '2026-01-01'"),
        ("قيود مرحّلة بالفترة",
            "SELECT COUNT(*) FROM \"JournalEntries\" WHERE \"EntryDate\" >= '2026-01-01' AND \"IsPosted\" = 1")
    };

    private readonly AppDbContext _db;
    private readonly IPerformanceMonitor _monitor;

    public DatabaseIndexService(AppDbContext db, IPerformanceMonitor monitor)
    {
        _db = db;
        _monitor = monitor;
    }

    /// <summary>إنشاء الفهارس الناقصة — آمن يتنفذ كل إقلاع.</summary>
    public async Task<int> EnsureAsync(CancellationToken cancellationToken = default)
    {
        var created = 0;
        var sqlite = _db.Database.IsSqlite();

        foreach (var index in Indexes.Concat(HotPathIndexes))
        {
            if (await ExistsAsync(index.Name, cancellationToken)) continue;

            var columns = string.Join(", ", index.Columns.Select(c => sqlite ? $"\"{c}\"" : $"[{c}]"));
            var table = sqlite ? $"\"{index.Table}\"" : $"[{index.Table}]";
            var sql = sqlite
                ? $"CREATE INDEX IF NOT EXISTS \"{index.Name}\" ON {table} ({columns})"
                : $"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = '{index.Name}') " +
                  $"CREATE INDEX [{index.Name}] ON {table} ({columns})";

            try
            {
                await _db.Database.ExecuteSqlRawAsync(sql, cancellationToken);
                created++;
            }
            catch (Exception)
            {
                // فهرس واحد فاشل (عمود مش موجود في قاعدة قديمة) مش يوقف الإقلاع
            }
        }

        return created;
    }

    public async Task<bool> ExistsAsync(string name, CancellationToken cancellationToken = default)
    {
        await using var command = _db.Database.GetDbConnection().CreateCommand();
        command.CommandText = _db.Database.IsSqlite()
            ? "SELECT COUNT(*) FROM sqlite_master WHERE type = 'index' AND name = $name"
            : "SELECT COUNT(*) FROM sys.indexes WHERE name = @name";

        var parameter = command.CreateParameter();
        parameter.ParameterName = _db.Database.IsSqlite() ? "$name" : "@name";
        parameter.Value = name;
        command.Parameters.Add(parameter);

        if (command.Connection?.State != System.Data.ConnectionState.Open)
            await command.Connection!.OpenAsync(cancellationToken);

        var result = await command.ExecuteScalarAsync(cancellationToken);
        return Convert.ToInt64(result, System.Globalization.CultureInfo.InvariantCulture) > 0;
    }

    /// <summary>
    /// قياس قبل/بعد: بيقيس الاستعلامات، بعدين يشيل الفهارس ويقيس تاني، وبعدين يرجعها ويقيس —
    /// الفرق بيطلع في تقرير الأداء وفي الاختبار.
    /// </summary>
    public async Task<IReadOnlyList<IndexMeasure>> BenchmarkAsync(CancellationToken cancellationToken = default)
    {
        var withIndexes = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var probe in Probes) withIndexes[probe.Probe] = await MeasureAsync(probe.Sql, cancellationToken);

        await DropAsync(cancellationToken);

        var withoutIndexes = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var probe in Probes) withoutIndexes[probe.Probe] = await MeasureAsync(probe.Sql, cancellationToken);

        await EnsureAsync(cancellationToken);

        return Probes.Select(probe => new IndexMeasure(probe.Probe,
            Math.Round(withoutIndexes[probe.Probe], 2), Math.Round(withIndexes[probe.Probe], 2))).ToList();
    }

    private async Task DropAsync(CancellationToken cancellationToken)
    {
        var sqlite = _db.Database.IsSqlite();
        foreach (var index in Indexes)
        {
            var sql = sqlite ? $"DROP INDEX IF EXISTS \"{index.Name}\"" : $"DROP INDEX IF EXISTS [{index.Name}] ON [{index.Table}]";
            try
            {
                await _db.Database.ExecuteSqlRawAsync(sql, cancellationToken);
            }
            catch (Exception)
            {
                // قاعدة مفيهاش الفهرس أصلاً
            }
        }
    }

    private async Task<double> MeasureAsync(string sql, CancellationToken cancellationToken)
    {
        const int runs = 3;
        var total = 0d;

        await using var command = _db.Database.GetDbConnection().CreateCommand();
        command.CommandText = sql;
        if (command.Connection?.State != System.Data.ConnectionState.Open)
            await command.Connection!.OpenAsync(cancellationToken);

        for (var i = 0; i < runs; i++)
        {
            var watch = Stopwatch.StartNew();
            await command.ExecuteScalarAsync(cancellationToken);
            watch.Stop();
            total += watch.Elapsed.TotalMilliseconds;
            _monitor.RecordQuery(sql, watch.Elapsed.TotalMilliseconds);
        }

        return total / runs;
    }
}
