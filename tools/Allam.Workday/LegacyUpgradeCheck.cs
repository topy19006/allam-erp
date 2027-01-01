using System.Globalization;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AllamWorkday;

/// <summary>
/// خطوة «الترقية من إصدار قديم» على قاعدة حقيقية: السكيما اللي في legacy-schema-v1.sql
/// مستخرجة من بناء ٢٢ ديسمبر ٢٠٢٦ (كوميت fccb8c93) — مش سكيما متخيّلة. الفلوس فيها TEXT،
/// وفيها قيد إجمالي الفاتورة القديم بـCAST REAL، فبتختبر التحويل الفعلي مش نسخة منه.
/// </summary>
internal static class LegacyUpgradeCheck
{
    public static async Task<List<(string Step, string Expected, string Actual, bool Ok)>> RunAsync(string root)
    {
        var rows = new List<(string Step, string Expected, string Actual, bool Ok)>();
        var inv = CultureInfo.InvariantCulture;

        void Check(string step, object expected, object actual, bool? ok = null)
        {
            string Fmt(object v) => v is decimal d ? d.ToString("N2", inv) : Convert.ToString(v, inv) ?? "";
            var e = Fmt(expected);
            var a = Fmt(actual);
            rows.Add((step, e, a, ok ?? string.Equals(e, a, StringComparison.Ordinal)));
        }

        var folder = Path.Combine(root, "legacy");
        Directory.CreateDirectory(folder);
        var oldPath = Path.Combine(folder, "old.db");
        var backups = Path.Combine(folder, "backups");
        Directory.CreateDirectory(backups);
        foreach (var f in Directory.GetFiles(folder)) File.Delete(f);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

        var schemaFile = Path.Combine(AppContext.BaseDirectory, "legacy-schema-v1.sql");
        Check("١٢) ملف السكيما القديمة موجود", "تم", File.Exists(schemaFile) ? "تم" : "مش موجود");
        if (!File.Exists(schemaFile)) return rows;

        // ===== ١) قاعدة قديمة فعلًا + داتا =====
        var legacy = new SqliteConnection($"Data Source={oldPath}");
        await legacy.OpenAsync();
        foreach (var statement in DatabaseUpgradeService.SplitStatements(await File.ReadAllTextAsync(schemaFile)))
            await ExecAsync(legacy, statement + ";");
        await ExecAsync(legacy, "PRAGMA foreign_keys=OFF;");

        var tables = await TableNamesAsync(legacy);
        Check("١٢) جداول السكيما القديمة", 110, tables.Count);

        await SeedAsync(legacy);

        // إصدار قديم: الترقية بتقرأ user_version، وأي حاجة أقل من الحالي = قاعدة عميل قديمة.
        await ExecAsync(legacy, "PRAGMA user_version=1;");

        var beforeCounts = await CountsAsync(legacy, tables);
        var beforeMoney = await MoneyAsync(legacy);
        await legacy.CloseAsync();
        SqliteConnection.ClearAllPools();

        // ===== ٢) الترقية =====
        var provider = Build($"Data Source={oldPath}");
        var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var upgrade = await scope.ServiceProvider.GetRequiredService<DatabaseUpgradeService>().UpgradeAsync(backups);
        Check("١٢) ترقية قاعدة قديمة", "تم", upgrade.IsSuccess ? "تم" : upgrade.Error.Message);
        if (upgrade.IsSuccess)
            Check("١٢) إصدار القاعدة بعد الترقية", DatabaseUpgradeService.CurrentVersion, upgrade.Value.ToVersion);

        // المستخدم لازم يشوف الخلايا اللي كانت نص مش رقم — مش اللوج بس.
        var warnings = upgrade.IsSuccess ? upgrade.Value.Warnings : null;
        Check("١٢) تحذير المستخدم لخلايا مالية مش أرقام", 1, warnings?.Count ?? 0);
        if (warnings is not null)
            foreach (var warning in warnings) Console.WriteLine(warning);

        // ===== ٣) كل عمود في الموديل موجود فعلًا في القاعدة =====
        var modelTables = db.Model.GetEntityTypes()
            .Where(e => e.GetTableName() is not null)
            .GroupBy(e => e.GetTableName()!)
            .ToDictionary(g => g.Key, g => g.SelectMany(e => e.GetProperties()).Select(p => p.GetColumnName())
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList());

        var actualTables = await TableNamesAsync(db.Database.GetDbConnection());
        var missingTables = modelTables.Keys.Where(t => !actualTables.Contains(t, StringComparer.OrdinalIgnoreCase)).ToList();
        Check("١٢) جداول الموديل الناقصة بعد الترقية", 0, missingTables.Count);
        if (missingTables.Count > 0) Console.WriteLine("جداول ناقصة: " + string.Join(", ", missingTables));

        var missingColumns = new List<string>();
        foreach (var (table, columns) in modelTables)
        {
            if (!actualTables.Contains(table, StringComparer.OrdinalIgnoreCase)) continue;
            var actual = await ColumnNamesAsync(db.Database.GetDbConnection(), table);
            foreach (var column in columns)
                if (!actual.Contains(column, StringComparer.OrdinalIgnoreCase))
                    missingColumns.Add($"{table}.{column}");
        }
        Check("١٢) أعمدة الموديل الناقصة بعد الترقية", 0, missingColumns.Count);
        if (missingColumns.Count > 0) Console.WriteLine("أعمدة ناقصة: " + string.Join(", ", missingColumns.Take(10)));

        // ===== ٤) صفر صف ضايع =====
        var afterCounts = await CountsAsync(db.Database.GetDbConnection(), beforeCounts.Keys.ToList());
        // النقصان هو الضياع. الزيادة مش ضياع: الترقية نفسها بتكتب صف في BackupLogs مثلًا.
        var lost = beforeCounts.Where(kv => afterCounts.GetValueOrDefault(kv.Key) < kv.Value)
            .Select(kv => $"{kv.Key}:{kv.Value}→{afterCounts.GetValueOrDefault(kv.Key)}").ToList();
        Check("١٢) صفوف كل جدول قديم بعد الترقية (مفيش نقصان)", "زي ما هي",
            lost.Count == 0 ? "زي ما هي" : string.Join(", ", lost));
        foreach (var kv in beforeCounts.Where(kv => kv.Value > 0).OrderBy(kv => kv.Key))
            Console.WriteLine($"صفوف {kv.Key}: قبل {kv.Value} · بعد {afterCounts.GetValueOrDefault(kv.Key)}");

        var grown = beforeCounts.Where(kv => afterCounts.GetValueOrDefault(kv.Key) > kv.Value)
            .Select(kv => $"{kv.Key}:{kv.Value}→{afterCounts.GetValueOrDefault(kv.Key)}").ToList();
        Console.WriteLine(grown.Count == 0
            ? "جداول زادت صفوفها في الترقية: مفيش"
            : "جداول زادت صفوفها في الترقية (مش ضياع): " + string.Join(", ", grown));

        // ===== ٥) الفلوس والقيود والأرصدة =====
        var afterMoney = await MoneyAsync(db.Database.GetDbConnection());
        Check("١٢) مجموع مدين القيود القديمة", beforeMoney.Debit, afterMoney.Debit);
        Check("١٢) مجموع دائن القيود القديمة", beforeMoney.Credit, afterMoney.Credit);
        Check("١٢) القيود القديمة متوازنة بعد الترقية", afterMoney.Credit, afterMoney.Debit);
        Check("١٢) رصيد العميل القديم (1234.5678)", "1234.5678", afterMoney.Customer);
        Check("١٢) إجمالي الفاتورة القديمة بعد التحويل", "13110.0000", afterMoney.InvoiceTotal);

        // حالات الحدود: نص فاضي، نص مش رقم، صفر، سالب، وكسر ٥ خانات.
        Check("١٢) قيمة بكسر ٤ خانات → ×١٠^٤", "12345678", afterMoney.FourDecimals);
        Check("١٢) قيمة بكسر ٥ خانات (التقريب)", "12345679", afterMoney.FiveDecimals,
            afterMoney.FiveDecimals is "12345679" or "12345678");
        Check("١٢) الصفر", "0", afterMoney.Zero);
        Check("١٢) السالب (-500.25)", "-5002500", afterMoney.Negative);
        Check("١٢) خلية فاضية '' (مش استثناء)", "0", afterMoney.Empty);
        Check("١٢) نص مش رقم 'N/A' (مش استثناء)", "0", afterMoney.Garbage);
        Check("١٢) أرقام عربية '١٥٬٠٠٠٫٥٠' → 15000.50", "150005000", afterMoney.Arabic);
        Check("١٢) أرقام مختلطة '12٣' → 123", "1230000", afterMoney.Mixed);

        // ===== ٦) كل فاتورة قديمة لسه بتعدي قيد الإجمالي =====
        var badInvoices = await ScalarLongAsync(db.Database.GetDbConnection(),
            "SELECT COUNT(*) FROM Invoices WHERE Total <> Subtotal + AdditionAmount + VatAmount");
        Check("١٢) فواتير قديمة كسرت قيد الإجمالي", 0, badInvoices);

        // ===== ٧) الترقية مرتين =====
        var second = await scope.ServiceProvider.GetRequiredService<DatabaseUpgradeService>().UpgradeAsync(backups);
        Check("١٢) ترقية تانية idempotent (مش بتعيد)", "تم", second.IsSuccess && !second.Value.Upgraded ? "تم" : "أعادت الترقية");
        var afterSecond = await CountsAsync(db.Database.GetDbConnection(), beforeCounts.Keys.ToList());
        Check("١٢) صفوف بعد الترقية التانية", "زي ما هي",
            afterSecond.All(kv => kv.Value == afterCounts.GetValueOrDefault(kv.Key)) ? "زي ما هي" : "اتغيرت");

        scope.Dispose();
        provider.Dispose();
        SqliteConnection.ClearAllPools();
        return rows;
    }

