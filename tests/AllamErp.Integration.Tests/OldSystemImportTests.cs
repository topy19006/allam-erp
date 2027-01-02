using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Application.Services;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Import.OldSystem;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Services;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// استيراد بيانات البرنامج القديم: الترتيب، منع التكرار، رفض الصفوف غير المفهومة بسبب مكتوب،
/// وقيد افتتاحي متوازن. القاعدة القديمة هنا مبنيّة بنفس أعمدة القديم (Electron/Drizzle).
/// </summary>
public sealed class OldSystemImportTests : IDisposable
{
    private const string AdminPassword = "Manager#2026x";
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"allam-oldimport-{Guid.NewGuid():N}");
    private readonly List<ServiceProvider> _providers = new();

    public OldSystemImportTests() => Directory.CreateDirectory(_folder);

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
        scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync().GetAwaiter().GetResult();
        // بيانات النظام القديم اللي التيست بيستوردها كلها بتاريخ ٢٠٢٦، والسيدر بيعمل سنة النهاردة بس.
        // من غير سنة ٢٠٢٦ القيود المستوردة بترفض «لا توجد سنة مالية تغطي تاريخ القيد».
        FiscalYearTestSeed.EnsureYearAsync(db, 2026).GetAwaiter().GetResult();
        scope.ServiceProvider.GetRequiredService<FirstRunSetupService>()
            .CompleteAsync("admin", AdminPassword, AdminPassword).GetAwaiter().GetResult();
        var login = scope.ServiceProvider.GetRequiredService<AuthService>()
            .LoginAsync("admin", AdminPassword).GetAwaiter().GetResult();
        login.IsSuccess.Should().BeTrue(login.IsFailure ? login.Error.Message : string.Empty);
        scope.ServiceProvider.GetRequiredService<ICurrentUser>().SignIn(login.Value);
        return (scope, db);
    }

    private static long Money(decimal value) => (long)Math.Round(value * 10000m, MidpointRounding.AwayFromZero);
    private static long Qty(decimal value) => (long)Math.Round(value * 1000m, MidpointRounding.AwayFromZero);

    /// <summary>بتبني قاعدة بالشكل اللي البرنامج القديم بيكتبه (أعمدة وأسماء جداول زي ما هي).</summary>
    private string CreateOldDatabase(string name = "old.db")
    {
        var path = Path.Combine(_folder, name);
        using var connection = new SqliteConnection($"Data Source={path}");
        connection.Open();

        void Exec(string sql)
        {
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.ExecuteNonQuery();
        }

        Exec("""
             CREATE TABLE accounts (id INTEGER PRIMARY KEY AUTOINCREMENT, code TEXT NOT NULL UNIQUE,
                 name TEXT NOT NULL, account_type TEXT NOT NULL, balance_int INTEGER NOT NULL DEFAULT 0);
             CREATE TABLE account_mapping (id INTEGER PRIMARY KEY AUTOINCREMENT, mapping_key TEXT NOT NULL,
                 account_code TEXT NOT NULL, description TEXT);
             CREATE TABLE parties (id INTEGER PRIMARY KEY AUTOINCREMENT, party_role TEXT NOT NULL DEFAULT 'customer',
                 code TEXT NOT NULL UNIQUE, party_type TEXT NOT NULL DEFAULT 'company', name TEXT NOT NULL,
                 phone TEXT NOT NULL DEFAULT '', tax_reg_no TEXT NOT NULL DEFAULT '', comm_reg_no TEXT NOT NULL DEFAULT '',
                 status TEXT NOT NULL DEFAULT 'active', source_notes TEXT NOT NULL DEFAULT '',
                 payment_terms_days INTEGER NOT NULL DEFAULT 0, credit_limit_int INTEGER NOT NULL DEFAULT 0,
                 opening_balance_int INTEGER NOT NULL DEFAULT 0, opening_balance_type TEXT NOT NULL DEFAULT 'debit',
                 balance_int INTEGER NOT NULL DEFAULT 0, default_vat_treatment TEXT NOT NULL DEFAULT 'taxable',
                 legacy_customer_id INTEGER, deleted_at TEXT, created_at TEXT NOT NULL);
             CREATE TABLE inv_categories (id INTEGER PRIMARY KEY AUTOINCREMENT, name TEXT NOT NULL,
                 parent_id INTEGER, created_at TEXT NOT NULL);
             CREATE TABLE items (id INTEGER PRIMARY KEY AUTOINCREMENT, sku TEXT NOT NULL UNIQUE, name TEXT NOT NULL,
                 unit TEXT NOT NULL, category TEXT NOT NULL DEFAULT 'general',
                 tracked_by_roll INTEGER NOT NULL DEFAULT 0, current_qty_int INTEGER NOT NULL DEFAULT 0,
                 min_qty_int INTEGER NOT NULL DEFAULT 0, avg_cost_int INTEGER NOT NULL DEFAULT 0,
                 deleted_at TEXT, created_at TEXT NOT NULL);
             CREATE TABLE stock_locations (id INTEGER PRIMARY KEY AUTOINCREMENT, code TEXT NOT NULL UNIQUE,
                 name_ar TEXT NOT NULL, department TEXT, is_active INTEGER NOT NULL DEFAULT 1, created_at TEXT NOT NULL);
             CREATE TABLE stock_balances (id INTEGER PRIMARY KEY AUTOINCREMENT, item_id INTEGER NOT NULL,
                 location_id INTEGER NOT NULL, owner_type TEXT NOT NULL DEFAULT 'own', owner_customer_id INTEGER,
                 qty_int INTEGER NOT NULL DEFAULT 0, updated_at TEXT NOT NULL);
             CREATE TABLE production_orders (id INTEGER PRIMARY KEY AUTOINCREMENT, order_number TEXT NOT NULL UNIQUE,
                 customer_id INTEGER NOT NULL, department TEXT NOT NULL, status TEXT NOT NULL,
                 start_date TEXT NOT NULL, due_date TEXT NOT NULL, qty INTEGER NOT NULL,
                 estimated_cost_int INTEGER NOT NULL DEFAULT 0, actual_cost_int INTEGER NOT NULL DEFAULT 0,
                 selling_price_int INTEGER NOT NULL DEFAULT 0, profit_int INTEGER NOT NULL DEFAULT 0,
                 deleted_at TEXT, created_at TEXT NOT NULL);
             CREATE TABLE acc_cash_boxes (id INTEGER PRIMARY KEY AUTOINCREMENT, code TEXT NOT NULL UNIQUE,
                 name TEXT NOT NULL, box_type TEXT NOT NULL DEFAULT 'cash', account_code TEXT NOT NULL,
                 balance_int INTEGER NOT NULL DEFAULT 0, custodian_name TEXT NOT NULL DEFAULT '',
                 is_active INTEGER NOT NULL DEFAULT 1);
             CREATE TABLE employees (id INTEGER PRIMARY KEY AUTOINCREMENT, code TEXT NOT NULL UNIQUE,
                 name TEXT NOT NULL, sizesJson TEXT, colorsJson TEXT, deletedAt TEXT, createdAt TEXT NOT NULL);
             CREATE TABLE hr_shifts (id INTEGER PRIMARY KEY AUTOINCREMENT, name TEXT NOT NULL,
                 startTime TEXT NOT NULL, endTime TEXT NOT NULL, graceMinutes INTEGER NOT NULL DEFAULT 0,
                 lateDeductionPerMinInt INTEGER NOT NULL DEFAULT 0, isDefault INTEGER NOT NULL DEFAULT 0);
             CREATE TABLE acc_fixed_assets (id INTEGER PRIMARY KEY AUTOINCREMENT, assetCode TEXT NOT NULL UNIQUE,
                 name TEXT NOT NULL, category TEXT, costInt INTEGER NOT NULL DEFAULT 0,
                 residualValueInt INTEGER NOT NULL DEFAULT 0, usefulLifeMonths INTEGER NOT NULL DEFAULT 0,
                 accumDeprInt INTEGER NOT NULL DEFAULT 0, purchaseDate TEXT, department TEXT, location TEXT,
                 serialNo TEXT, status TEXT, assetAccountCode TEXT, accumAccountCode TEXT,
                 deprExpenseAccountCode TEXT);
             CREATE TABLE silkscreen_order_details (id INTEGER PRIMARY KEY AUTOINCREMENT,
                 production_order_id INTEGER NOT NULL UNIQUE, design_name TEXT NOT NULL,
                 color_count INTEGER NOT NULL DEFAULT 1);
             """);

        // دليل الحسابات القديم + جدول الربط
        Exec("""
             INSERT INTO accounts (code, name, account_type, balance_int) VALUES
               ('1100','الخزينة النقدية','asset', 976000000),
               ('1200','ذمم العملاء','asset', 45000000),
               ('1300','المخزون والخامات','asset', 0),
               ('2100','ذمم الموردين','liability', 0),
               ('3100','رأس المال وحقوق الملكية','equity', 1685000000),
               ('4100','إيرادات المبيعات','revenue', 0),
               ('9999','حساب بنوع غلط','weird', 0);
             INSERT INTO account_mapping (mapping_key, account_code, description) VALUES
               ('cash','1100',''),('accounts_receivable','1200',''),('accounts_payable','2100',''),
               ('inventory','1300','');
             """);

        Exec("""
             INSERT INTO parties (party_role, code, party_type, name, phone, balance_int, created_at, deleted_at) VALUES
               ('customer','CUS-0001','company','أحمد المصري','01000000001', 50000000,'2026-01-01T00:00:00.000Z',NULL),
               ('customer','CUS-0002','individual','شركة النور','01000000002', -5000000,'2026-01-02T00:00:00.000Z',NULL),
               ('supplier','SUP-0001','company','مورد الأحبار','01000000003', 30000000,'2026-01-03T00:00:00.000Z',NULL),
               ('customer','CUS-0003','company','عميل محذوف','01000000004', 7000000,'2026-01-04T00:00:00.000Z','2026-06-01T00:00:00.000Z'),
               ('weird','BAD-0001','company','طرف بنوع غلط','', 0,'2026-01-05T00:00:00.000Z',NULL),
               ('both','BTH-0001','company','طرف مزدوج','01000000005', 25000000,'2026-01-06T00:00:00.000Z',NULL);
             """);

        Exec($"""
              INSERT INTO inv_categories (name, created_at) VALUES ('خامات','2026-01-01T00:00:00.000Z');
              INSERT INTO items (sku, name, unit, category, avg_cost_int, min_qty_int, created_at) VALUES
                ('SKU-1','قماش قطن','متر','خامات',{Money(10m)},{Qty(5m)},'2026-01-01T00:00:00.000Z'),
                ('SKU-2','حبر بلاستيسول','كجم','خامات',{Money(25m)},{Qty(1m)},'2026-01-01T00:00:00.000Z');
              INSERT INTO stock_locations (code, name_ar, department, created_at) VALUES
                ('MAIN','المخزن المركزي',NULL,'2026-01-01T00:00:00.000Z'),
                ('SILKSCREEN','مخزن السلك سكرين','silk_screen','2026-01-01T00:00:00.000Z'),
                ('SEWING','مخزن الخياطة','sewing','2026-01-01T00:00:00.000Z');
              INSERT INTO stock_balances (item_id, location_id, owner_type, qty_int, updated_at) VALUES
                (1,1,'own',{Qty(100m)},'2026-01-01T00:00:00.000Z'),
                (2,2,'own',{Qty(10m)},'2026-01-01T00:00:00.000Z'),
                (1,1,'customer',{Qty(5m)},'2026-01-01T00:00:00.000Z'),
                (1,2,'own',0,'2026-01-01T00:00:00.000Z');
              INSERT INTO production_orders (order_number, customer_id, department, status, start_date, due_date, qty,
                  estimated_cost_int, actual_cost_int, selling_price_int, created_at) VALUES
                ('SO-1',1,'silk_screen','completed','2026-02-01','2026-02-10',500,{Money(4000m)},{Money(3500m)},{Money(10000m)},'2026-02-01T00:00:00.000Z'),
                ('SE-1',1,'sewing','in_progress','2026-02-02','2026-02-20',100,{Money(2000m)},{Money(1500m)},{Money(5000m)},'2026-02-02T00:00:00.000Z'),
                ('SO-2',999,'silk_screen','new','2026-02-03','2026-02-12',100,0,0,{Money(1000m)},'2026-02-03T00:00:00.000Z'),
                ('LC-1',1,'lc','new','2026-02-04','2026-02-14',10,0,0,{Money(500m)},'2026-02-04T00:00:00.000Z'),
                ('SO-3',2,'silk_screen','cancelled','2026-02-05','2026-02-15',50,{Money(300m)},{Money(0m)},{Money(900m)},'2026-02-05T00:00:00.000Z');
              INSERT INTO acc_cash_boxes (code, name, box_type, account_code, balance_int, custodian_name) VALUES
               ('CASH-MAIN','الخزينة الرئيسية','cash','1100',{Money(15000m)},'أمين الخزنة'),
               ('BOX-BAD','خزنة بحساب غلط','cash','7777',{Money(500m)},'');
              INSERT INTO employees (code, name, sizesJson, colorsJson, deletedAt, createdAt) VALUES
                ('EMP-1','محمود الخياط','[]','[]',NULL,'2025-01-10T08:00:00.000Z'),
                ('EMP-2','سعيد اللي خرج','[]','[]','2026-05-01T00:00:00.000Z','2025-02-10T08:00:00.000Z');
              INSERT INTO hr_shifts (name, startTime, endTime, graceMinutes, lateDeductionPerMinInt, isDefault) VALUES
                ('صباحي','08:00','17:00',15,{Money(1m)},1),
                ('وردية بوقت غلط','xx','17:00',0,0,0);
              INSERT INTO acc_fixed_assets (assetCode, name, category, costInt, residualValueInt, usefulLifeMonths,
                  accumDeprInt, purchaseDate, department, location, serialNo, status, assetAccountCode,
                  accumAccountCode, deprExpenseAccountCode) VALUES
                ('FA-1','ماكينة طباعة سلك سكرين','machines',{Money(120000m)},{Money(20000m)},120,{Money(30000m)},
                 '2024-03-01','silk_screen','المصنع','SN-1','active','1300','1300','1300'),
                ('FA-2','أصل بحساب مش موجود','machines',{Money(5000m)},0,60,0,'2024-04-01',NULL,NULL,NULL,'active',
                 '7777','7777','7777');
              INSERT INTO silkscreen_order_details (production_order_id, design_name, color_count) VALUES (1,'شعار المدرسة',3);
              """);

        return path;
    }

    private OldSystemImportService Service(IServiceScope scope) =>
        scope.ServiceProvider.GetRequiredService<OldSystemImportService>();

    [Fact]
    public void Imports_in_order_rejects_what_it_does_not_understand_and_balances_the_opening_entry()
    {
        var (scope, db) = BuildApp("new-1");
        var oldPath = CreateOldDatabase();

        var result = Service(scope).RunAsync(new OldSystemImportOptions
        {
            OldDatabasePath = oldPath,
            OpeningDate = new DateOnly(2026, 12, 31)
        }).GetAwaiter().GetResult();

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);
        var report = result.Value;

        // دليل الحسابات: ١١٠٠/١٢٠٠/١٣٠٠/٢١٠٠ مربوطين بحسابات الجديد (تخطي)، ٣١٠٠ و٤١٠٠ اتعملوا، ٩٩٩٩ نوعه غلط اترفض.
        var accounts = report.Stage(OldSystemStages.Accounts);
        accounts.Imported.Should().Be(2);
        accounts.Skipped.Should().Be(4);
        accounts.Rejected.Should().Be(1);

        var parties = report.Stage(OldSystemStages.Parties);
        parties.Imported.Should().Be(5);   // ٢ عملاء + ١ مورد + طرف مزدوج (عميل ومورد)
        parties.Skipped.Should().Be(1);   // المحذوف
        parties.Rejected.Should().Be(1);  // نوع طرف غلط

        var treasury = report.Stage(OldSystemStages.Treasury);
        treasury.Imported.Should().Be(1);   // الخزنة الرئيسية
        treasury.Rejected.Should().Be(1);   // خزنة بحساب مش موجود

        report.Stage(OldSystemStages.Items).Imported.Should().Be(2);
        report.Stage(OldSystemStages.Warehouses).Imported.Should().Be(3);

        var stock = report.Stage(OldSystemStages.Stock);
        stock.Imported.Should().Be(2);
        stock.Rejected.Should().Be(1); // بضاعة أمانة عميل
        stock.Skipped.Should().Be(1);  // كمية صفر

        var orders = report.Stage(OldSystemStages.Orders);
        orders.Imported.Should().Be(3);
        orders.Rejected.Should().Be(2); // عميل مش موجود + قسم LC

        // القيد الافتتاحي: متوازن، ومدينه = دائنه.
        report.OpeningPosted.Should().BeTrue();
        report.OpeningDebit.Should().Be(report.OpeningCredit);
        report.OpeningEntryNumber.Should().NotBeNullOrWhiteSpace();

        // البيانات فعلاً في القاعدة الجديدة.
        db.Customers.Count(c => c.Code == "CUS-0001").Should().Be(1);
        db.Customers.Single(c => c.Code == "CUS-0001").Balance.Should().Be(5000m);
        db.Suppliers.Single(s => s.Code == "SUP-0001").Balance.Should().Be(3000m);

        // الطرف المزدوج: رصيده على جانب العميل مرة واحدة، والمورد بيبدأ بصفر (مش بيتكرر).
        db.Customers.Single(c => c.Code == "BTH-0001").Balance.Should().Be(2500m);
        db.Suppliers.Single(s => s.Code == "BTH-0001").Balance.Should().Be(0m);
        db.Items.Single(i => i.Sku == "SKU-2").AvgCost.Should().Be(25m);
        db.Warehouses.Single(w => w.Code == "SILKSCREEN").Kind.Should().Be("printing");
        db.CashBoxes.Single(b => b.Code == "CASH-MAIN").AccountCode.Should().Be("1110");
        db.PrintingJobs.Single(j => j.JobNumber == "SO-1").DesignName.Should().Be("شعار المدرسة");
        db.ProductionOrders.Single(o => o.OrderNumber == "SE-1").Qty.Should().Be(100);

        var opening = db.JournalEntries.Include(e => e.Lines)
            .Single(e => e.ReferenceType == "old_system_import");
        opening.Lines.Sum(l => l.Debit).Should().Be(opening.Lines.Sum(l => l.Credit));

        // كل صف مرفوض له سبب مكتوب وجدول وid.
        report.Stages.SelectMany(s => s.Rejections).Should().OnlyContain(r => r.Reason.Length > 5);
    }

    [Fact]
    public void Second_run_imports_nothing_new_and_never_duplicates_rows_or_entries()
    {
        var (scope, db) = BuildApp("new-2");
        var oldPath = CreateOldDatabase();

        var first = Service(scope).RunAsync(new OldSystemImportOptions { OldDatabasePath = oldPath })
            .GetAwaiter().GetResult();
        first.IsSuccess.Should().BeTrue(first.IsFailure ? first.Error.Message : string.Empty);
        first.Value.TotalImported.Should().BeGreaterThan(0);

        var customersBefore = db.Customers.Count();
        var itemsBefore = db.Items.Count();
        var jobsBefore = db.PrintingJobs.Count();
        var entriesBefore = db.JournalEntries.Count();

        var second = Service(scope).RunAsync(new OldSystemImportOptions { OldDatabasePath = oldPath })
            .GetAwaiter().GetResult();
        second.IsSuccess.Should().BeTrue(second.IsFailure ? second.Error.Message : string.Empty);

        second.Value.TotalImported.Should().Be(0);
        second.Value.OpeningPosted.Should().BeFalse();

        db.Customers.Count().Should().Be(customersBefore);
        db.Items.Count().Should().Be(itemsBefore);
        db.PrintingJobs.Count().Should().Be(jobsBefore);
        db.JournalEntries.Count().Should().Be(entriesBefore);
    }

    [Fact]
    public void Opening_balances_match_the_hand_written_old_statement_and_the_entry_equals_the_details()
    {
        var (scope, db) = BuildApp("new-statement");
        var oldPath = CreateOldDatabase();

        var result = Service(scope).RunAsync(new OldSystemImportOptions { OldDatabasePath = oldPath })
            .GetAwaiter().GetResult();
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);
        var report = result.Value;

        // أرقام مكتوبة بالإيد من كشوف الحساب القديمة قبل الاستيراد:
        //   أحمد المصري (CUS-0001) عليه 5,000.00 جنيه
        //   شركة النور (CUS-0002) ليها 500.00 جنيه (رصيدها في القديم بالسالب)
        //   مورد الأحبار (SUP-0001) ليه 3,000.00 جنيه
        db.Customers.Single(c => c.Code == "CUS-0001").Balance.Should().Be(5000.00m);
        db.Customers.Single(c => c.Code == "CUS-0002").Balance.Should().Be(-500.00m);
        db.Suppliers.Single(s => s.Code == "SUP-0001").Balance.Should().Be(3000.00m);

        // القيد الافتتاحي بياخد رصيد الذمم من التفاصيل (الأطراف) مش من رصيد الحساب القديم،
        // عشان مايتحسبش مرتين مع الفواتير. يعني بند الذمم = مجموع أرصدة العملاء المستوردة.
        var receivableKey = db.AccountMappings.Single(m => m.MappingKey == "AccountsReceivable").AccountCode;
        var receivableAccount = db.Accounts.Single(a => a.Code == receivableKey);
        var entry = db.JournalEntries.Include(e => e.Lines)
            .Single(e => e.EntryNumber == report.OpeningEntryNumber);
        var receivableLine = entry.Lines.Single(l => l.AccountId == receivableAccount.Id);
        (receivableLine.Debit - receivableLine.Credit).Should().Be(db.Customers.Sum(c => c.Balance));
    }

    [Fact]
    public void Fixed_assets_move_with_their_depreciation_and_a_bad_account_is_rejected_with_a_reason()
    {
        var (scope, db) = BuildApp("new-assets");
        var oldPath = CreateOldDatabase();

        var result = Service(scope).RunAsync(new OldSystemImportOptions { OldDatabasePath = oldPath })
            .GetAwaiter().GetResult();
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);
        var report = result.Value;

        var asset = db.FixedAssets.Single(a => a.AssetCode == "FA-1");
        asset.Cost.Should().Be(120000.00m);
        asset.ResidualValue.Should().Be(20000.00m);
        asset.AccumDepreciation.Should().Be(30000.00m);
        asset.UsefulLifeMonths.Should().Be(120);
        asset.PurchaseDate.Should().Be(new DateOnly(2024, 3, 1));
        asset.Status.Should().Be("active");

        // الأصل اللي حسابه مش في دليل الجديد بيترفض بسبب مكتوب، مش بيتسجّل بحساب غلط.
        db.FixedAssets.Any(a => a.AssetCode == "FA-2").Should().BeFalse();
        var assetsStage = report.Stage(OldSystemStages.Assets);
        assetsStage.Rejections.Should().Contain(r => r.Key == "FA-2" && r.Reason.Contains("7777"));

        // تشغيل تاني مايزوّدش أصول.
        var count = db.FixedAssets.Count();
        var second = Service(scope).RunAsync(new OldSystemImportOptions { OldDatabasePath = oldPath })
            .GetAwaiter().GetResult();
        second.IsSuccess.Should().BeTrue(second.IsFailure ? second.Error.Message : string.Empty);
        db.FixedAssets.Count().Should().Be(count);
    }

    [Fact]
    public void Employees_and_shifts_move_and_a_shift_with_a_bad_time_is_rejected()
    {
        var (scope, db) = BuildApp("new-hr");
        var oldPath = CreateOldDatabase();

        var result = Service(scope).RunAsync(new OldSystemImportOptions { OldDatabasePath = oldPath })
            .GetAwaiter().GetResult();
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);
        var report = result.Value;

        var employee = db.Employees.Single(e => e.Code == "EMP-1");
        employee.FullName.Should().Be("محمود الخياط");
        employee.Department.Should().Be("sewing");
        employee.PayType.Should().Be("piece");
        employee.HireDate.Should().Be(new DateOnly(2025, 1, 10));
        employee.Status.Should().Be("active");

        // اللي خرج من القديم بيتنقل بحالة منتهي، مش بيتشال في السكوت.
        db.Employees.Single(e => e.Code == "EMP-2").Status.Should().Be("terminated");

        var shift = db.Shifts.Single(s => s.Name == "صباحي");
        shift.StartTime.Should().Be(new TimeOnly(8, 0));
        shift.EndTime.Should().Be(new TimeOnly(17, 0));
        shift.GraceMinutes.Should().Be(15);
        shift.IsDefault.Should().BeTrue();

        report.Stage(OldSystemStages.Hr).Rejections
            .Should().Contain(r => r.SourceTable == "hr_shifts" && r.Reason.Contains("وقت"));

        // تشغيل تاني مايزوّدش موظفين ولا ورديات.
        var employees = db.Employees.Count();
        var shifts = db.Shifts.Count();
        Service(scope).RunAsync(new OldSystemImportOptions { OldDatabasePath = oldPath }).GetAwaiter().GetResult();
        db.Employees.Count().Should().Be(employees);
        db.Shifts.Count().Should().Be(shifts);
    }

    [Fact]
    public void Inventory_is_valued_from_the_last_purchase_price_and_unvalued_items_block_the_total()
    {
        var (scope, db) = BuildApp("new-valuation");
        var oldPath = CreateOldDatabase();

        // صنفين زيادة: واحد له آخر سعر شراء في price_history، وواحد مالوش أي تكلفة.
        using (var connection = new SqliteConnection($"Data Source={oldPath}"))
        {
            connection.Open();
            void Exec(string sql)
            {
                using var command = connection.CreateCommand();
                command.CommandText = sql;
                command.ExecuteNonQuery();
            }

            Exec("""
                 CREATE TABLE price_history (id INTEGER PRIMARY KEY AUTOINCREMENT, entityType TEXT,
                     entityId INTEGER, fieldName TEXT, oldValueInt INTEGER, newValueInt INTEGER,
                     reason TEXT, changedByUserId INTEGER, changedAt TEXT);
                 """);
            Exec($"INSERT INTO items (sku, name, unit, category, avg_cost_int, min_qty_int, created_at) VALUES ('SKU-3','ورق تغليف','رول','خامات',0,0,'2026-01-01T00:00:00.000Z');");
            Exec($"INSERT INTO items (sku, name, unit, category, avg_cost_int, min_qty_int, created_at) VALUES ('SKU-4','خامة بلا سعر','كجم','خامات',0,0,'2026-01-01T00:00:00.000Z');");
            Exec($"INSERT INTO stock_balances (item_id, location_id, owner_type, qty_int, updated_at) VALUES (3,1,'own',{Qty(20m)},'2026-01-01T00:00:00.000Z');");
            Exec($"INSERT INTO stock_balances (item_id, location_id, owner_type, qty_int, updated_at) VALUES (4,1,'own',{Qty(7m)},'2026-01-01T00:00:00.000Z');");
            Exec($"INSERT INTO price_history (entityType, entityId, fieldName, oldValueInt, newValueInt, changedAt) VALUES ('item',3,'purchase_price',{Money(9m)},{Money(12m)},'2026-01-20T00:00:00.000Z');");
        }

        var result = Service(scope).RunAsync(new OldSystemImportOptions { OldDatabasePath = oldPath })
            .GetAwaiter().GetResult();
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);
        var report = result.Value;

        // اللي له آخر سعر شراء اتقيّم بيه (12.00)، مش بصفر ومش بمتوسط 0.
        var valued = db.Items.Single(i => i.Sku == "SKU-3");
        db.StockBalances.Single(b => b.ItemId == valued.Id).AvgCost.Should().Be(12.00m);

        // اللي مالوش أي تكلفة بيتعلَّم محتاج تقييم، وقيمة المخزون كلها ماتتحسبش.
        report.UnvaluedItems.Should().ContainSingle(i => i.ItemCode == "SKU-4");
        report.InventoryValue.Should().BeNull();

        var markdown = report.ToMarkdown();
        markdown.Should().Contain("قيمة المخزون مش محسوبة");
        markdown.Should().Contain("SKU-4");
        report.OwnerSummary!.InventoryValue.Should().BeNull();
        report.OwnerSummary.UnvaluedItems.Should().Be(1);

        // والقيد الافتتاحي مافيهوش بند مخزون بقيمة صفر pretending إن مفيش مخزون.
        var inventoryKey = db.AccountMappings.Single(m => m.MappingKey == "Inventory").AccountCode;
        var inventoryAccount = db.Accounts.Single(a => a.Code == inventoryKey);
        var entry = db.JournalEntries.Include(e => e.Lines).Single(e => e.EntryNumber == report.OpeningEntryNumber);
        var inventoryLines = entry.Lines.Where(l => l.AccountId == inventoryAccount.Id).ToList();
        inventoryLines.Sum(l => l.Debit - l.Credit).Should().Be(report.OpeningInventoryValue);
    }

    [Fact]
    public void Post_import_report_gives_the_owner_the_counts_the_totals_and_the_skipped_reasons()
    {
        var (scope, db) = BuildApp("new-report");
        var oldPath = CreateOldDatabase();

        var result = Service(scope).RunAsync(new OldSystemImportOptions { OldDatabasePath = oldPath })
            .GetAwaiter().GetResult();
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);
        var report = result.Value;

        var owner = report.OwnerSummary;
        owner.Should().NotBeNull();
        owner!.Customers.Should().Be(db.Customers.Count());
        owner.SupplierBalances.Should().Be(db.Suppliers.Sum(s => s.Balance));
        owner.CustomerBalances.Should().Be(db.Customers.Sum(c => c.Balance));
        owner.Items.Should().Be(db.Items.Count());
        owner.JournalEntries.Should().Be(db.JournalEntries.Count());

        var markdown = report.ToMarkdown();
        markdown.Should().Contain("ملخص لصاحب المطبعة");
        markdown.Should().Contain("صفوف اتقرأت");
        // الصفوف اللي اتخطت أو اترفضت لازم تظهر بسببها، مش تختفي.
        report.TotalRejected.Should().BeGreaterThan(0);
        markdown.Should().Contain("الصفوف المرفوضة وأسبابها");
        foreach (var stage in report.Stages.Where(s => s.Rejections.Count > 0))
        {
            markdown.Should().Contain(stage.Rejections[0].Reason);
        }
    }

    [Fact]
    public void Dry_run_changes_nothing()
    {
        var (scope, db) = BuildApp("new-3");
        var oldPath = CreateOldDatabase();
        var customersBefore = db.Customers.Count();
        var entriesBefore = db.JournalEntries.Count();

        var result = Service(scope).RunAsync(new OldSystemImportOptions
        {
            OldDatabasePath = oldPath,
            DryRun = true
        }).GetAwaiter().GetResult();

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);
        result.Value.DryRun.Should().BeTrue();
        result.Value.TotalImported.Should().BeGreaterThan(0);

        db.Customers.Count().Should().Be(customersBefore);
        db.JournalEntries.Count().Should().Be(entriesBefore);
        db.ImportBatches.Count(b => b.Kind.StartsWith("old-system:")).Should().Be(0);
    }

    [Fact]
    public void Sample_database_of_the_old_shape_imports_clean_and_the_numbers_match()
    {
        var (scope, db) = BuildApp("new-sample");
        var samplePath = OldSampleFactory.Create(Path.Combine(_folder, "old-sample.db"),
            new OldSampleFactory.SampleOptions { Customers = 40, Suppliers = 20, Items = 120, Orders = 60, Seed = 7 });

        var result = Service(scope).RunAsync(new OldSystemImportOptions { OldDatabasePath = samplePath })
            .GetAwaiter().GetResult();

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);
        var report = result.Value;

        report.TotalRejected.Should().Be(0);
        report.OpeningPosted.Should().BeTrue();
        report.OpeningDebit.Should().Be(report.OpeningCredit);

        // نفس الأرقام في القاعدتين: أرصدة الأطراف، كمية المخزون، وعدد الأوامر.
        using var old = OldDatabase.Open(samplePath).Value!;
        var oldCustomers = old.Scalar("SELECT COALESCE(SUM(balance_int),0) FROM parties WHERE party_role IN ('customer','both') AND deleted_at IS NULL") / 10000m;
        var oldSuppliers = old.Scalar("SELECT COALESCE(SUM(balance_int),0) FROM parties WHERE party_role = 'supplier' AND deleted_at IS NULL") / 10000m;
        var oldQty = old.Scalar("SELECT COALESCE(SUM(qty_int),0) FROM stock_balances WHERE owner_type = 'own'") / 1000m;
        var oldSilk = old.Scalar("SELECT COUNT(*) FROM production_orders WHERE department = 'silk_screen' AND deleted_at IS NULL");
        var oldSewing = old.Scalar("SELECT COUNT(*) FROM production_orders WHERE department LIKE 'sewing%' AND deleted_at IS NULL");

        db.Customers.Sum(c => c.Balance).Should().Be(oldCustomers);
        db.Suppliers.Sum(s => s.Balance).Should().Be(oldSuppliers);
        db.StockBalances.Sum(b => b.Qty).Should().Be(oldQty);
        db.PrintingJobs.Count().Should().Be((int)oldSilk);
        db.ProductionOrders.Count().Should().Be((int)oldSewing);

        // الجداول القديمة اللي مش مغطاة بتظهر في التقرير بسبابها.
        report.UncoveredTables.Should().NotBeEmpty();
        report.UncoveredTables.Should().OnlyContain(t => t.Reason.Length > 10);
        report.CoveredTables.Should().Contain("parties").And.Contain("stock_balances");
    }

    private static (decimal Debit, decimal Credit) OldTrialBalance(OldDatabase old)
    {
        decimal debit = 0m, credit = 0m;
        foreach (var row in old.Rows("accounts"))
        {
            var type = row.Text("account_type")?.ToLowerInvariant();
            var balance = row.Money("balance_int");
            var signed = type is "asset" or "expense" ? balance : -balance;
            if (signed > 0m) debit += signed; else credit += -signed;
        }

        return (debit, credit);
    }

    [Theory]
    [InlineData(80)]
    [InlineData(0)]
    public void Trial_balance_in_the_new_database_equals_the_old_one_with_or_without_invoices(int invoices)
    {
        var (scope, db) = BuildApp($"new-tb-{invoices}");
        var samplePath = OldSampleFactory.Create(Path.Combine(_folder, $"old-tb-{invoices}.db"),
            new OldSampleFactory.SampleOptions
            {
                Customers = 60, Suppliers = 30, Items = 100, Orders = 40, Invoices = invoices, Seed = 11
            });

        var result = Service(scope).RunAsync(new OldSystemImportOptions { OldDatabasePath = samplePath })
            .GetAwaiter().GetResult();
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);
        var report = result.Value;
        report.TotalRejected.Should().Be(0);

        using var old = OldDatabase.Open(samplePath).Value!;
        var newDebit = db.JournalLines.Sum(l => l.Debit);
        var newCredit = db.JournalLines.Sum(l => l.Credit);

        // القيد لازم يفضل متوازن.
        newDebit.Should().Be(newCredit);

        // ورصيد كل حساب في الجديد = رصيده في القديم (الذمم والخزينة والموردين والمخزون).
        decimal OldBalance(string code)
        {
            var row = old.Rows("accounts").FirstOrDefault(r => r.Text("code") == code);
            if (row is null) return 0m;
            var type = row.Text("account_type")?.ToLowerInvariant();
            var balance = row.Money("balance_int");
            return type is "asset" or "expense" ? balance : -balance;
        }

        decimal NewBalance(string accountCode)
        {
            var accountId = db.Accounts.Single(a => a.Code == accountCode).Id;
            var lines = db.JournalLines.Where(l => l.AccountId == accountId);
            return lines.Sum(l => l.Debit) - lines.Sum(l => l.Credit);
        }

        Math.Abs(NewBalance("1110") - OldBalance("1100")).Should().BeLessThan(0.01m);  // الخزينة
        Math.Abs(NewBalance("1210") - OldBalance("1200")).Should().BeLessThan(0.01m);  // ذمم العملاء
        Math.Abs(NewBalance("2110") - OldBalance("2100")).Should().BeLessThan(0.01m); // ذمم الموردين (دائن = سالب)
        Math.Abs(NewBalance("1310") - OldBalance("1300")).Should().BeLessThan(0.01m);  // المخزون

        if (invoices > 0)
        {
            db.Invoices.Count(i => i.InvoiceNumber.StartsWith("INV-")).Should().Be(invoices);
            db.Invoices.Where(i => i.InvoiceNumber.StartsWith("INV-")).Should()
                .OnlyContain(i => i.JournalEntryId != null);
            report.Stage(OldSystemStages.Invoices).Imported.Should().Be(invoices);
        }
        else
        {
            db.Invoices.Count(i => i.InvoiceNumber.StartsWith("INV-")).Should().Be(0);
            report.Stage(OldSystemStages.Opening).Ran.Should().BeTrue();
        }
    }

    [Fact]
    public void Refuses_a_file_that_is_not_the_old_database()
    {
        var (scope, _) = BuildApp("new-4");
        var path = Path.Combine(_folder, "not-old.db");
        using (var connection = new SqliteConnection($"Data Source={path}"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE notes (id INTEGER PRIMARY KEY, body TEXT);";
            command.ExecuteNonQuery();
        }

        var result = Service(scope).RunAsync(new OldSystemImportOptions { OldDatabasePath = path })
            .GetAwaiter().GetResult();

        result.IsFailure.Should().BeTrue();
        result.Error.Message.Should().Contain("مش قاعدة بيانات النظام القديم");
    }

    [Fact]
    public void Refuses_an_old_database_missing_required_columns()
    {
        var (scope, _) = BuildApp("new-5");
        var path = Path.Combine(_folder, "old-partial.db");
        using (var connection = new SqliteConnection($"Data Source={path}"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE accounts (id INTEGER PRIMARY KEY, code TEXT, name TEXT, account_type TEXT);
                CREATE TABLE items (id INTEGER PRIMARY KEY, sku TEXT, name TEXT);
                CREATE TABLE stock_locations (id INTEGER PRIMARY KEY, code TEXT, name_ar TEXT);
                CREATE TABLE production_orders (id INTEGER PRIMARY KEY, order_number TEXT, customer_id INTEGER,
                    department TEXT);
                CREATE TABLE parties (id INTEGER PRIMARY KEY, code TEXT, name TEXT, party_role TEXT);
                """;
            command.ExecuteNonQuery();
        }

        var result = Service(scope).RunAsync(new OldSystemImportOptions { OldDatabasePath = path })
            .GetAwaiter().GetResult();

        result.IsFailure.Should().BeTrue();
        result.Error.Message.Should().Contain("production_orders.qty");
    }

    /// <summary>
    /// ملفات tests/fixtures في البرنامج القديم (allam_erp_deterministic.db وغيره) هي قاعدة قسم المصنع
    /// بس: orders / payments_received / raw_materials / payroll — مفيهاش دليل الحسابات ولا الأطراف.
    /// لازم تترفض بسبب واضح يقول للمستخدم إن الملف مش قاعدة المحاسبة الكاملة، وميتكتبش أي صف.
    /// </summary>
    [Fact]
    public void Refuses_the_factory_only_old_database_with_a_reason_that_names_what_is_missing()
    {
        var (scope, db) = BuildApp("new-6");
        var path = Path.Combine(_folder, "factory-only.db");
        using (var connection = new SqliteConnection($"Data Source={path}"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE orders (id INTEGER PRIMARY KEY, order_number TEXT, client_name TEXT, quantity INTEGER,
                    selling_price_per_unit REAL, date_created TEXT, status TEXT, is_deleted INTEGER);
                CREATE TABLE payments_received (id INTEGER PRIMARY KEY, order_id INTEGER, payment_date TEXT,
                    amount REAL, payment_method TEXT);
                CREATE TABLE raw_materials (id INTEGER PRIMARY KEY, category_id INTEGER, name TEXT, unit TEXT,
                    current_quantity REAL, unit_cost REAL, is_active INTEGER);
                CREATE TABLE material_categories (id INTEGER PRIMARY KEY, name TEXT);
                CREATE TABLE inventory_transactions (id INTEGER PRIMARY KEY, material_id INTEGER,
                    transaction_type TEXT, quantity REAL, unit_cost REAL, total_cost REAL, created_at TEXT);
                CREATE TABLE expenses (id INTEGER PRIMARY KEY, expense_date TEXT, category TEXT, amount REAL);
                CREATE TABLE employees (id INTEGER PRIMARY KEY, name TEXT, job_title TEXT, monthly_salary REAL);
                CREATE TABLE payroll (id INTEGER PRIMARY KEY, employee_id INTEGER, month INTEGER, year INTEGER,
                    net_pay REAL, is_paid INTEGER);
                CREATE TABLE attendance (id INTEGER PRIMARY KEY, employee_id INTEGER, work_date TEXT, status TEXT);
                CREATE TABLE production_stages (id INTEGER PRIMARY KEY, stage_name TEXT, stage_order INTEGER);
                CREATE TABLE production_entries (id INTEGER PRIMARY KEY, order_id INTEGER, stage_id INTEGER,
                    quantity INTEGER, entry_date TEXT);
                CREATE TABLE printing_jobs (id INTEGER PRIMARY KEY, order_id INTEGER, status TEXT);
                CREATE TABLE factory_settings (id INTEGER PRIMARY KEY, factory_name_ar TEXT, currency_code TEXT);
                CREATE TABLE users (id INTEGER PRIMARY KEY, username TEXT);
                CREATE TABLE roles (id INTEGER PRIMARY KEY, name TEXT);
                CREATE TABLE change_log (id INTEGER PRIMARY KEY, entity TEXT, action TEXT);
                CREATE TABLE schema_migrations (id INTEGER PRIMARY KEY, version INTEGER);
                """;
            command.ExecuteNonQuery();
        }

        var result = Service(scope).RunAsync(new OldSystemImportOptions { OldDatabasePath = path })
            .GetAwaiter().GetResult();

        result.IsFailure.Should().BeTrue();
        result.Error.Message.Should().Contain("مش قاعدة بيانات النظام القديم");
        result.Error.Message.Should().Contain("قاعدة قسم المصنع");
        result.Error.Message.Should().Contain("accounts");
        db.Customers.Count().Should().Be(0);
        db.Suppliers.Count().Should().Be(0);
        db.Items.Count().Should().Be(0);
    }

    /// <summary>
    /// العمود اللي بيتاخد عليه قرار لازم يتنقل: الرصيد الافتتاحي للمورد، وتاريخ أمر الطباعة.
    /// مطابقة أرصدة الأطراف بتحسب «الافتتاحي + المستندات» وتقارنه بالمخزّن، وأوامر السلك
    /// وربحيتها بتفلتر على OrderDate — العمودين دول كانوا بينزلوا صفر و0001-01-01.
    /// </summary>
    [Fact]
    public void Supplier_opening_balance_and_printing_order_date_survive_the_import()
    {
        var (scope, db) = BuildApp("new-columns");
        var oldPath = CreateOldDatabase();

        var result = Service(scope).RunAsync(new OldSystemImportOptions
        {
            OldDatabasePath = oldPath,
            OpeningDate = new DateOnly(2026, 12, 31)
        }).GetAwaiter().GetResult();
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);

        // المورد: الرصيد المنقول هو افتتاحيته كمان — من غير كده المطابقة بتقارن «٠ + مستندات» برقمه.
        var supplier = db.Suppliers.Single(s => s.Code == "SUP-0001");
        supplier.Balance.Should().Be(3000m);
        supplier.OpeningBalance.Should().Be(3000m);

        // الطرف المزدوج: رصيده على جانب العميل، فافتتاحية المورد صفر زي رصيده بالظبط.
        db.Suppliers.Single(s => s.Code == "BTH-0001").OpeningBalance.Should().Be(0m);

        // أمر السلك: تاريخ الأمر من start_date في القديم، مش 0001-01-01.
        db.PrintingJobs.Single(j => j.JobNumber == "SO-1").OrderDate.Should().Be(new DateOnly(2026, 2, 1));

        // نفس اللي أمر الخياطة بياخده — الاتنين من نفس عمود القديم.
        db.ProductionOrders.Single(o => o.OrderNumber == "SE-1").OrderDate.Should().Be(new DateOnly(2026, 2, 2));

        // النتيجة اللي بتفرق: مطابقة الأطراف مابقتش بتطلع فرق على المورد المستورد.
        var reconciliation = scope.ServiceProvider.GetRequiredService<AccountingReconciliationService>();
        var rows = reconciliation.PartyBalancesAsync().GetAwaiter().GetResult();
        var supplierRow = rows.Single(r => r.Kind == "supplier" && r.Code == "SUP-0001");
        supplierRow.ComputedBalance.Should().Be(supplierRow.BookBalance);
        supplierRow.IsMatched.Should().BeTrue();

        // وتقرير ربحية أوامر السلك بيلاقي الأمر في فترته (الفترة بتتفلتر على OrderDate).
        var silk = scope.ServiceProvider.GetRequiredService<SilkScreenService>();
        var profit = silk.ProfitabilityReportAsync(new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 28))
            .GetAwaiter().GetResult();
        profit.Should().Contain(r => r.JobNumber == "SO-1");
    }
}
