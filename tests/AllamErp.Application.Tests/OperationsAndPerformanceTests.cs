using AllamErp.Application.Abstractions;
using AllamErp.Application.Performance;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Drafts;
using AllamErp.Infrastructure.Performance;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Services;
using AllamErp.Shared;
using FluentAssertions;
using Xunit;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Tests;

/// <summary>
/// اختبارات الأقسام ٤ + ١٠ + ١٢: الترقيم على السيرفر، الكاش، الفهارس، المسودات، التراجع،
/// الفروع، حساب الدعم، الاحتفاظ، وسجل الإصدارات — كلها على قاعدة SQLite حقيقية.
/// </summary>
public sealed class OperationsAndPerformanceTests : IDisposable
{
    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), $"allam-test-{Guid.NewGuid():N}.db");
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"allam-ops-{Guid.NewGuid():N}");
    private readonly AppDbContext _db;
    private readonly TestClock _clock = new();

    public OperationsAndPerformanceTests()
    {
        Directory.CreateDirectory(_folder);
        _db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite($"Data Source={_databasePath}")
            .Options);
        _db.Database.EnsureCreated();
    }

    public void Dispose()
    {
        _db.Dispose();
        try
        {
            File.Delete(_databasePath);
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
            // ملف مقفول: التنظيف مش جزء من الاختبار
        }
    }

    private sealed class TestClock : IClock
    {
        public DateTime UtcNow { get; set; } = new(2026, 12, 23, 6, 0, 0, DateTimeKind.Utc);
        public DateOnly Today => DateOnly.FromDateTime(UtcNow);
    }

    private sealed class FakeAudit : IAuditWriter
    {
        public List<string> Actions { get; } = new();

        public Task WriteAsync(string action, string entityName, string? entityId, string? oldValueJson = null,
            string? newValueJson = null, string? reason = null, CancellationToken cancellationToken = default)
        {
            Actions.Add(action);
            return Task.CompletedTask;
        }

        public void Stage(string action, string entityName, string? entityId, string? oldValueJson = null,
            string? newValueJson = null, string? reason = null) => Actions.Add(action);
    }

    private sealed class FakeHasher : IPasswordHasher
    {
        public string Hash(string password) => "hash:" + password;
        public bool Verify(string password, string hash) => hash == "hash:" + password;
        public bool NeedsRehash(string hash) => false;
    }

    private async Task SeedCustomersAsync(int count)
    {
        for (var i = 1; i <= count; i++)
            _db.Customers.Add(new Customer { Code = $"C{i:0000}", Name = $"عميل {i}", Balance = 0m });
        await _db.SaveChangesAsync();
    }

    // ===== بند ٧١ و٧٢: الترقيم على السيرفر =====
    [Fact]
    public async Task Paging_counts_total_and_returns_one_page()
    {
        await SeedCustomersAsync(120);

        var page = await _db.Customers.AsNoTracking().OrderBy(c => c.Id)
            .ToPagedResultAsync(new PageRequest(2, 50));

        page.Items.Should().HaveCount(50);
        page.TotalCount.Should().Be(120);
        page.Page.Should().Be(2);
        page.HasMore.Should().BeTrue();
        page.Summary.Should().Contain("120");
    }

    [Fact]
    public async Task Paging_clamps_bad_page_requests()
    {
        await SeedCustomersAsync(3);

        var page = await _db.Customers.AsNoTracking().ToPagedResultAsync(new PageRequest(0, 100000));

        page.Page.Should().Be(1);
        page.PageSize.Should().Be(PageRequest.DefaultPageSize);
        page.Items.Should().HaveCount(3);
        page.HasMore.Should().BeFalse();
    }

    // ===== بند ٧٣: الفهارس =====
    [Fact]
    public async Task Index_service_creates_the_composite_indexes()
    {
        var monitor = new PerformanceMonitor();
        var service = new DatabaseIndexService(_db, monitor);

        // قاعدة جديدة بتتعمل من الموديل: فهارس الموديل موجودة، واللي مسجّل في HotPathIndexes بس
        // (فهارس محرك الإنتاج) الخدمة بتنشئه أول مرة. تاني نداء مابيعملش حاجة.
        await service.EnsureAsync();
        (await service.EnsureAsync()).Should().Be(0);
        (await service.ExistsAsync("IX_Invoices_InvoiceDate_CustomerId")).Should().BeTrue();
        (await service.ExistsAsync("IX_DocSequences_Year_DocType")).Should().BeTrue();
        (await service.ExistsAsync("IX_WasteLogs_ProductionOrderId")).Should().BeTrue();
        (await service.ExistsAsync("IX_PrintingQualityIssues_JobId_IssueDate")).Should().BeTrue();

        // لو فهرس اتشال (قاعدة قديمة)، الخدمة بترجّعه
        await _db.Database.ExecuteSqlRawAsync("DROP INDEX \"IX_Invoices_Status_InvoiceDate\"");
        (await service.ExistsAsync("IX_Invoices_Status_InvoiceDate")).Should().BeFalse();
        (await service.EnsureAsync()).Should().Be(1);
        (await service.ExistsAsync("IX_Invoices_Status_InvoiceDate")).Should().BeTrue();
    }

    // ===== بند ٧٦: كاش الإعدادات =====
    [Fact]
    public async Task Settings_cache_avoids_repeated_reads_and_invalidates_on_write()
    {
        _db.AppSettings.Add(new AppSetting { Key = "Company.Name", Value = "علام", DataType = "string" });
        await _db.SaveChangesAsync();

        var cache = new MemorySettingsCache();
        var settings = new SettingsService(_db, cache);

        (await settings.GetAsync("Company.Name")).Should().Be("علام");
        (await settings.GetAsync("Company.Name")).Should().Be("علام");

        cache.Misses.Should().Be(1);
        cache.Hits.Should().Be(1);

        await settings.SetAsync("Company.Name", "علام تكستايل");
        (await settings.GetAsync("Company.Name")).Should().Be("علام تكستايل");
    }

    // ===== بند ١٩٥: المسودات =====
    [Fact]
    public async Task Drafts_survive_a_restart_and_can_be_pruned()
    {
        var store = new FileDraftStore(Path.Combine(_folder, "drafts"));
        var service = new DraftService(store, _clock);

        await service.SaveAsync("Sales:new", "Sales", "فاتورة جديدة", new { Customer = 5, Qty = 120 });

        // مخزن جديد على نفس المجلد = إعادة تشغيل البرنامج
        var reopened = new DraftService(new FileDraftStore(Path.Combine(_folder, "drafts")), _clock);
        var draft = await reopened.LoadAsync<Dictionary<string, int>>("Sales:new");

        draft.Should().NotBeNull();
        draft!["Qty"].Should().Be(120);
        (await reopened.IncompleteAsync("Sales")).Should().HaveCount(1);
        (await reopened.DiscardAsync("Sales:new")).Should().BeTrue();
        (await reopened.IncompleteAsync("Sales")).Should().BeEmpty();
    }

    // ===== بند ١٩٨: التراجع =====
    [Fact]
    public async Task Undo_works_inside_the_window_and_expires_after_it()
    {
        var undo = new UndoService(_clock);
        var reversed = false;

        undo.Register("حذف سطر", () =>
        {
            reversed = true;
            return Task.FromResult(Result.Success());
        });

        undo.CanUndo.Should().BeTrue();
        (await undo.UndoLastAsync()).IsSuccess.Should().BeTrue();
        reversed.Should().BeTrue();

        undo.Register("حذف سطر تاني", () => Task.FromResult(Result.Success()));
        _clock.UtcNow = _clock.UtcNow.AddSeconds(11);

        var late = await undo.UndoLastAsync();
        late.IsFailure.Should().BeTrue();
        late.Error.Code.Should().Be("undo.none");
    }

    // ===== بند ١٩٧: رسائل الخطأ =====
    [Fact]
    public void Friendly_errors_are_arabic_actionable_and_referenced()
    {
        var concurrency = FriendlyErrors.Describe(new DbUpdateConcurrencyException("conflict"));
        concurrency.Message.Should().Contain("عدّل السجل");
        concurrency.Action.Should().NotBeNullOrWhiteSpace();
        concurrency.Reference.Should().StartWith("REF-");

        var slow = FriendlyErrors.Describe(new FriendlyErrors.QueryTooSlowException(TimeSpan.FromSeconds(5)));
        slow.Message.Should().Contain("الفلتر");
        slow.Action.Should().Contain("ضيّق");

        // قاعدة عمل من الـDomain لازم تطلع بنصها، مش «حصل خطأ غير متوقع» + رقم مرجعي.
        var domain = FriendlyErrors.Describe(
            new AllamErp.Domain.Common.DomainException("طول القماش بالمتر لازم يكون أكبر من صفر"));
        domain.Message.Should().Be("طول القماش بالمتر لازم يكون أكبر من صفر");
        domain.Message.Should().NotContain("غير متوقع");
        domain.Action.Should().NotBeNullOrWhiteSpace();
        domain.Reference.Should().StartWith("REF-");   // الرقم لسه بيتولّد للسجل
        domain.IsBusinessRule.Should().BeTrue();
        domain.Display.Should().NotContain("رقم مرجعي");  // بس مابيتعرضش للمستخدم
        concurrency.Display.Should().Contain("رقم مرجعي"); // العطل الحقيقي بيفضل بيه
    }

    // ===== بند ١٨٣: الفروع =====
    [Fact]
    public async Task Branch_links_warehouses_and_reports_its_stock()
    {
        var audit = new FakeAudit();
        var service = new BranchService(_db, _clock, audit);

        var branch = await service.CreateAsync("TANTA", "فرع طنطا");
        branch.IsSuccess.Should().BeTrue();

        var warehouse = new Warehouse { Code = "TANTA-W", NameAr = "مخزن طنطا" };
        var item = new Item { Sku = "IT-1", Name = "قماش", AvgCost = 10m };
        _db.Warehouses.Add(warehouse);
        _db.Items.Add(item);
        await _db.SaveChangesAsync();

        _db.StockBalances.Add(new StockBalance { ItemId = item.Id, WarehouseId = warehouse.Id, Qty = 25m });
        await _db.SaveChangesAsync();

        (await service.AssignWarehouseAsync(warehouse.Id, branch.Value.Id)).IsSuccess.Should().BeTrue();

        var report = await service.ReportAsync(branch.Value.Id, _clock.Today.AddDays(-30), _clock.Today);

        report.Warehouses.Should().Be(1);
        report.StockValue.Should().Be(250m);
        report.BranchName.Should().Be("فرع طنطا");

        var company = await service.ConsolidatedAsync(_clock.Today.AddDays(-30), _clock.Today);
        company.TotalStockValue.Should().Be(250m);
    }

    // ===== بند ١٨٢: حساب الدعم =====
    [Fact]
    public async Task Support_account_is_read_only_and_expires()
    {
        _db.Roles.Add(new Role { Name = "Admin", NameAr = "مدير" });
        await _db.SaveChangesAsync();

        var settings = new SettingsService(_db);
        var service = new SupportAccountService(_db, new FakeHasher(), _clock, new FakeAudit(), settings);

        var opened = await service.OpenAsync(days: 2, userName: "support01");
        opened.IsSuccess.Should().BeTrue();

        var role = await _db.Roles.FirstAsync(r => r.Name == SupportAccountService.RoleName);
        var permissions = await _db.RolePermissions.Where(p => p.RoleId == role.Id).ToListAsync();
        permissions.Should().NotBeEmpty();
        permissions.Should().OnlyContain(p => p.CanView && !p.CanCreate && !p.CanEdit && !p.CanDelete);

        (await service.ExpireDueAsync()).Should().Be(0);

        _clock.UtcNow = _clock.UtcNow.AddDays(3);
        (await service.ExpireDueAsync()).Should().Be(1);
        (await _db.Users.FirstAsync(u => u.UserName == "support01")).IsActive.Should().BeFalse();
    }

    // ===== بند ٩٠: الاحتفاظ =====
    [Fact]
    public async Task Retention_preview_counts_only_old_rows()
    {
        var settings = new SettingsService(_db);
        var policy = new RetentionPolicyService(_db, _clock, settings);

        _db.AuditLogs.Add(new AuditLog { Action = "old", EntityName = "Invoice", At = _clock.UtcNow.AddMonths(-30) });
        _db.AuditLogs.Add(new AuditLog { Action = "new", EntityName = "Invoice", At = _clock.UtcNow });
        await _db.SaveChangesAsync();

        var preview = await policy.PreviewAsync();

        preview.Counts.First(c => c.Key == "audit").Count.Should().Be(1);
        preview.Total.Should().Be(1);
        preview.Summary.Should().Contain("سجل النشاط");
    }

    // ===== بند ١٧١ و١٧٦: سجل الإصدارات =====
    [Fact]
    public async Task Version_history_records_updates_and_builds_a_rollback_plan()
    {
        var settings = new SettingsService(_db);
        var service = new VersionHistoryService(settings, _clock, new FakeAudit());

        await service.RecordAsync("1.4.0", "تحسينات الأداء", "update", "admin");
        await service.RecordAsync("1.5.0", "شاشة حالة النظام", "update", "admin");

        var history = await service.HistoryAsync();
        history.Should().HaveCount(2);
        history[0].Version.Should().Be("1.5.0");

        var plan = await service.RollbackPlanAsync();
        plan.IsSuccess.Should().BeTrue();
        plan.Value.Should().Contain("1.5.0");
    }

    // ===== بند ١٧٤: بيانات التدريب =====
    [Fact]
    public async Task Demo_data_generates_the_requested_volumes()
    {
        _db.Warehouses.Add(new Warehouse { Code = "W1", NameAr = "مخزن" });
        _db.ProductionStages.Add(new ProductionStage { Name = "قص", SortOrder = 1 });
        SeedStockAccounts();
        await _db.SaveChangesAsync();

        var service = new DemoDataService(_db, _clock, StockService());
        var result = await service.SeedAsync();

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);
        result.Value.Customers.Should().Be(50);
        result.Value.Suppliers.Should().Be(20);
        result.Value.Items.Should().Be(200);
        result.Value.ProductionOrders.Should().Be(300);
        (await service.SeedAsync()).Value.Skipped.Should().BeTrue();
    }

    /// <summary>
    /// الرصيد الافتتاحي في بيانات التدريب لازم يجي من مسار حقيقي (أمر شراء + استلام):
    /// رصيد مخزن + حركة + قيد. القيد اليدوي اللي كان بيتكتب بإيد اتشال، والفحص ده بيمنع رجوعه.
    /// </summary>
    [Fact]
    public async Task Demo_stock_comes_from_a_real_receipt_not_a_handwritten_entry()
    {
        _db.Warehouses.Add(new Warehouse { Code = "W1", NameAr = "مخزن" });
        _db.ProductionStages.Add(new ProductionStage { Name = "قص", SortOrder = 1 });
        SeedStockAccounts();
        await _db.SaveChangesAsync();

        var service = new DemoDataService(_db, _clock, StockService());
        (await service.SeedAsync()).IsSuccess.Should().BeTrue();

        (await _db.StockBalances.CountAsync()).Should().Be(200);
        (await _db.StockMovements.CountAsync()).Should().Be(200);
        (await _db.PurchaseOrders.CountAsync()).Should().Be(1);
        (await _db.GoodsReceipts.CountAsync()).Should().Be(1);

        // الرصيد اللي في المخزن = اللي اتستلم فعلًا = اللي اتطلب على أمر الشراء.
        var poQty = await _db.PurchaseOrderLines.SumAsync(l => l.Qty);
        var receiptQty = await _db.GoodsReceiptLines.SumAsync(l => l.AcceptedQty);
        var balanceQty = await _db.StockBalances.SumAsync(b => b.Qty);
        balanceQty.Should().Be(receiptQty, "رصيد المخزن لازم يساوي الكمية المستلمة");
        receiptQty.Should().Be(poQty, "الاستلام لازم يغطي أمر الشراء كله");

        var entries = await _db.JournalEntries.Include(e => e.Lines).ToListAsync();
        entries.Should().Contain(e => e.ReferenceType == nameof(GoodsReceipt));

        // القيد بقيمته الحقيقية: مجموع (كمية × سعر) على أمر الشراء.
        var receiptEntryValue = entries.Where(e => e.ReferenceType == nameof(GoodsReceipt))
            .SelectMany(e => e.Lines).Sum(l => l.Debit);
        var expectedValue = AllamErp.Domain.Calculators.RoundingPolicy.Money(
            await _db.PurchaseOrderLines.SumAsync(l => l.Qty * l.UnitPrice));
        receiptEntryValue.Should().Be(expectedValue, "قيد الاستلام لازم يساوي قيمة أمر الشراء");
        entries.Should().NotContain(e => e.ReferenceType == nameof(Item),
            "قيد المخزون الافتتاحي المصطنع اتشال — القيد بقى من الاستلام");
        entries.Sum(e => e.Lines.Sum(l => l.Debit))
            .Should().Be(entries.Sum(e => e.Lines.Sum(l => l.Credit)));
    }

    private InventoryService StockService()
    {
        var user = new FakeUser();
        user.Allowed.Add((Modules.Purchases, PermissionAction.Create));
        user.Allowed.Add((Modules.Stock, PermissionAction.Create));
        var audit = new FakeAudit();
        var posting = new JournalPostingService(_db, new DocumentSequenceService(_db), _clock, user, audit);
        return new InventoryService(_db, posting, new DocumentSequenceService(_db), new SettingsService(_db),
            audit, user, _clock, new ApprovalService(_db, user, audit, _clock));
    }

    private void SeedStockAccounts()
    {
        var chart = new (string Key, string Code, string Name, string Type, string Side)[]
        {
            (AccountKeys.Inventory, "1310", "مخزون", "asset", "debit"),
            (AccountKeys.AccountsPayable, "2110", "موردون", "liability", "credit")
        };
        foreach (var row in chart)
        {
            _db.Accounts.Add(new Account
            {
                Code = row.Code, Name = row.Name, AccountType = row.Type, NormalSide = row.Side, IsActive = true
            });
            _db.AccountMappings.Add(new AccountMapping { MappingKey = row.Key, AccountCode = row.Code });
        }

        var year = new FiscalYear
        {
            YearCode = _clock.Today.Year,
            StartDate = new DateOnly(_clock.Today.Year, 1, 1),
            EndDate = new DateOnly(_clock.Today.Year, 12, 31),
            Status = FiscalStatus.Open
        };
        for (var month = 1; month <= 12; month++)
        {
            var start = new DateOnly(_clock.Today.Year, month, 1);
            year.Periods.Add(new FiscalPeriod
            {
                PeriodNo = month,
                NameAr = start.ToString("MMMM", System.Globalization.CultureInfo.InvariantCulture),
                StartDate = start,
                EndDate = start.AddMonths(1).AddDays(-1),
                Status = FiscalStatus.Open
            });
        }
        _db.FiscalYears.Add(year);
    }

    private sealed class FakeUser : ICurrentUser
    {
        public HashSet<(string Module, PermissionAction Action)> Allowed { get; } = new();
        public int? UserId => 7;
        public string? UserName => "tester";
        public string? FullName => "مختبر";
        public string? RoleName => "محاسب";
        public bool CanViewCost => true;
        public bool HasPermission(string moduleKey, PermissionAction action) => Allowed.Contains((moduleKey, action));
        public void SignIn(SessionUser user) { }
        public void SignOut() { }
    }

    // ===== بند ٧٩: التصدير المتدفق =====
    [Fact]
    public void Streaming_excel_writes_every_row()
    {
        var path = Path.Combine(_folder, "big.xlsx");
        var rows = Enumerable.Range(1, 5000).Select(i => (IReadOnlyList<string>)new[] { i.ToString(), $"صنف {i}" });

        AllamErp.Infrastructure.Reporting.StreamingExcelWriter.Write(path, "تقرير", new[] { "الرقم", "الصنف" }, rows);

        new FileInfo(path).Length.Should().BeGreaterThan(0);
        using var document = DocumentFormat.OpenXml.Packaging.SpreadsheetDocument.Open(path, false);
        var sheet = document.WorkbookPart!.WorksheetParts.First();
        sheet.Worksheet.Descendants<DocumentFormat.OpenXml.Spreadsheet.Row>().Count().Should().Be(5001);
    }

    // ===== بند ١٧٥: دليل الشاشات =====
    [Fact]
    public void Help_catalog_covers_known_screens_and_falls_back()
    {
        var sales = HelpCatalog.For("Sales");
        sales.Steps.Should().NotBeEmpty();
        sales.ToText().Should().Contain("الخطوات");

        var unknown = HelpCatalog.For("SomeNewScreen");
        unknown.Purpose.Should().NotBeNullOrWhiteSpace();
        HelpCatalog.KnownScreens.Should().Contain("SystemStatus");
    }

    // ===== بند ١٧٨: فحص الصحة =====
    [Fact]
    public async Task Health_check_runs_and_records_its_time()
    {
        var settings = new SettingsService(_db);
        var service = new StartupHealthService(_db, _clock, settings);

        var report = await service.CheckAsync(force: true);

        report.Skipped.Should().BeFalse();
        report.Alerts.Should().NotBeNull();
        (await service.CheckAsync()).Skipped.Should().BeTrue();
    }

    // ===== بند ١٨٠: إعدادات الطباعة لكل جهاز =====
    [Fact]
    public async Task Device_print_settings_round_trip_per_user_and_machine()
    {
        var settings = new SettingsService(_db);
        var service = new DeviceSettingsService(settings);

        var saved = await service.SaveAsync(new DevicePrintSettings("admin", "SHOP-PC",
            "HP LaserJet", "XPrinter 80", null, "A5", 12, 2));
        saved.IsSuccess.Should().BeTrue();

        var loaded = await service.GetAsync("admin", "SHOP-PC");
        loaded.InvoicePrinter.Should().Be("HP LaserJet");
        loaded.ReceiptPrinter.Should().Be("XPrinter 80");
        loaded.PaperSize.Should().Be("A5");
        loaded.MarginMm.Should().Be(12);
        loaded.Copies.Should().Be(2);

        // جهاز تاني = إعداداته لوحده
        (await service.GetAsync("admin", "OFFICE-PC")).InvoicePrinter.Should().BeNull();

        (await service.SaveAsync(new DevicePrintSettings("admin", "SHOP-PC", null, null, null, "A4", 99, 1)))
            .IsFailure.Should().BeTrue();

        DeviceSettingsService.TestPageLines(loaded).Should().NotBeEmpty();
    }
}