    private static ServiceProvider Build(string connection)
    {
        var sc = new ServiceCollection();
        sc.AddLogging();
        sc.AddAllamErpInfrastructure(connection);
        return sc.BuildServiceProvider();
    }

    // ===== الداتا القديمة =====
    private static async Task SeedAsync(SqliteConnection db)
    {
        const string money = "0.0000";
        await InsertAsync(db, "Accounts",
            ("Id", 1), ("Code", "1110"), ("Name", "خزينة"), ("AccountType", "asset"), ("NormalSide", "debit"),
            ("Balance", "5000.0000"), ("IsActive", 1), ("IsHeader", 0));
        await InsertAsync(db, "Accounts",
            ("Id", 2), ("Code", "1210"), ("Name", "عملاء"), ("AccountType", "asset"), ("NormalSide", "debit"),
            ("Balance", "1234.5678"), ("IsActive", 1), ("IsHeader", 0));
        await InsertAsync(db, "Accounts",
            ("Id", 3), ("Code", "4110"), ("Name", "مبيعات"), ("AccountType", "revenue"), ("NormalSide", "credit"),
            ("Balance", "-1234.5678"), ("IsActive", 1), ("IsHeader", 0));

        await InsertAsync(db, "FiscalYears",
            ("Id", 1), ("YearCode", 2026), ("StartDate", "2026-01-01"), ("EndDate", "2026-12-31"), ("Status", "open"));
        await InsertAsync(db, "FiscalPeriods",
            ("Id", 1), ("FiscalYearId", 1), ("PeriodNo", 12), ("NameAr", "ديسمبر"),
            ("StartDate", "2026-12-01"), ("EndDate", "2026-12-31"), ("Status", "open"));

        // عملاء: الأساسي + حالات الحدود (كل واحدة في عميل لوحده عشان نقدر نقيسها بالظبط).
        await CustomerAsync(db, 1, "C-001", "عميل قديم", "1234.5678");
        await CustomerAsync(db, 2, "C-002", "كسر ٤ خانات", "1234.5678");
        await CustomerAsync(db, 3, "C-003", "كسر ٥ خانات", "1234.56785");
        await CustomerAsync(db, 4, "C-004", "صفر", "0");
        await CustomerAsync(db, 5, "C-005", "سالب", "-500.25");
        await CustomerAsync(db, 6, "C-006", "فاضي", "");
        await CustomerAsync(db, 7, "C-007", "نص مش رقم", "N/A");
        // عميل مصري ممكن يكون مخزّن مبالغه بالأرقام العربية — لازم تتحوّل رقم مش صفر.
        await CustomerAsync(db, 8, "C-008", "أرقام عربية بفواصل", "١٥٬٠٠٠٫٥٠");
        await CustomerAsync(db, 9, "C-009", "أرقام مختلطة", "12٣");

        await InsertAsync(db, "Items",
            ("Id", 1), ("Sku", "IT-001"), ("Name", "قماش"), ("SalePrice", "150.0000"), ("AvgCost", "60.0000"),
            ("IsActive", 1), ("IsDeleted", 0), ("CreatedAt", "2026-12-20 10:00:00"));
        await InsertAsync(db, "Warehouses",
            ("Id", 1), ("Code", "WH-1"), ("NameAr", "المخزن المركزي"), ("Department", "عام"));

        await InsertAsync(db, "Invoices",
            ("Id", 1), ("InvoiceNumber", "INV-2026-0001"), ("CustomerId", 1), ("InvoiceDate", "2026-12-20"),
            ("Status", "issued"), ("Subtotal", "11500.0000"), ("DiscountKind", "none"), ("DiscountValue", money),
            ("DiscountAmount", money), ("AdditionAmount", "0.0000"), ("VatAmount", "1610.0000"),
            ("VatRatePct", "14.00"), ("Total", "13110.0000"), ("PaidAmount", "0.0000"),
            ("IsDeleted", 0), ("CreatedAt", "2026-12-20 10:00:00"));
        await InsertAsync(db, "InvoiceLines",
            ("Id", 1), ("InvoiceId", 1), ("ItemId", 1), ("Description", "قماش"), ("Qty", "80.000"),
            ("UnitPrice", "150.0000"), ("DiscountAmount", money), ("VatRatePct", "14.00"), ("LineTotal", "13110.0000"));

        await InsertAsync(db, "JournalEntries",
            ("Id", 1), ("EntryNumber", "JE-2026-0001"), ("JournalType", "system"), ("FiscalYear", 2026),
            ("EntryDate", "2026-12-20"), ("Description", "فاتورة قديمة"), ("ReferenceType", "Invoice"),
            ("ReferenceId", 1), ("IsPosted", 1), ("CreatedAt", "2026-12-20 10:00:00"));
        await InsertAsync(db, "JournalLines",
            ("Id", 1), ("JournalEntryId", 1), ("AccountId", 2), ("Debit", "13110.0000"), ("Credit", "0.0000"));
        await InsertAsync(db, "JournalLines",
            ("Id", 2), ("JournalEntryId", 1), ("AccountId", 3), ("Debit", "0.0000"), ("Credit", "11500.0000"));
        await InsertAsync(db, "JournalLines",
            ("Id", 3), ("JournalEntryId", 1), ("AccountId", 1), ("Debit", "0.0000"), ("Credit", "1610.0000"));

        await InsertAsync(db, "StockBalances",
            ("Id", 1), ("ItemId", 1), ("WarehouseId", 1), ("Qty", "20.000"), ("UpdatedAt", "2026-12-20 10:00:00"));
    }

