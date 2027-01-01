using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Services;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// إصلاحات فجوات التدقيق والصلاحيات والـN+1: حذف مسودة القيد، حذف التحويل الداخلي،
/// تعطيل معامل تحويل الوحدة، تجاوز أقل كمية في السلك، تقليم الاحتفاظ، وتكافؤ ملخص الربحية.
/// </summary>
public sealed class AuditGapFixTests : IDisposable
{
    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), $"allam-audit-{Guid.NewGuid():N}.db");
    private readonly AppDbContext _db;
    private readonly TestClock _clock = new();
    private readonly RecordingAudit _audit = new();

    public AuditGapFixTests()
    {
        _db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite($"Data Source={_databasePath}")
            .Options);
        _db.Database.EnsureCreated();
    }

    public void Dispose()
    {
        _db.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { File.Delete(_databasePath); }
        catch (IOException) { /* ملف مقفول: التنظيف مش جزء من الاختبار */ }
    }

    private sealed class TestClock : IClock
    {
        public DateTime UtcNow { get; set; } = new(2026, 12, 25, 6, 0, 0, DateTimeKind.Utc);
        public DateOnly Today => DateOnly.FromDateTime(UtcNow);
    }

    private sealed record AuditRecord(string Action, string EntityName, string? EntityId, string? OldValueJson,
        string? NewValueJson, string? Reason);

    private sealed class RecordingAudit : IAuditWriter
    {
        public List<(string Action, string? Reason)> Entries { get; } = new();

        public List<AuditRecord> Records { get; } = new();

        public Task WriteAsync(string action, string entityName, string? entityId, string? oldValueJson = null,
            string? newValueJson = null, string? reason = null, CancellationToken cancellationToken = default)
        {
            Entries.Add((action, reason));
            Records.Add(new AuditRecord(action, entityName, entityId, oldValueJson, newValueJson, reason));
            return Task.CompletedTask;
        }

        // النسخة اللي بتتسجل من غير حفظ — الاختبارات دي بتكتب على طول، فبتتسجل زي WriteAsync.
        public void Stage(string action, string entityName, string? entityId, string? oldValueJson = null,
            string? newValueJson = null, string? reason = null)
        {
            Entries.Add((action, reason));
            Records.Add(new AuditRecord(action, entityName, entityId, oldValueJson, newValueJson, reason));
        }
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

    private JournalPostingService Posting(FakeUser user) =>
        new(_db, new DocumentSequenceService(_db), _clock, user, _audit);

    [Fact]
    public async Task Retention_purge_respects_each_table_months_and_is_audited()
    {
        _db.AuditLogs.Add(new AuditLog { Action = "recent", EntityName = "Invoice", At = _clock.UtcNow.AddMonths(-2) });
        _db.AuditLogs.Add(new AuditLog { Action = "ancient", EntityName = "Invoice", At = _clock.UtcNow.AddMonths(-30) });
        _db.AppErrorLogs.Add(new AppErrorLog { Message = "old error", At = _clock.UtcNow.AddMonths(-13) });
        _db.AppErrorLogs.Add(new AppErrorLog { Message = "new error", At = _clock.UtcNow.AddMonths(-2) });
        await _db.SaveChangesAsync();

        var policy = new RetentionPolicyService(_db, _clock, new SettingsService(_db), _audit);
        // الحد الممرَّر أحدث من مدد الاحتفاظ — لازم مايمسحش اللي لسه جوه مدته.
        var result = await policy.DeleteOlderThanAsync(
            RetentionPolicyService.DefaultRules, _clock.UtcNow.AddMonths(-1));

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().Be(2);
        (await _db.AuditLogs.AsNoTracking().Select(a => a.Action).ToListAsync())
            .Should().BeEquivalentTo(new[] { "recent" });
        (await _db.AppErrorLogs.AsNoTracking().Select(e => e.Message).ToListAsync())
            .Should().BeEquivalentTo(new[] { "new error" });
        _audit.Entries.Should().Contain(e => e.Action == "retention.purge");
    }

    [Fact]
    public async Task Draft_journal_delete_needs_accounting_delete_permission_and_is_audited()
    {
        // الحسابات اللي سطور القيد بتشاور عليها — القيود الجديدة بترفض حساب مش موجود.
        _db.Accounts.AddRange(
            new Account { Code = "1100", Name = "خزينة", AccountType = "asset", NormalSide = "debit" },
            new Account { Code = "4100", Name = "إيراد مبيعات", AccountType = "revenue", NormalSide = "credit" });
        await _db.SaveChangesAsync();

        var entry = new JournalEntry
        {
            EntryNumber = "JE-1", EntryDate = _clock.Today, IsPosted = false,
            Lines = new List<JournalLine>
            {
                new() { AccountId = 1, Debit = 100m },
                new() { AccountId = 2, Credit = 100m }
            }
        };
        _db.JournalEntries.Add(entry);
        await _db.SaveChangesAsync();

        var denied = await Posting(new FakeUser()).DeleteDraftAsync(entry.Id, "مسودة غلط");
        denied.IsFailure.Should().BeTrue();
        denied.Error.Code.Should().Be("journal.permission");
        (await _db.JournalEntries.AsNoTracking().AnyAsync(e => e.Id == entry.Id)).Should().BeTrue();

        var user = new FakeUser();
        user.Allowed.Add((Modules.Accounting, PermissionAction.Delete));
        var deleted = await Posting(user).DeleteDraftAsync(entry.Id, "مسودة غلط");
        deleted.IsSuccess.Should().BeTrue(deleted.IsFailure ? deleted.Error.Message : string.Empty);
        (await _db.JournalEntries.AsNoTracking().AnyAsync(e => e.Id == entry.Id)).Should().BeFalse();
        _audit.Entries.Should().Contain(e => e.Action == "journal.draft.delete" && e.Reason == "مسودة غلط");
    }

    [Fact]
    public async Task Department_transfer_delete_needs_accounting_delete_permission()
    {
        var transfer = new DepartmentTransfer
        {
            TransferDate = _clock.Today, FromDepartment = "silk", ToDepartment = "sewing", Amount = 500m
        };
        _db.DepartmentTransfers.Add(transfer);
        await _db.SaveChangesAsync();

        DepartmentProfitService Service(FakeUser user) =>
            new(_db, new SettingsService(_db), _clock, user, _audit);

        var denied = await Service(new FakeUser()).DeleteTransferAsync(transfer.Id);
        denied.IsFailure.Should().BeTrue();
        denied.Error.Code.Should().Be("departmentProfit.transfer.permission");

        var user = new FakeUser();
        user.Allowed.Add((Modules.Accounting, PermissionAction.Delete));
        var deleted = await Service(user).DeleteTransferAsync(transfer.Id);
        deleted.IsSuccess.Should().BeTrue(deleted.IsFailure ? deleted.Error.Message : string.Empty);
        (await _db.DepartmentTransfers.IgnoreQueryFilters().AsNoTracking().FirstAsync(t => t.Id == transfer.Id)).IsDeleted.Should().BeTrue();
    }

    [Fact]
    public async Task Unit_conversion_delete_is_audited()
    {
        var conversionItem = new Item
        {
            Sku = "ITM-UOM", Name = "صنف تحويل", BaseUnit = "لفة", SalePrice = 10m, AvgCost = 5m,
            IsActive = true, CreatedAt = _clock.UtcNow
        };
        _db.Items.Add(conversionItem);
        await _db.SaveChangesAsync();

        var conversion = new ItemUnitConversion
        {
            ItemId = conversionItem.Id, FromUnit = "لفة", ToUnit = "متر", Factor = 50m, IsActive = true
        };
        _db.ItemUnitConversions.Add(conversion);
        await _db.SaveChangesAsync();

        var user = new FakeUser();
        user.Allowed.Add((Modules.Items, PermissionAction.Edit));
        var inventory = new InventoryService(_db, Posting(user), new DocumentSequenceService(_db),
            new SettingsService(_db), _audit, user, _clock,
            new ApprovalService(_db, user, _audit, _clock));

        var result = await inventory.DeleteUnitConversionAsync(conversion.Id);
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);
        _audit.Entries.Should().Contain(e => e.Action == "stock.unit.delete");
    }

    [Fact]
    public async Task Silk_minimum_override_is_audited_on_create_without_setup_and_on_update()
    {
        var customer = new Customer { Code = "C-SILK", Name = "عميل سلك", CreatedAt = _clock.UtcNow };
        _db.Customers.Add(customer);
        await _db.SaveChangesAsync();

        var user = new FakeUser();
        user.Allowed.Add((Modules.Printing, PermissionAction.Edit));
        var silk = new SilkScreenService(_db, _clock, user, _audit, new DocumentSequenceService(_db),
            Posting(user), new SettingsService(_db));

        SilkJobRequest Request(int qty) => new(
            null, customer.Id, "شعار", qty, 1, 1, "بلاستيزول", "صدر", "77", "160", null,
            false, false, null, 5m, new SilkScreenCostingParams(InkCostPerKg: 100m, InkGramsPerPrint: 5m, FilmCostPerColor: 50m, EmulsionCostPerScreen: 40m, LaborCostPerPiece: 1m, ElectricityCostPerPiece: 0.5m, CleaningSolventsCostTotal: 20m),
            Setup: null, MinQtyOverrideReason: "عينة للعميل");

        var created = await silk.CreateAsync(Request(50));
        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : string.Empty);
        _audit.Entries.Count(e => e.Action == "silk.minimumOverride").Should().Be(1);

        var updated = await silk.UpdateAsync(created.Value.Id, Request(60));
        updated.IsSuccess.Should().BeTrue(updated.IsFailure ? updated.Error.Message : string.Empty);
        _audit.Entries.Count(e => e.Action == "silk.minimumOverride").Should().Be(2);
    }

    [Fact]
    public async Task Profitability_summary_matches_per_order_and_per_job_calculations()
    {
        var today = _clock.Today;
        var customer = new Customer { Code = "C-PROF", Name = "عميل ربحية", CreatedAt = _clock.UtcNow };
        _db.Customers.Add(customer);
        await _db.SaveChangesAsync();

        var order = new ProductionOrder
        {
            OrderNumber = "PO-1", CustomerId = customer.Id, OrderDate = today, DueDate = today,
            Qty = 100, SalePrice = 20m, EstimatedCost = 999m
        };
        var estimatedOrder = new ProductionOrder
        {
            OrderNumber = "PO-2", CustomerId = customer.Id, OrderDate = today, DueDate = today,
            Qty = 10, SalePrice = 30m, EstimatedCost = 123m
        };
        _db.ProductionOrders.AddRange(order, estimatedOrder);
        await _db.SaveChangesAsync();

        var linkedJob = new PrintingJob
        {
            JobNumber = "PJ-1", CustomerId = customer.Id, ProductionOrderId = order.Id,
            QtyRequired = 100, QtyPrinted = 90, SalePricePerPiece = 5m, CreatedAt = _clock.UtcNow
        };
        var standaloneJob = new PrintingJob
        {
            JobNumber = "PJ-2", CustomerId = customer.Id,
            QtyRequired = 300, QtyPrinted = 0, SalePricePerPiece = 3m, CreatedAt = _clock.UtcNow
        };
        _db.PrintingJobs.AddRange(linkedJob, standaloneJob);
        await _db.SaveChangesAsync();

        _db.PrintingCostLines.AddRange(
            new PrintingCostLine { JobId = linkedJob.Id, Category = "حبر", Amount = 200m },
            new PrintingCostLine { JobId = standaloneJob.Id, Category = "حبر", Amount = 150m });
        // مرحلة الطباعة: الأجر بيتنسب للشغلانة عن طريقها (قاعدة PrintingJobLabour).
        var printStage = await _db.ProductionStages.FirstOrDefaultAsync(s => s.Name == "طباعة");
        if (printStage is null)
        {
            printStage = new ProductionStage { Name = "طباعة", IsActive = true, SortOrder = 200 };
            _db.ProductionStages.Add(printStage);
            await _db.SaveChangesAsync();
        }
        // أجر المرحلة بقى على ProductionLog بتاع أمر الإنتاج المربوط (مصدر واحد) — نفس الرقم ٨٠.
        _db.ProductionLogs.Add(new ProductionLog
            { ProductionOrderId = order.Id, StageId = printStage.Id, WorkDate = today, Wage = 80m });
        _db.ProductionLogs.Add(new ProductionLog
            { ProductionOrderId = order.Id, WorkDate = today, Wage = 300m });
        _db.WasteLogs.Add(new WasteLog
            { ProductionOrderId = order.Id, WorkDate = today, Qty = 2, CostValue = 25m });
        _db.DeliveryNotes.Add(new DeliveryNote
            { DeliveryNumber = "DN-1", ProductionOrderId = order.Id, DeliveryDate = today, Qty = 80 });

        // الصرف بيشاور على صنف ومخزن — القيود الجديدة بترفض صف مش موجود.
        var issueItem = new Item
        {
            Sku = "ITM-ISSUE-PROF", Name = "صنف صرف", BaseUnit = "متر", SalePrice = 10m, AvgCost = 5m,
            IsActive = true, CreatedAt = _clock.UtcNow
        };
        var issueWarehouse = new Warehouse { Code = "W-ISSUE-PROF", NameAr = "مخزن صرف" };
        _db.Items.Add(issueItem);
        _db.Warehouses.Add(issueWarehouse);
        await _db.SaveChangesAsync();
        var sewingIssue = new MaterialIssue
            { IssueNumber = "MI-1", ProductionOrderId = order.Id, IssueDate = today, WarehouseId = issueWarehouse.Id };
        var printingIssue = new MaterialIssue
            { IssueNumber = "MI-2", ProductionOrderId = 0, PrintingJobId = linkedJob.Id, IssueDate = today, WarehouseId = issueWarehouse.Id };
        _db.MaterialIssues.AddRange(sewingIssue, printingIssue);
        await _db.SaveChangesAsync();
        _db.MaterialIssueLines.AddRange(
            new MaterialIssueLine { IssueId = sewingIssue.Id, ItemId = issueItem.Id, Qty = 1m, TotalCost = 400m },
            new MaterialIssueLine { IssueId = printingIssue.Id, ItemId = issueItem.Id, Qty = 1m, TotalCost = 60m });
        await _db.SaveChangesAsync();

        var service = new ProfitabilityService(_db);
        var summary = await service.SummaryAsync(today, today);

        foreach (var row in summary.Orders)
            row.Should().BeEquivalentTo(await service.OrderProfitAsync(row.OrderId));
        foreach (var row in summary.Jobs)
            row.Should().BeEquivalentTo(await service.JobProfitAsync(row.JobId));

        // المرتبط تكلفته جوه الأمر مرة واحدة، والمستقل بس هو اللي يدخل إيراد الطباعة.
        summary.Orders.Single(o => o.OrderId == order.Id).LinkedPrintingCost.Should().Be(340m);
        summary.PrintingRevenue.Should().Be(900m);
    }

    [Fact]
    public async Task Party_merge_audits_the_duplicate_name_and_code_not_just_its_id()
    {
        _db.Customers.Add(new Customer { Id = 1, Code = "C-001", Name = "أحمد محمود" });
        _db.Customers.Add(new Customer { Id = 2, Code = "C-002", Name = "أحمد محمود (مكرر)" });
        await _db.SaveChangesAsync();

        var service = new PartiesQueryService(_db, _clock, new FakeUser(), _audit);
        var merged = await service.MergePartiesAsync("customer", 1, 2, "نفس العميل اتسجل مرتين");
        merged.IsSuccess.Should().BeTrue(merged.IsFailure ? merged.Error.Message : string.Empty);

        var record = _audit.Records.Should().ContainSingle(r => r.Action == "party.merge").Which;
        record.EntityName.Should().Be(nameof(Customer));
        record.EntityId.Should().Be("1");
        record.Reason.Should().Be("نفس العميل اتسجل مرتين", "السجل لازم يقول ليه اتحذف/اتدمج");
        record.OldValueJson.Should().Contain("C-002", "كود المكرر لازم يبقى في السجل")
            .And.Contain("أحمد محمود (مكرر)", "واسمه كمان، مش المعرّف بس");
        record.NewValueJson.Should().Contain("merged_into=1");

        var duplicate = await _db.Customers.IgnoreQueryFilters().FirstAsync(c => c.Id == 2);
        duplicate.IsDeleted.Should().BeTrue("المكرر بيتقفل مش بيتشال من القاعدة");
    }
}
