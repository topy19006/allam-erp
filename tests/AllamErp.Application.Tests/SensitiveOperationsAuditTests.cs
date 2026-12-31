using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Services;
using AllamErp.Infrastructure.Security;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// سجل التدقيق للعمليات الحساسة: كل عملية بتحصل فعلاً (مش مجرد وجود نص في السورس)
/// لازم تسيب صف في AuditLogs بالمفتاح الصح وباسم اللي عملها.
/// </summary>
public sealed class SensitiveOperationsAuditTests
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

    private static AppDbContext Context(string name) =>
        new(new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(name)
                // خدمات بتفتح معاملة، والـInMemory بيرمي تحذير المعاملات كاستثناء.
                .ConfigureWarnings(warnings => warnings.Ignore(
                    Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
                .Options,
            new PermissionEnforcer(new Manager()));

    /// <summary>
    /// قاعدة SQLite حقيقية في الذاكرة. أي خدمة بترقّم مستند بتمر على
    /// DocumentSequenceService اللي بيقرأ الاتصال المباشر (GetDbConnection)،
    /// وده بيشتغل على قاعدة علائقية بس — فالاختبارات دي مش على الـInMemory.
    /// </summary>
    private static async Task<(AppDbContext Db, Microsoft.Data.Sqlite.SqliteConnection Connection)> SqliteAsync()
    {
        var connection = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var db = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options,
            new PermissionEnforcer(new Manager()));
        await db.Database.EnsureCreatedAsync();
        return (db, connection);
    }

    private static AuditWriter Writer(AppDbContext db) => new(db, new Manager(), new FixedClock());

    /// <summary>
    /// شجرة حسابات مربوطة + سنة مالية مفتوحة. أي عملية بتترحّل بقيد محاسبي محتاجة
    /// الاتنين، وإلا الخدمة بترجع "ربط الحسابات غير مكتمل" أو "لا توجد فترة مالية".
    /// </summary>
    private static async Task SeedChartAndYearAsync(AppDbContext db)
    {
        var chart = new (string Key, string Code, string Name, string Type, string Side)[]
        {
            (AccountKeys.Inventory, "1310", "مخزون", "asset", "debit"),
            (AccountKeys.AccountsReceivable, "1210", "عملاء", "asset", "debit"),
            (AccountKeys.OtherRevenue, "4120", "إيراد آخر", "revenue", "credit"),
            (AccountKeys.SalesRevenue, "4110", "مبيعات", "revenue", "credit"),
            (AccountKeys.OutputVat, "4130", "ضريبة مخرجات", "liability", "credit"),
            (AccountKeys.CostOfGoodsSold, "5100", "تكلفة النشاط", "expense", "debit"),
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

    [Fact]
    public async Task Changing_a_sale_price_is_audited_with_old_and_new_values()
    {
        await using var db = Context(nameof(Changing_a_sale_price_is_audited_with_old_and_new_values));
        db.Items.Add(new Item
        {
            Sku = "SKU-1", Name = "صنف", BaseUnit = "قطعة", SalePrice = 100m, AvgCost = 60m,
            IsActive = true, CreatedAt = new DateTime(2026, 1, 1)
        });
        await db.SaveChangesAsync();

        var service = new PriceChangeService(db, Writer(db), new Manager(), new FixedClock());
        var result = await service.UpdatePricesAsync(1, 120m, null, "زيادة خامات");
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);

        var row = await db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == "price.update");
        row.EntityName.Should().Be(nameof(Item));
        row.UserId.Should().Be(3, "السجل لازم يقول مين غيّر السعر");
        row.OldValueJson.Should().Contain("100");
        row.NewValueJson.Should().Contain("120");
        row.Reason.Should().Be("زيادة خامات");
    }

    [Fact]
    public async Task Adjusting_stock_is_audited()
    {
        var (db, connection) = await SqliteAsync();
        await using var connectionScope = connection; // الاتصال بيتقفل آخر حاجة
        await using var dbScope = db;
        var clock = new FixedClock();
        // التسوية بتترحّل بقيد، فمحتاجة شجرة حسابات مربوطة وسنة مالية مفتوحة.
        await SeedChartAndYearAsync(db);
        db.Warehouses.Add(new Warehouse { Code = "WH-9", NameAr = "مخزن", Kind = "raw" });
        db.Items.Add(new Item
        {
            Sku = "SKU-9", Name = "صنف", BaseUnit = "قطعة", SalePrice = 10m, AvgCost = 6m,
            IsActive = true, CreatedAt = new DateTime(2026, 1, 1)
        });
        await db.SaveChangesAsync();

        var service = new InventoryService(db,
            new JournalPostingService(db, new DocumentSequenceService(db), clock),
            new DocumentSequenceService(db), new SettingsService(db), Writer(db), new Manager(), clock,
            new ApprovalService(db, new Manager(), Writer(db), clock));

        // الأكواد المقبولة إنجليزي (damage/theft/entry_error/count_difference/expiry/other)
        // والعربي للعرض بس — فبناخد الثابت من الكود نفسه مش نص.
        var result = await service.AdjustAsync(1, 1, 5m, StockAdjustmentReason.CountDifference, "تسوية جرد");
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);

        var row = await db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == "stock.adjust");
        row.EntityName.Should().Be(nameof(StockAdjustment));
        row.UserId.Should().Be(3, "تسوية المخزون لازم تتسجل باسم اللي عملها");
    }

    [Fact]
    public async Task Creating_a_user_is_audited()
    {
        await using var db = Context(nameof(Creating_a_user_is_audited));
        var clock = new FixedClock();
        db.Roles.Add(new Role { Id = 11, Name = "cashier", NameAr = "كاشير" });
        await db.SaveChangesAsync();

        var service = new UserAdminService(db, new Pbkdf2PasswordHasher(), new SettingsService(db),
            new ApprovalService(db, new Manager(), Writer(db), clock), Writer(db), new Manager(), clock);

        var result = await service.CreateAsync("newuser", "مستخدم جديد", 11, "Passw0rd!2026", true, null);
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);

        var row = await db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == "user.create");
        row.EntityName.Should().Be(nameof(User));
        row.UserId.Should().Be(3, "إنشاء مستخدم لازم يتسجل باسم اللي عمله");
    }

    [Fact]
    public async Task Creating_a_customer_is_audited()
    {
        await using var db = Context(nameof(Creating_a_customer_is_audited));
        var clock = new FixedClock();
        var service = new CustomerService(db, Writer(db), new Manager(), clock);

        var result = await service.CreateAsync(new CustomerDraft("C-77", "عميل اختبار", "0100", "طنطا",
            30, "٣٠ يوم", null, null));
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);

        var row = await db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == "customer.create");
        row.EntityName.Should().Be(nameof(Customer));
        row.EntityId.Should().Be(result.Value.Id.ToString());
        row.UserId.Should().Be(3, "إضافة عميل لازم تتسجل باسم اللي عملها");
    }

    [Fact]
    public async Task Creating_an_item_is_audited()
    {
        await using var db = Context(nameof(Creating_an_item_is_audited));
        var clock = new FixedClock();
        var service = new ItemService(db, new PriceChangeService(db, Writer(db), new Manager(), clock),
            Writer(db), new Manager(), clock);

        var result = await service.CreateAsync(new ItemDraft("SKU-77", "صنف اختبار", null, "قطعة", null,
            25m, 5m, 12m));
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);

        var row = await db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == "item.create");
        row.EntityName.Should().Be(nameof(Item));
        row.UserId.Should().Be(3, "إضافة صنف لازم تتسجل باسم اللي عملها");
    }

    [Fact]
    public async Task Registering_a_cheque_is_audited()
    {
        await using var db = Context(nameof(Registering_a_cheque_is_audited));
        var clock = new FixedClock();
        var service = new ChequeService(db,
            new JournalPostingService(db, new DocumentSequenceService(db), clock), Writer(db), new Manager(), clock);

        var result = await service.RegisterAsync("CH-9", "in", "بنك مصر", clock.Today.AddDays(30), 1250.50m,
            "customer", null, null, null);
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);

        var row = await db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == "cheque.register");
        row.EntityName.Should().Be(nameof(Cheque));
        row.UserId.Should().Be(3, "تسجيل شيك لازم يتسجل باسم اللي عمله");
    }

    [Fact]
    public async Task Creating_a_fixed_asset_is_audited_with_its_cost()
    {
        await using var db = Context(nameof(Creating_a_fixed_asset_is_audited_with_its_cost));
        var clock = new FixedClock();
        // الأصل الثابت بيتسجل بقيد، فمحتاج حسابات الأصول مربوطة قبل الإنشاء.
        var mappings = new[]
        {
            AccountKeys.FixedAssets, AccountKeys.AccumulatedDepreciation, AccountKeys.DepreciationExpense
        };
        var nextCode = 9100;
        foreach (var key in mappings)
        {
            var accountCode = (nextCode++).ToString();
            db.Accounts.Add(new Account { Code = accountCode, Name = key, AccountType = "asset" });
            db.AccountMappings.Add(new AccountMapping { MappingKey = key, AccountCode = accountCode });
        }
        await db.SaveChangesAsync();

        var service = new FixedAssetService(db,
            new JournalPostingService(db, new DocumentSequenceService(db), clock), Writer(db), new Manager(), clock);

        var result = await service.CreateAsync("A-9", "ماكينة طباعة", "معدات", 50000m, 500m, 60,
            clock.Today.AddMonths(-3), null);
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);

        var row = await db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == "asset.create");
        row.EntityName.Should().Be(nameof(FixedAsset));
        row.NewValueJson.Should().Contain("50000");
    }

    [Fact]
    public async Task Saving_the_permission_matrix_is_audited()
    {
        await using var db = Context(nameof(Saving_the_permission_matrix_is_audited));
        db.Roles.Add(new Role { Id = 7, Name = "sales", NameAr = "مبيعات" });
        // صلاحية موجودة قبل الحفظ، عشان «قبل» في السجل يبان فيه اللي كان فعلاً.
        db.RolePermissions.Add(new RolePermission
        {
            RoleId = 7, ModuleKey = Modules.Sales,
            CanView = true, CanCreate = false, CanEdit = false, CanDelete = false, CanExport = false
        });
        await db.SaveChangesAsync();

        var service = new PermissionAdminService(db, Writer(db), new Manager());
        var cells = Modules.All
            .Select(module => new PermissionCell(module, module, true, true, true, false))
            .ToList();

        var result = await service.SaveMatrixAsync(7, cells);
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);

        var row = await db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == "permission.save");
        row.EntityName.Should().Be(nameof(RolePermission));
        row.UserId.Should().Be(3, "تغيير صلاحيات دور لازم يتسجل باسم اللي عمله");
        row.OldValueJson.Should().Contain($"{Modules.Sales}:True/False/False/False/False",
            "لازم نعرف الصلاحيات كانت إيه قبل التغيير");
        row.NewValueJson.Should().Contain(Modules.Sales, "ولازم نعرف بقت إيه");
    }

    [Fact]
    public async Task Toggling_cost_visibility_is_audited()
    {
        await using var db = Context(nameof(Toggling_cost_visibility_is_audited));
        db.Roles.Add(new Role { Id = 8, Name = "store", NameAr = "مخزن" });
        await db.SaveChangesAsync();

        var service = new PermissionAdminService(db, Writer(db), new Manager());
        var result = await service.SetCanViewCostAsync(8, false);
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);

        var row = await db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == "permission.cost");
        row.EntityName.Should().Be(nameof(Role));
        row.EntityId.Should().Be("8");
    }
}