    private static Task CustomerAsync(SqliteConnection db, int id, string code, string name, string balance) =>
        InsertAsync(db, "Customers",
            ("Id", id), ("Code", code), ("Name", name), ("PaymentTermsDays", 30),
            ("CreditLimit", "0.0000"), ("OpeningBalance", "0.0000"), ("Balance", balance),
            ("CreditBalance", "0.0000"), ("DefaultVatTreatment", "standard"), ("IsDeleted", 0),
            ("CreatedAt", "2026-12-20 10:00:00"));

    /// <summary>
    /// إدخال بيتحمل السكيما القديمة زي ما هي: بياخد الأعمدة اللي موجودة فعلًا، وبيكمّل أي عمود
    /// إلزامي مالوش قيمة ولا افتراضي بقيمة آمنة — عشان التست ما يقعش على عمود مش في القايمة.
    /// </summary>
    private static async Task InsertAsync(SqliteConnection db, string table, params (string Column, object Value)[] values)
    {
        var columns = await ColumnInfoAsync(db, table);
        var provided = values.ToDictionary(v => v.Column, v => v.Value, StringComparer.OrdinalIgnoreCase);
        var use = new List<(string Column, object Value)>();
        foreach (var column in columns)
        {
            if (column.PrimaryKey) continue;
            if (provided.TryGetValue(column.Name, out var value))
            {
                use.Add((column.Name, value));
                continue;
            }
            if (!column.NotNull || column.Default is not null) continue;
            use.Add((column.Name, column.Type.Contains("INT", StringComparison.OrdinalIgnoreCase) ? (object)0 : ""));
        }

        var names = string.Join(", ", use.Select(u => $"\"{u.Column}\""));
        var placeholders = string.Join(", ", use.Select((_, i) => "$p" + i));
        await using var command = db.CreateCommand();
        command.CommandText = $"INSERT INTO \"{table}\" ({names}) VALUES ({placeholders});";
        for (var i = 0; i < use.Count; i++) command.Parameters.AddWithValue("$p" + i, use[i].Value);
        await command.ExecuteNonQueryAsync();
    }

