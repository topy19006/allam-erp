using System.Text.RegularExpressions;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// قاعدة على الإصدار ١٨ فيها صفوف حقيقية: الترقية بتضيف قيود الدفعات ٥–٨ على الجداول اللي ناقصاها،
/// وعدد الصفوف زي ما هو، وصفر صفوف يتيمة بعد الترقية.
/// </summary>
public sealed class ForeignKeyUpgradeTests
{
    [Fact]
    public async Task Upgrade_from_18_adds_the_new_foreign_keys_and_keeps_every_row()
    {
        var path = Path.Combine(Path.GetTempPath(), $"fkup-{Guid.NewGuid():N}.db");
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite($"Data Source={path}").Options;

        int transfers, entries;
        await using (var db = new AppDbContext(options))
        {
            await db.Database.EnsureCreatedAsync();
            var w1 = new Warehouse { Code = "W1", NameAr = "من" };
            var w2 = new Warehouse { Code = "W2", NameAr = "إلى" };
            var stage = new ProductionStage { Name = "بروب", IsActive = true, SortOrder = 1 };
            var cust = new Customer { Code = "C-PROBE", Name = "عميل بروب", CreatedAt = DateTime.UtcNow };
            db.Warehouses.AddRange(w1, w2);
            db.ProductionStages.Add(stage);
            db.Customers.Add(cust);
            await db.SaveChangesAsync();
            db.StockTransfers.Add(new StockTransfer
            {
                TransferNumber = "T1", FromWarehouseId = w1.Id, ToWarehouseId = w2.Id,
                TransferDate = new DateOnly(2026, 12, 30), Status = "draft"
            });
            db.ProductionOrders.Add(new ProductionOrder
            {
                OrderNumber = "PO-PROBE", CustomerId = cust.Id, OrderDate = new DateOnly(2026, 12, 30),
                Qty = 10, ProductName = "بروب", Status = "new", CreatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
            db.StageTimeEntries.Add(new StageTimeEntry
            {
                ProductionOrderId = 1, StageId = stage.Id, StartedAt = new DateTime(2026, 12, 30, 9, 0, 0), Minutes = 60
            });
            await db.SaveChangesAsync();
            transfers = await db.StockTransfers.CountAsync();
            entries = await db.StageTimeEntries.CountAsync();
        }

        // نرجّع الجدولين لشكلهم قبل الدفعات ٥–٨: نفس الأعمدة والصفوف، بس من غير قيود المفاتيح الجديدة.
        await using (var connection = new SqliteConnection($"Data Source={path}"))
        {
            await connection.OpenAsync();
            foreach (var table in new[] { "StockTransfers", "StageTimeEntries" })
                await StripForeignKeysAsync(connection, table);
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = "PRAGMA user_version = 18;";
            await cmd.ExecuteNonQueryAsync();
        }

        await using (var db = new AppDbContext(options))
        {
            var upgrader = new DatabaseUpgradeService(db, new FixedClock2());
            var result = await upgrader.UpgradeAsync(null);
            result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);
        }

        await using (var connection = new SqliteConnection($"Data Source={path}"))
        {
            await connection.OpenAsync();
            (await ForeignKeyColumnsAsync(connection, "StockTransfers")).Should().Contain(new[] { "FromWarehouseId", "ToWarehouseId" });
            (await ForeignKeyColumnsAsync(connection, "StageTimeEntries")).Should().Contain("StageId");
            (await CountAsync(connection, "StockTransfers")).Should().Be(transfers);
            (await CountAsync(connection, "StageTimeEntries")).Should().Be(entries);
            await using var check = connection.CreateCommand();
            check.CommandText = "PRAGMA foreign_key_check;";
            await using var reader = await check.ExecuteReaderAsync();
            (await reader.ReadAsync()).Should().BeFalse("مفيش صف يتيم بعد الترقية");
        }
    }

    private static async Task StripForeignKeysAsync(SqliteConnection connection, string table)
    {
        string sql;
        await using (var read = connection.CreateCommand())
        {
            read.CommandText = $"SELECT sql FROM sqlite_master WHERE type='table' AND name='{table}'";
            sql = (string)(await read.ExecuteScalarAsync())!;
        }
        var cleaned = Regex.Replace(sql,
            @",\s*CONSTRAINT\s+""FK_[^""]+""\s+FOREIGN KEY\s*\([^)]*\)\s+REFERENCES\s+""[^""]+""\s*\([^)]*\)(\s+ON DELETE \w+)?(\s+ON UPDATE \w+)?",
            string.Empty);
        var temp = table + "_v18";
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = $@"
            PRAGMA foreign_keys=OFF;
            BEGIN;
            {cleaned.Replace($"CREATE TABLE \"{table}\"", $"CREATE TABLE \"{temp}\"")};
            INSERT INTO ""{temp}"" SELECT * FROM ""{table}"";
            DROP TABLE ""{table}"";
            ALTER TABLE ""{temp}"" RENAME TO ""{table}"";
            COMMIT;";
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task<List<string>> ForeignKeyColumnsAsync(SqliteConnection connection, string table)
    {
        var columns = new List<string>();
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = $"PRAGMA foreign_key_list('{table}')";
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync()) columns.Add(reader.GetString(3));
        return columns;
    }

    private static async Task<long> CountAsync(SqliteConnection connection, string table)
    {
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = $"SELECT COUNT(*) FROM \"{table}\"";
        return (long)(await cmd.ExecuteScalarAsync())!;
    }

    private sealed class FixedClock2 : AllamErp.Shared.IClock
    {
        public DateTime UtcNow { get; } = new(2027, 1, 1, 9, 0, 0, DateTimeKind.Utc);
        public DateOnly Today => DateOnly.FromDateTime(UtcNow);
    }
}
