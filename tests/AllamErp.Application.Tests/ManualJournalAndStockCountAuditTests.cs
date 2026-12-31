using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Security;
using AllamErp.Infrastructure.Services;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// القيود اليدوية والجرد: مسودة القيد مش بتأثر على الدفاتر قبل الاعتماد، والاعتماد والحذف
/// بيتسجلوا باسم اللي عملهم. والجرد الأعمى بيقفل المخزن، وفتح القفل بيتسجل بسببه.
/// </summary>
public sealed class ManualJournalAndStockCountAuditTests
{
    private sealed class FixedClock : IClock
    {
        public DateTime UtcNow { get; set; } = new(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);
        public DateOnly Today => DateOnly.FromDateTime(UtcNow);
    }

    private sealed class Manager : ICurrentUser
    {
        public int? UserId => 3;
        public string? UserName => "manager";
        public string? FullName => "مدير";
        public string? RoleName => "مدير النظام";
        public bool CanViewCost => true;
        public void SignIn(SessionUser user) { }
        public void SignOut() { }
        public bool HasPermission(string moduleKey, PermissionAction action) => true;
    }

    private static async Task<(AppDbContext Db, SqliteConnection Connection)> NewDbAsync()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var db = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options,
            new PermissionEnforcer(new Manager()));
        await db.Database.EnsureCreatedAsync();
        return (db, connection);
    }

    private static AuditWriter Writer(AppDbContext db) => new(db, new Manager(), new FixedClock());

    /// <summary>شجرة حسابات مربوطة + سنة مالية مفتوحة (القيد بيتحقق من الفترة قبل الترحيل).</summary>
    private static async Task SeedChartAndYearAsync(AppDbContext db)
    {
        var chart = new (string Key, string Code, string Name, string Type, string Side)[]
        {
            (AccountKeys.Cash, "1110", "خزينة", "asset", "debit"),
            (AccountKeys.AccountsReceivable, "1210", "عملاء", "asset", "debit"),
            (AccountKeys.Inventory, "1310", "مخزون", "asset", "debit"),
            (AccountKeys.SalesRevenue, "4110", "مبيعات", "revenue", "credit"),
            (AccountKeys.OtherRevenue, "4120", "إيراد آخر", "revenue", "credit"),
            (AccountKeys.OutputVat, "4130", "ضريبة مخرجات", "liability", "credit"),
            (AccountKeys.OperatingExpenses, "6210", "مصروفات تشغيل", "expense", "debit")
        };

        foreach (var row in chart)
        {
            db.Accounts.Add(new Account
            {
                Code = row.Code, Name = row.Name, AccountType = row.Type, NormalSide = row.Side, IsActive = true
            });
            db.AccountMappings.Add(new AccountMapping { MappingKey = row.Key, AccountCode = row.Code });
        }

        var year = new FiscalYear
        {
            YearCode = 2026, StartDate = new DateOnly(2026, 1, 1), EndDate = new DateOnly(2026, 12, 31),
            Status = FiscalStatus.Open
        };
        for (var month = 1; month <= 12; month++)
        {
            var start = new DateOnly(2026, month, 1);
            year.Periods.Add(new FiscalPeriod
            {
                PeriodNo = month,
                NameAr = start.ToString("MMMM", System.Globalization.CultureInfo.InvariantCulture),
                StartDate = start,
                EndDate = start.AddMonths(1).AddDays(-1),
                Status = FiscalStatus.Open
            });
        }
        db.FiscalYears.Add(year);
        await db.SaveChangesAsync();
    }

    private static ManualJournalService Manual(AppDbContext db, FixedClock clock) =>
        new(db, new JournalPostingService(db, new DocumentSequenceService(db), clock), Writer(db), new Manager(), clock);

    private static async Task<JournalLineRequest[]> BalancedLinesAsync(AppDbContext db)
    {
        var cashId = await db.Accounts.Where(a => a.Code == "1110").Select(a => a.Id).SingleAsync();
        var revenueId = await db.Accounts.Where(a => a.Code == "4120").Select(a => a.Id).SingleAsync();
        return new[]
        {
            new JournalLineRequest(cashId, 250m, 0m, null, "إيداع نقدي"),
            new JournalLineRequest(revenueId, 0m, 250m, null, "إيداع نقدي")
        };
    }

    [Fact]
    public async Task Creating_a_manual_journal_draft_is_audited_with_the_reason()
    {
        var (db, connection) = await NewDbAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;
        var clock = new FixedClock();
        await SeedChartAndYearAsync(db);

        var draft = await Manual(db, clock).CreateDraftAsync(new DateOnly(2026, 12, 20),
            await BalancedLinesAsync(db), "تسوية إيراد آخر");
        draft.IsSuccess.Should().BeTrue(draft.IsFailure ? draft.Error.Message : string.Empty);

        var row = await db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == "journal.manual.draft");
        row.EntityName.Should().Be(nameof(JournalEntry));
        row.EntityId.Should().Be(draft.Value.Id.ToString());
        row.UserId.Should().Be(3, "إنشاء قيد يدوي لازم يتسجل باسم اللي عمله");
        row.Reason.Should().Be("تسوية إيراد آخر");

        (await db.JournalEntries.AsNoTracking().SingleAsync(e => e.Id == draft.Value.Id)).IsPosted
            .Should().BeFalse("المسودة مش بتأثر على الدفاتر قبل الاعتماد");
    }

    [Fact]
    public async Task Approving_a_manual_journal_is_audited_with_the_entry_number()
    {
        var (db, connection) = await NewDbAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;
        var clock = new FixedClock();
        await SeedChartAndYearAsync(db);

        var service = Manual(db, clock);
        var draft = await service.CreateDraftAsync(new DateOnly(2026, 12, 20), await BalancedLinesAsync(db),
            "تسوية إيراد آخر");
        draft.IsSuccess.Should().BeTrue(draft.IsFailure ? draft.Error.Message : string.Empty);

        var approved = await service.ApproveAsync(draft.Value.Id);
        approved.IsSuccess.Should().BeTrue(approved.IsFailure ? approved.Error.Message : string.Empty);

        var row = await db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == "journal.manual.approve");
        row.EntityName.Should().Be(nameof(JournalEntry));
        row.EntityId.Should().Be(draft.Value.Id.ToString());
        row.UserId.Should().Be(3, "اعتماد قيد يدوي لازم يتسجل باسم اللي اعتمده");
        row.NewValueJson.Should().Be(approved.Value.EntryNumber);
    }

    [Fact]
    public async Task Deleting_a_manual_journal_draft_is_audited_with_the_reason()
    {
        var (db, connection) = await NewDbAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;
        var clock = new FixedClock();
        await SeedChartAndYearAsync(db);

        var service = Manual(db, clock);
        var draft = await service.CreateDraftAsync(new DateOnly(2026, 12, 20), await BalancedLinesAsync(db),
            "مسودة تجربة");
        draft.IsSuccess.Should().BeTrue(draft.IsFailure ? draft.Error.Message : string.Empty);

        var deleted = await service.DeleteDraftAsync(draft.Value.Id, "مسودة اتكتبت بالغلط");
        deleted.IsSuccess.Should().BeTrue(deleted.IsFailure ? deleted.Error.Message : string.Empty);

        var row = await db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == "journal.manual.delete");
        row.EntityName.Should().Be(nameof(JournalEntry));
        row.EntityId.Should().Be(draft.Value.Id.ToString());
        row.UserId.Should().Be(3, "حذف مسودة قيد لازم يتسجل باسم اللي حذفها");
        row.Reason.Should().Be("مسودة اتكتبت بالغلط");
    }

    private static async Task<(int WarehouseId, int ItemId)> SeedWarehouseAndItemAsync(AppDbContext db)
    {
        var warehouse = new Warehouse { Code = "WH-7", NameAr = "مخزن الجرد", Kind = "raw" };
        var item = new Item
        {
            Sku = "SKU-7", Name = "صنف جرد", BaseUnit = "قطعة", SalePrice = 20m, AvgCost = 12m,
            IsActive = true, CreatedAt = new DateTime(2026, 1, 1)
        };
        db.Warehouses.Add(warehouse);
        db.Items.Add(item);
        await db.SaveChangesAsync();
        return (warehouse.Id, item.Id);
    }

    private static InventoryService Inventory(AppDbContext db, FixedClock clock) =>
        new(db, new JournalPostingService(db, new DocumentSequenceService(db), clock),
            new DocumentSequenceService(db), new SettingsService(db), Writer(db), new Manager(), clock,
            new ApprovalService(db, new Manager(), Writer(db), clock));

    [Fact]
    public async Task A_blind_stock_count_is_audited_and_locks_the_warehouse()
    {
        var (db, connection) = await NewDbAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;
        var clock = new FixedClock();
        await SeedChartAndYearAsync(db);
        var (warehouseId, itemId) = await SeedWarehouseAndItemAsync(db);

        var lines = new (int ItemId, decimal CountedQty, string? Reason)[] { (itemId, 5m, null) };
        var created = await Inventory(db, clock).CreateBlindCountAsync(warehouseId,
            new DateOnly(2026, 12, 20), lines);
        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : string.Empty);

        var row = await db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == "stock.count.blind");
        row.EntityName.Should().Be(nameof(StockCount));
        row.EntityId.Should().Be(created.Value.Id.ToString());
        row.UserId.Should().Be(3, "بدء جرد أعمى لازم يتسجل باسم اللي بدأه");
        row.NewValueJson.Should().Contain("locked=true");
    }

    [Fact]
    public async Task Unlocking_the_warehouse_after_a_count_is_audited_with_the_reason()
    {
        var (db, connection) = await NewDbAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;
        var clock = new FixedClock();
        await SeedChartAndYearAsync(db);
        var (warehouseId, itemId) = await SeedWarehouseAndItemAsync(db);

        var service = Inventory(db, clock);
        var lines = new (int ItemId, decimal CountedQty, string? Reason)[] { (itemId, 5m, null) };
        var created = await service.CreateBlindCountAsync(warehouseId, new DateOnly(2026, 12, 20), lines);
        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : string.Empty);

        var unlocked = await service.UnlockWarehouseAsync(created.Value.Id, "الجرد اتلغى بقرار المدير");
        unlocked.IsSuccess.Should().BeTrue(unlocked.IsFailure ? unlocked.Error.Message : string.Empty);

        var row = await db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == "stock.count.unlock");
        row.EntityName.Should().Be(nameof(StockCount));
        row.EntityId.Should().Be(created.Value.Id.ToString());
        row.UserId.Should().Be(3, "فتح قفل المخزن لازم يتسجل باسم اللي فتحه");
        row.NewValueJson.Should().Be("الجرد اتلغى بقرار المدير");
    }
}