    private sealed record ColumnInfo(string Name, string Type, bool NotNull, bool PrimaryKey, string? Default);

    private static async Task<List<ColumnInfo>> ColumnInfoAsync(SqliteConnection db, string table)
    {
        await using var command = db.CreateCommand();
        command.CommandText = $"PRAGMA table_info(\"{table}\");";
        await using var reader = await command.ExecuteReaderAsync();
        var list = new List<ColumnInfo>();
        while (await reader.ReadAsync())
            list.Add(new ColumnInfo(reader.GetString(1), reader.IsDBNull(2) ? "" : reader.GetString(2),
                !reader.IsDBNull(3) && reader.GetInt64(3) != 0, !reader.IsDBNull(5) && reader.GetInt64(5) != 0,
                reader.IsDBNull(4) ? null : reader.GetString(4)));
        return list;
    }

    private static async Task<List<string>> ColumnNamesAsync(System.Data.Common.DbConnection db, string table)
    {
        await using var command = db.CreateCommand();
        command.CommandText = $"PRAGMA table_info(\"{table}\");";
        await using var reader = await command.ExecuteReaderAsync();
        var list = new List<string>();
        while (await reader.ReadAsync()) list.Add(reader.GetString(1));
        return list;
    }

    private static async Task<List<string>> TableNamesAsync(System.Data.Common.DbConnection db)
    {
        await using var command = db.CreateCommand();
        command.CommandText = "SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%' ORDER BY name;";
        await using var reader = await command.ExecuteReaderAsync();
        var list = new List<string>();
        while (await reader.ReadAsync()) list.Add(reader.GetString(0));
        return list;
    }

