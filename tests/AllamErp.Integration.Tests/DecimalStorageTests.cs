using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;

namespace AllamErp.Integration.Tests;

/// <summary>
/// الأعمدة العشرية على SQLite بقت عدد صحيح بوحدة ١٠^-٤ (٤ خانات). الاختبارات دي بتثبت تلات حاجات:
/// القيمة بترجع زي ما هي (مش قريبة)، ومجاميع SQL بتساوي الجمع العشري الدقيق لحد القرش،
/// والقيمة اللي أكبر من مدى التخزين بتترفض برسالة مفهومة مش بفيض.
/// </summary>
public sealed class DecimalStorageTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"allam-dec-{Guid.NewGuid():N}");
    private readonly List<ServiceProvider> _providers = new();

    public DecimalStorageTests(ITestOutputHelper output)
    {
        _out = output;
        Directory.CreateDirectory(_folder);
    }

    public void Dispose()
    {
        foreach (var provider in _providers) provider.Dispose();
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private (IServiceScope Scope, AppDbContext Db) BuildApp(string name)
    {
        var path = Path.Combine(_folder, name + ".db");
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={path}");
        var provider = services.BuildServiceProvider();
        _providers.Add(provider);
        var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Database.EnsureCreated();
        var user = scope.ServiceProvider.GetRequiredService<ICurrentUser>();
        user.SignIn(new SessionUser
        {
            UserId = 1,
            UserName = "admin",
            RoleName = "مدير النظام",
            CanViewCost = true,
            Permissions = typeof(Modules).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
                .Where(f => f.FieldType == typeof(string))
                .Select(f => (string)f.GetValue(null)!)
                .ToDictionary(m => m, _ => new ModulePermission(true, true, true, true))
        });
        return (scope, db);
    }


    /// <summary>يعيد بناء جدول بأعمدة عشرية من نوع TEXT — الشكل اللي القواعد القديمة كانت عليه.</summary>
    private static async Task RewriteTableAsTextAsync(AppDbContext db, string table, List<string> decimalColumns)
    {
        var script = db.Database.GenerateCreateScript();
        var start = script.IndexOf($"CREATE TABLE \"{table}\"", StringComparison.Ordinal);
        var end = script.IndexOf(");", start, StringComparison.Ordinal);
        var ddl = script[start..(end + 2)];
        foreach (var column in decimalColumns)
            ddl = ddl.Replace($"\"{column}\" INTEGER", $"\"{column}\" TEXT");
        var rebuilt = ddl.Replace($"CREATE TABLE \"{table}\"", $"CREATE TABLE \"{table}_old\"", StringComparison.Ordinal);

        await using var connection = new SqliteConnection(db.Database.GetDbConnection().ConnectionString);
        await connection.OpenAsync();
        await using (var pragma = connection.CreateCommand())
        {
            pragma.CommandText = "PRAGMA foreign_keys=OFF; PRAGMA ignore_check_constraints=ON;";
            await pragma.ExecuteNonQueryAsync();
        }

        var columns = new List<string>();
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = $"SELECT name FROM pragma_table_info('{table}')";
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync()) columns.Add(reader.GetString(0));
        }

        var selectList = string.Join(", ", columns.Select(c => decimalColumns.Contains(c, StringComparer.OrdinalIgnoreCase)
            ? $"printf('%.4f', \"{c}\" / 10000.0) AS \"{c}\""
            : $"\"{c}\""));
        var columnList = string.Join(", ", columns.Select(c => $"\"{c}\""));

        await using (var command = connection.CreateCommand())
        {
            command.CommandText = $"""
                DROP TABLE IF EXISTS "{table}_old";
                {rebuilt};
                INSERT INTO "{table}_old" ({columnList}) SELECT {selectList} FROM "{table}";
                DROP TABLE "{table}";
                ALTER TABLE "{table}_old" RENAME TO "{table}";
                """;
            await command.ExecuteNonQueryAsync();
        }
        foreach (var index in ExtractIndexes(script, table))
        {
            await using var command = connection.CreateCommand();
            command.CommandText = index;
            await command.ExecuteNonQueryAsync();
        }
    }

    private static IEnumerable<string> ExtractIndexes(string script, string table) =>
        script.Split('\n').Select(l => l.Trim())
            .Where(l => l.StartsWith("CREATE INDEX", StringComparison.OrdinalIgnoreCase) &&
                        l.Contains($"\"{table}\"", StringComparison.Ordinal))
            .Select(l => l.TrimEnd(';') + ";");

    [Fact]
    public async Task Money_round_trips_at_four_decimals_without_drift()
    {
        var (_, db) = BuildApp("roundtrip");
        var item = new Item
        {
            Sku = "SKU-DEC", Name = "صنف كسور", BaseUnit = "قطعة",
            SalePrice = 1234.5678m, AvgCost = 0.0001m, MinQty = 0m, IsActive = true, CreatedAt = DateTime.UtcNow
        };
        db.Items.Add(item);
        var warehouse = new Warehouse { Code = "W-DEC", NameAr = "مخزن كسور" };
        db.Warehouses.Add(warehouse);
        await db.SaveChangesAsync();
        db.StockBalances.Add(new StockBalance { ItemId = item.Id, WarehouseId = warehouse.Id, Qty = 3.3333m, AvgCost = 987654.4321m, UpdatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();

        var back = await db.Items.AsNoTracking().FirstAsync(x => x.Sku == "SKU-DEC");
        var balance = await db.StockBalances.AsNoTracking().FirstAsync(x => x.ItemId == item.Id);
        _out.WriteLine($"سعر البيع رجع {back.SalePrice}، المتوسط {back.AvgCost}، الرصيد {balance.Qty}، متوسط المخزن {balance.AvgCost}");

        back.SalePrice.Should().Be(1234.5678m);
        back.AvgCost.Should().Be(0.0001m);
        balance.Qty.Should().Be(3.3333m);
        balance.AvgCost.Should().Be(987654.4321m);
    }

    [Fact]
    public async Task Sql_totals_match_the_exact_decimal_sum_to_the_piaster()
    {
        var (_, db) = BuildApp("sums");
        var item = new Item { Sku = "SKU-SUM", Name = "صنف مجموع", BaseUnit = "قطعة", SalePrice = 1m, AvgCost = 1m, IsActive = true, CreatedAt = DateTime.UtcNow };
        db.Items.Add(item);
        // رصيد المخزن مفتاحه (الصنف، المخزن)، فكل صف محتاج مخزنه — بنزرع ٥٠٠ مخزن مرة واحدة.
        var sumWarehouses = new List<Warehouse>();
        for (var i = 1; i <= 500; i++)
        {
            var w = new Warehouse { Code = $"W-SUM-{i:D3}", NameAr = "مخزن مجموع" };
            db.Warehouses.Add(w);
            sumWarehouses.Add(w);
        }
        await db.SaveChangesAsync();

        // أرقام مش «نضيفة»: كسور متكررة وأرقام كبيرة، والحساب المرجعي في C# بالـdecimal.
        var rnd = new Random(20261230);
        var rows = new List<(decimal Qty, decimal Cost)>();
        for (var i = 0; i < 500; i++)
        {
            var qty = RoundingPolicy.Quantity((decimal)(rnd.NextDouble() * 1000 + 0.0001));
            var cost = RoundingPolicy.Money((decimal)(rnd.NextDouble() * 5000 + 0.0001));
            rows.Add((qty, cost));
            db.StockBalances.Add(new StockBalance { ItemId = item.Id, WarehouseId = sumWarehouses[i].Id, Qty = qty, AvgCost = cost, UpdatedAt = DateTime.UtcNow });
        }
        await db.SaveChangesAsync();

        var exactQty = rows.Sum(r => r.Qty);
        var exactValue = rows.Sum(r => RoundingPolicy.Money(r.Qty * r.Cost));

        // نفس الشكل اللي الخدمة بتستخدمه: كل عامل ÷١٠^٤ جوه SQL، والجمع في القاعدة.
        var sqlQty = await db.StockBalances.Where(b => b.ItemId == item.Id).SumAsync(b => (double)b.Qty) / 10000.0;
        var sqlValue = await db.StockBalances.Where(b => b.ItemId == item.Id)
            .Select(b => ((double)b.Qty / 10000.0) * ((double)b.AvgCost / 10000.0))
            .SumAsync();
        var roundedSqlValue = RoundingPolicy.Money((decimal)sqlValue);

        _out.WriteLine($"كمية: C# {exactQty} / SQL {(decimal)sqlQty}");
        _out.WriteLine($"قيمة: C# {exactValue} / SQL {roundedSqlValue} (خام {sqlValue:R})");

        ((decimal)sqlQty).Should().Be(exactQty, "جمع الكميات لازم يطابق الجمع العشري بالظبط");
        Math.Abs(roundedSqlValue - exactValue).Should().BeLessThan(0.01m, "فرق القيمة لازم يفضل أقل من قرش");
    }

    [Fact]
    public async Task Amount_beyond_storage_range_is_rejected_with_a_clear_message()
    {
        var (scope, db) = BuildApp("range");
        var supplier = new Supplier { Code = "SUP-R", Name = "مورد", CreatedAt = DateTime.UtcNow };
        var warehouse = new Warehouse { Code = "W-R", NameAr = "مخزن", Kind = WarehouseKinds.Central };
        var item = new Item { Sku = "SKU-R", Name = "صنف", BaseUnit = "قطعة", SalePrice = 1m, AvgCost = 1m, IsActive = true, CreatedAt = DateTime.UtcNow };
        db.AddRange(supplier, warehouse, item);
        await db.SaveChangesAsync();

        var inventory = scope.ServiceProvider.GetRequiredService<InventoryService>();
        var result = await inventory.ReceiveAsync(new ReceiptRequest(supplier.Id, warehouse.Id, DateOnly.FromDateTime(DateTime.Today), 0m,
            new[] { new ReceiptLineRequest(item.Id, 1_000_000_000_000m, 1_000_000_000_000m, 0m, 1_000_000_000_000m) }));

        _out.WriteLine($"نتيجة الاستلام الضخم: failure={result.IsFailure} رسالة={result.Error?.Message}");
        result.IsFailure.Should().BeTrue();
        result.Error!.Message.Should().Contain("أكبر من أقصى رقم");
    }

    [Fact]
    public async Task Upgrade_converts_text_columns_and_keeps_every_total()
    {
        var (scope, db) = BuildApp("migrate");
        var customer = new Customer { Code = "C-MIG", Name = "عميل ترقية" };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();

        var invoices = new List<Invoice>();
        for (var i = 0; i < 25; i++)
        {
            var invoice = new Invoice
            {
                InvoiceNumber = $"INV-MIG-{i}", CustomerId = customer.Id,
                InvoiceDate = new DateOnly(2026, 1, 1 + (i % 28)),
                Subtotal = 1000.1234m + i, AdditionAmount = 0.0001m * i, VatAmount = 140.0173m, Total = 1140.1408m + i + 0.0001m * i,
                Status = "posted", CreatedAt = DateTime.UtcNow
            };
            invoices.Add(invoice);
            db.Invoices.Add(invoice);
        }
        await db.SaveChangesAsync();
        var exactTotal = invoices.Sum(x => x.Total);

        // نرجّع الجدول لشكله القديم: الأعمدة العشرية بنوع TEXT زي القواعد اللي اتولدت قبل التحويل.
        var decimalColumns = db.Model.GetEntityTypes()
            .Where(e => e.GetTableName() is not null)
            .GroupBy(e => e.GetTableName()!)
            .ToDictionary(g => g.Key, g => g.SelectMany(e => e.GetProperties())
                .Where(p => p.ClrType == typeof(decimal) || p.ClrType == typeof(decimal?))
                .Select(p => p.GetColumnName())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList());

        foreach (var (table, columns) in decimalColumns.Where(t => t.Key is "Invoices" or "Customers"))
        {
            await RewriteTableAsTextAsync(db, table, columns);
        }

        await using (var connection = new SqliteConnection(db.Database.GetDbConnection().ConnectionString))
        {
            await connection.OpenAsync();
            await using var version = connection.CreateCommand();
            version.CommandText = "PRAGMA user_version = 9";
            await version.ExecuteNonQueryAsync();
        }

        var upgrade = new DatabaseUpgradeService(db, scope.ServiceProvider.GetRequiredService<IClock>());
        var report = await upgrade.UpgradeAsync(Path.Combine(_folder, "backups"));
        if (report.IsFailure) _out.WriteLine("خطأ الترقية: " + report.Error.Message);
        report.IsSuccess.Should().BeTrue(report.IsFailure ? report.Error.Message : string.Empty);
        foreach (var step in report.Value.Steps) _out.WriteLine("  · " + step);

        // الأعمدة بقت عدد صحيح، والمجاميع زي ما هي.
        await using var check = new SqliteConnection(db.Database.GetDbConnection().ConnectionString);
        await check.OpenAsync();
        await using (var command = check.CreateCommand())
        {
            command.CommandText = "SELECT type FROM pragma_table_info('Invoices') WHERE name = 'Total'";
            var type = (string?)await command.ExecuteScalarAsync();
            _out.WriteLine($"نوع عمود Total بعد الترقية: {type}");
            type.Should().Be("INTEGER");
        }

        var migratedTotal = await db.Invoices.AsNoTracking().SumAsync(x => x.Total);
        _out.WriteLine($"إجمالي الفواتير: قبل {exactTotal:N4} / بعد {migratedTotal:N4}");
        migratedTotal.Should().Be(exactTotal, "الترقية مش بتغيّر أي رقم");
    }
}