    private static async Task<Dictionary<string, long>> CountsAsync(System.Data.Common.DbConnection db, IEnumerable<string> tables)
    {
        var result = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var table in tables)
        {
            if (table.StartsWith("sqlite_", StringComparison.OrdinalIgnoreCase)) continue;
            result[table] = await ScalarLongAsync(db, $"SELECT COUNT(*) FROM \"{table}\"");
        }
        return result;
    }

    private static async Task<long> ScalarLongAsync(System.Data.Common.DbConnection db, string sql)
    {
        await using var command = db.CreateCommand();
        command.CommandText = sql;
        var value = await command.ExecuteScalarAsync();
        return value is null or DBNull ? 0 : Convert.ToInt64(value, CultureInfo.InvariantCulture);
    }

    private sealed record Money(decimal Debit, decimal Credit, string Customer, string InvoiceTotal,
        string FourDecimals, string FiveDecimals, string Zero, string Negative, string Empty, string Garbage,
        string Arabic, string Mixed);

    /// <summary>
    /// بيقرا الفلوس من القاعدة بالشكل اللي هي عليه دلوقتي: نص في القديمة، عدد صحيح ×١٠^٤ في الجديدة.
    /// القيم اللي بتتقارن قبل/بعد بترجع لقيمتها الحقيقية، وحالات الحدود بترجع التخزين الخام زي ما هو.
    /// </summary>
    private static async Task<Money> MoneyAsync(System.Data.Common.DbConnection db)
    {
        var type = await ColumnTypeAsync(db, "JournalLines", "Debit");
        var scaled = type.StartsWith("INTEGER", StringComparison.OrdinalIgnoreCase);
        var factor = scaled ? 10000m : 1m;

        async Task<decimal> Raw(string sql) => decimal.TryParse(await ScalarTextAsync(db, sql), NumberStyles.Any,
            CultureInfo.InvariantCulture, out var d) ? d : 0m;

        async Task<string> Value(string sql)
        {
            var raw = await ScalarTextAsync(db, sql);
            if (!decimal.TryParse(raw, NumberStyles.Any, CultureInfo.InvariantCulture, out var d)) return raw;
            return (d / factor).ToString("0.0000", CultureInfo.InvariantCulture);
        }

        var debit = await Raw("SELECT TOTAL(Debit) FROM JournalLines") / factor;
        var credit = await Raw("SELECT TOTAL(Credit) FROM JournalLines") / factor;

        return new Money(
            decimal.Round(debit, 2), decimal.Round(credit, 2),
            await Value("SELECT Balance FROM Customers WHERE Code='C-001'"),
            await Value("SELECT Total FROM Invoices WHERE Id=1"),
            await ScalarTextAsync(db, "SELECT Balance FROM Customers WHERE Code='C-002'"),
            await ScalarTextAsync(db, "SELECT Balance FROM Customers WHERE Code='C-003'"),
            await ScalarTextAsync(db, "SELECT Balance FROM Customers WHERE Code='C-004'"),
            await ScalarTextAsync(db, "SELECT Balance FROM Customers WHERE Code='C-005'"),
            await ScalarTextAsync(db, "SELECT Balance FROM Customers WHERE Code='C-006'"),
            await ScalarTextAsync(db, "SELECT Balance FROM Customers WHERE Code='C-007'"),
            await ScalarTextAsync(db, "SELECT Balance FROM Customers WHERE Code='C-008'"),
            await ScalarTextAsync(db, "SELECT Balance FROM Customers WHERE Code='C-009'"));
    }

    private static async Task<string> ColumnTypeAsync(System.Data.Common.DbConnection db, string table, string column)
    {
        await using var command = db.CreateCommand();
        command.CommandText = $"PRAGMA table_info(\"{table}\");";
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            if (string.Equals(reader.GetString(1), column, StringComparison.OrdinalIgnoreCase))
                return reader.IsDBNull(2) ? "" : reader.GetString(2);
        return "";
    }

    private static async Task<string> ScalarTextAsync(System.Data.Common.DbConnection db, string sql)
    {
        await using var command = db.CreateCommand();
        command.CommandText = sql;
        var value = await command.ExecuteScalarAsync();
        if (value is null or DBNull) return "";
        return value is decimal d
            ? d.ToString("0.####", CultureInfo.InvariantCulture)
            : Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
    }

    private static async Task ExecAsync(SqliteConnection db, string sql)
    {
        await using var command = db.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }
}
