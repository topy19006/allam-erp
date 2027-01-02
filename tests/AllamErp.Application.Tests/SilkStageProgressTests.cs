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
/// سجل مراحل السلك بيمشي على أمر الإنتاج المربوط (ProductionService.LogBatchAsync) — يعني
/// تقدّم المرحلة في <see cref="OrderStageProgress"/> ولوحة الإنتاج والتكلفة كلهم بيقروا من
/// مصدر واحد. الاختبارات دي بتمسك الحالة اللي كان فيها الرقم بيتكتب في مكانين.
/// </summary>
public sealed class SilkStageProgressTests : IDisposable
{
    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), $"allam-silk-stage-{Guid.NewGuid():N}.db");
    private readonly AppDbContext _db;
    private readonly TestClock _clock = new();
    private readonly RecordingAudit _audit = new();

    public SilkStageProgressTests()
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

    private sealed class RecordingAudit : IAuditWriter
    {
        public List<(string Action, string? Reason)> Entries { get; } = new();

        public Task WriteAsync(string action, string entityName, string? entityId, string? oldValueJson = null,
            string? newValueJson = null, string? reason = null, CancellationToken cancellationToken = default)
        {
            Entries.Add((action, reason));
            return Task.CompletedTask;
        }

        public void Stage(string action, string entityName, string? entityId, string? oldValueJson = null,
            string? newValueJson = null, string? reason = null) => Entries.Add((action, reason));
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

    private async Task<Customer> CustomerAsync(string code)
    {
        var customer = new Customer { Code = code, Name = "عميل سلك", CreatedAt = _clock.UtcNow };
        _db.Customers.Add(customer);
        await _db.SaveChangesAsync();
        return customer;
    }

    private SilkScreenService Silk(FakeUser user) =>
        new(_db, _clock, user, _audit, new DocumentSequenceService(_db), Posting(user), new SettingsService(_db));

    private static SilkJobRequest Request(int customerId, int qty) => new(
        null, customerId, "شعار", qty, 1, 1, "بلاستيزول", "صدر", "77", "160", null,
        false, false, null, 5m,
        new SilkScreenCostingParams(InkCostPerKg: 100m, InkGramsPerPrint: 5m, FilmCostPerColor: 50m,
            EmulsionCostPerScreen: 40m, LaborCostPerPiece: 1m, ElectricityCostPerPiece: 0.5m,
            CleaningSolventsCostTotal: 20m),
        Setup: null, MinQtyOverrideReason: null);

    [Fact]
    public async Task Edit_loads_the_saved_job_and_recalculates_the_cost()
    {
        var customer = await CustomerAsync("C-EDIT");
        var user = new FakeUser();
        user.Allowed.Add((Modules.Printing, PermissionAction.Create));
        user.Allowed.Add((Modules.Printing, PermissionAction.Edit));
        var silk = Silk(user);

        var created = await silk.CreateAsync(Request(customer.Id, 250) with { SellingPricePerPiece = 9m });
        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : string.Empty);
        var job = created.Value;

        // التحميل: كل حقل محفوظ بيرجع زي ما هو.
        var detail = await silk.GetAsync(job.Id);
        detail.Should().NotBeNull();
        detail!.QtyRequired.Should().Be(250);
        detail.JobTitle.Should().Be("شعار");
        detail.SellingPricePerPiece.Should().Be(9m);
        detail.Limits.CanEdit.Should().BeTrue();
        detail.Limits.CanEditQty.Should().BeTrue("لسه مفيش إنتاج ولا دفعات");

        // التعديل: الكمية اتغيّرت ⇒ التكلفة للقطعة لازم تتحسب من جديد مش تفضل القديمة.
        var costBefore = detail.CostPerPiece;
        var updated = await silk.UpdateAsync(job.Id, Request(customer.Id, 400) with { SellingPricePerPiece = 8m });
        updated.IsSuccess.Should().BeTrue(updated.IsFailure ? updated.Error.Message : string.Empty);
        updated.Value.QtyRequired.Should().Be(400);
        updated.Value.SalePricePerPiece.Should().Be(8m);
        updated.Value.CostPerPiece.Should().NotBe(costBefore, "التكلفة بتتحسب على الكمية الجديدة");
        var expected = SilkScreenCosting.Calculate(new SilkScreenCostingParams(
            Quantity: 400, ColorsCount: 1, ScreensCount: 1, InkCostPerKg: 100m, InkGramsPerPrint: 5m,
            FilmCostPerColor: 50m, EmulsionCostPerScreen: 40m, LaborCostPerPiece: 1m,
            ElectricityCostPerPiece: 0.5m, CleaningSolventsCostTotal: 20m,
            SellingPricePerPiece: 8m)).TotalUnitCost;
        updated.Value.CostPerPiece.Should().Be(expected, "نفس مولّد التكلفة المستخدم في الشاشة");
    }

    [Fact]
    public async Task Saved_costing_inputs_come_back_on_edit_and_reproduce_the_saved_cost()
    {
        var customer = await CustomerAsync("C-EDIT-COST");
        var user = new FakeUser();
        user.Allowed.Add((Modules.Printing, PermissionAction.Create));
        user.Allowed.Add((Modules.Printing, PermissionAction.Edit));
        var silk = Silk(user);

        var created = await silk.CreateAsync(Request(customer.Id, 300) with { SellingPricePerPiece = 9m });
        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : string.Empty);
        var job = created.Value;

        // التكلفة اتحسبت بمدخلات معيّنة — لازم المدخلات دي تتسجل مع الأمر.
        var detail = await silk.GetAsync(job.Id);
        detail!.Costing.Should().NotBeNull("الأوامر الجديدة بتحفظ مدخلات حاسبتها");
        detail.Costing!.InkCostPerKg.Should().Be(100m);
        detail.Costing.InkGramsPerPrint.Should().Be(5m);
        detail.Costing.FilmCostPerColor.Should().Be(50m);
        detail.Costing.EmulsionCostPerScreen.Should().Be(40m);
        detail.Costing.LaborCostPerPiece.Should().Be(1m);
        detail.Costing.ElectricityCostPerPiece.Should().Be(0.5m);
        detail.Costing.CleaningSolventsCostTotal.Should().Be(20m);

        // إعادة الحساب من المدخلات المحفوظة لازم تطلع نفس التكلفة المحفوظة بالظبط.
        var recomputed = SilkScreenCosting.Calculate(detail.Costing with
        {
            Quantity = detail.QtyRequired,
            ColorsCount = detail.ColorsCount,
            ScreensCount = detail.ScreensCount,
            SellingPricePerPiece = detail.SellingPricePerPiece
        });
        recomputed.TotalUnitCost.Should().Be(detail.CostPerPiece,
            "المدخلات المحفوظة لازم تعيد إنتاج نفس الرقم — وإلا الرقم بلا مصدر");

        // والأمر المقفول: التعديل ممنوع، بس المدخلات لسه مقروءة (المصدر مش بيتقفل).
        var closed = await _db.PrintingJobs.FirstAsync(j => j.Id == job.Id);
        closed.ClosedAt = _clock.UtcNow;
        await _db.SaveChangesAsync();
        var afterClose = await silk.GetAsync(job.Id);
        afterClose!.Limits.CanEdit.Should().BeFalse();
        afterClose.Costing!.FilmCostPerColor.Should().Be(50m);
    }

    [Fact]
    public async Task Edit_blocks_qty_after_production_but_allows_price()
    {
        var customer = await CustomerAsync("C-EDIT-PROD");
        var user = new FakeUser();
        user.Allowed.Add((Modules.Printing, PermissionAction.Create));
        user.Allowed.Add((Modules.Printing, PermissionAction.Edit));
        var silk = Silk(user);

        var created = await silk.CreateAsync(Request(customer.Id, 200));
        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : string.Empty);
        var job = created.Value;
        (await silk.LogProductionAsync(job.Id, 50, 0)).IsSuccess.Should().BeTrue();

        var limits = await silk.EditLimitsAsync((await _db.PrintingJobs.AsNoTracking().FirstAsync(j => j.Id == job.Id)));
        limits.CanEdit.Should().BeTrue("الأمر مش مقفول");
        limits.CanEditQty.Should().BeFalse("بداية الإنتاج بتقفل الكمية");
        limits.CanEditPrice.Should().BeTrue("السعر لسه مسموح قبل التحصيل");

        var qtyChange = await silk.UpdateAsync(job.Id, Request(customer.Id, 250));
        qtyChange.IsFailure.Should().BeTrue();
        qtyChange.Error.Code.Should().Be("silk.lockedQty");

        var priceChange = await silk.UpdateAsync(job.Id, Request(customer.Id, 200) with { SellingPricePerPiece = 7m });
        priceChange.IsSuccess.Should().BeTrue(priceChange.IsFailure ? priceChange.Error.Message : string.Empty);
    }

    [Fact]
    public async Task Edit_blocks_price_after_a_payment_and_blocks_everything_when_closed()
    {
        var customer = await CustomerAsync("C-EDIT-PAID");
        var user = new FakeUser();
        user.Allowed.Add((Modules.Printing, PermissionAction.Create));
        user.Allowed.Add((Modules.Printing, PermissionAction.Edit));
        var silk = Silk(user);

        var created = await silk.CreateAsync(Request(customer.Id, 250));
        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : string.Empty);
        var job = created.Value;

        _db.PrintingOrderPayments.Add(new PrintingOrderPayment
        {
            JobId = job.Id, Amount = 100m, PaymentDate = _clock.Today, Method = "cash", CreatedAt = _clock.UtcNow
        });
        await _db.SaveChangesAsync();

        var priceChange = await silk.UpdateAsync(job.Id, Request(customer.Id, 250) with { SellingPricePerPiece = 6m });
        priceChange.IsFailure.Should().BeTrue();
        priceChange.Error.Code.Should().Be("silk.lockedPrice");

        // المقفول: مفيش أي تعديل، حتى الملاحظات.
        var closed = await _db.PrintingJobs.FirstAsync(j => j.Id == job.Id);
        closed.ClosedAt = _clock.UtcNow;
        await _db.SaveChangesAsync();

        var anyChange = await silk.UpdateAsync(job.Id, Request(customer.Id, 250));
        anyChange.IsFailure.Should().BeTrue();
        anyChange.Error.Code.Should().Be("silk.locked");
    }

    [Fact]
    public async Task Quick_run_beyond_the_order_qty_is_logged_and_moves_the_counter_by_what_was_logged()
    {
        var customer = await CustomerAsync("C-OVER");
        var user = new FakeUser();
        user.Allowed.Add((Modules.Printing, PermissionAction.Create));
        user.Allowed.Add((Modules.Printing, PermissionAction.Edit));
        var silk = Silk(user);

        var created = await silk.CreateAsync(Request(customer.Id, 500));
        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : string.Empty);
        var job = created.Value;

        // طبع زيادة عن الأمر واقع في المطابع (هالك بعد الطباعة) — لازم يتسجل، مش يترمي.
        var over = await silk.LogProductionAsync(job.Id, 520, 5);
        over.IsSuccess.Should().BeTrue(over.IsFailure ? over.Error.Message : string.Empty);

        var saved = await _db.PrintingJobs.AsNoTracking().FirstAsync(j => j.Id == job.Id);
        saved.QtyPrinted.Should().Be(520, "العدّاد يساوي اللي اتسجل فعلًا");
        saved.DefectQty.Should().Be(5);

        var orderId = (await _db.PrintingJobs.AsNoTracking().FirstAsync(j => j.Id == job.Id)).ProductionOrderId;
        var logs = await _db.ProductionLogs.AsNoTracking()
            .Where(l => l.ProductionOrderId == orderId!.Value).ToListAsync();
        logs.Should().HaveCount(1, "السطر لازم يتسجل حتى لو الكمية أكبر من الأمر");
        logs.Sum(l => l.QtyGood).Should().Be(520, "مجموع السجلات يساوي عدّاد الأمر");
    }

    [Fact]
    public async Task Stage_log_beyond_the_remaining_capacity_fails_with_an_actionable_message()
    {
        var customer = await CustomerAsync("C-CAP");
        var user = new FakeUser();
        user.Allowed.Add((Modules.Printing, PermissionAction.Create));
        user.Allowed.Add((Modules.Printing, PermissionAction.Edit));
        var silk = Silk(user);

        var created = await silk.CreateAsync(Request(customer.Id, 300));
        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : string.Empty);
        var job = created.Value;

        var first = await silk.LogStageProductionAsync(job.Id, "طباعة", 300, 300, 0, 0m, null, 0);
        first.IsSuccess.Should().BeTrue(first.IsFailure ? first.Error.Message : string.Empty);

        // دورة زيادة عن سعة المرحلة: لازم تفشل برسالة مفهومة، مش نجاح صامت.
        var over = await silk.LogStageProductionAsync(job.Id, "طباعة", 10, 10, 0, 0m, null, 0);
        over.IsFailure.Should().BeTrue("الزيادة عن السعة لازم تفشل مش تعدّي بصمت");
        over.Error.Code.Should().Be("silk.capacity");
        over.Error.Message.Should().Contain("قلّل الكمية", "الرسالة لازم تقول للعامل يعمل إيه");

        var orderId = (await _db.PrintingJobs.AsNoTracking().FirstAsync(j => j.Id == job.Id)).ProductionOrderId;
        var logs = await _db.ProductionLogs.AsNoTracking()
            .Where(l => l.ProductionOrderId == orderId!.Value).CountAsync();
        logs.Should().Be(1, "الدورة المرفوضة ما تسجّلش سطر");

        var afterReject = await _db.PrintingJobs.AsNoTracking().FirstAsync(j => j.Id == job.Id);
        afterReject.QtyPrinted.Should().Be(300, "العدّاد مايتغيّرش بالدورة المرفوضة");
    }

    [Fact]
    public async Task Stage_log_keeps_the_worker_note_on_the_production_log()
    {
        var customer = await CustomerAsync("C-NOTE");
        var user = new FakeUser();
        user.Allowed.Add((Modules.Printing, PermissionAction.Create));
        user.Allowed.Add((Modules.Printing, PermissionAction.Edit));
        var silk = Silk(user);

        var created = await silk.CreateAsync(Request(customer.Id, 300));
        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : string.Empty);
        var job = created.Value;

        // ملاحظة العامل على الدورة: القديم كان بيحفظها مع كل دورة، والجديد كان بيرميها.
        var logged = await silk.LogStageProductionAsync(job.Id, "طباعة", 100, 100, 0, 0m, null, 0,
            "الحبر غامق على القماش الغامق");
        logged.IsSuccess.Should().BeTrue(logged.IsFailure ? logged.Error.Message : string.Empty);

        var orderId = (await _db.PrintingJobs.AsNoTracking().FirstAsync(j => j.Id == job.Id)).ProductionOrderId;
        var log = await _db.ProductionLogs.AsNoTracking()
            .FirstAsync(l => l.ProductionOrderId == orderId!.Value);
        log.Notes.Should().Be("الحبر غامق على القماش الغامق", "الملاحظة لازم تتسجل على سجل الإنتاج");
        log.DefectReason.Should().BeNull("الملاحظة مش سبب هالك — تقرير أسباب الهالك بيعمل GroupBy على DefectReason");

        // وملاحظة فاضية تفضل NULL مش سلسلة فاضية.
        var blank = await silk.LogStageProductionAsync(job.Id, "طباعة", 10, 10, 0, 0m, null, 0, "   ");
        blank.IsSuccess.Should().BeTrue();
        var notes = await _db.ProductionLogs.AsNoTracking()
            .Where(l => l.ProductionOrderId == orderId!.Value).OrderBy(l => l.Id)
            .Select(l => l.Notes).ToListAsync();
        notes.Should().HaveCount(2, "كل دورة بتسجّل سطر: " + string.Join(" | ", notes));
        notes[1].Should().BeNull("ملاحظة فاضية تتسجل NULL مش سلسلة فاضية");
    }

    [Fact]
    public async Task Stage_log_records_on_the_production_order_updates_progress_and_is_audited()
    {
        var customer = await CustomerAsync("C-STAGE");
        var user = new FakeUser();
        user.Allowed.Add((Modules.Printing, PermissionAction.Create));
        user.Allowed.Add((Modules.Printing, PermissionAction.Edit));
        var silk = Silk(user);

        var created = await silk.CreateAsync(Request(customer.Id, 600));
        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : string.Empty);
        var job = created.Value;

        var logged = await silk.LogStageProductionAsync(job.Id, "طباعة", 600, 600, 5, 0.5m, null, 0);
        logged.IsSuccess.Should().BeTrue(logged.IsFailure ? logged.Error.Message : string.Empty);

        _audit.Entries.Should().Contain(e => e.Action == "silk.stage.production");

        var orderId = (await _db.PrintingJobs.AsNoTracking().FirstAsync(j => j.Id == job.Id)).ProductionOrderId;
        orderId.Should().NotBeNull("أمر السلك لازم يبقى له أمر إنتاج مربوط");

        var order = await _db.ProductionOrders.AsNoTracking().Include(o => o.StageProgress)
            .FirstAsync(o => o.Id == orderId!.Value);
        var stageNames = await _db.ProductionStages.AsNoTracking()
            .ToDictionaryAsync(s => s.Id, s => s.Name);
        var printProgress = order.StageProgress.First(p => stageNames[p.StageId] == "طباعة");
        printProgress.QtyCompleted.Should().Be(600, "تقدّم المرحلة لازم يتحدّث من سجل أمر الإنتاج");
        printProgress.Status.Should().Be("completed");

        var logs = await _db.ProductionLogs.AsNoTracking()
            .Where(l => l.ProductionOrderId == order.Id).ToListAsync();
        logs.Should().ContainSingle();
        logs[0].QtyGood.Should().Be(600);
        logs[0].QtyDefect.Should().Be(5);
        logs[0].Wage.Should().Be(300m, "٦٠٠ × ٠٫٥");

        var printed = (await _db.PrintingJobs.AsNoTracking().FirstAsync(j => j.Id == job.Id)).QtyPrinted;
        printed.Should().Be(600, "الكمية المطبوعة بتتحسب من مخرج المراحل مش من سطر لوحده");

        var costs = await new PrintingJobCostService(_db).ComputeAsync(new[] { job.Id });
        costs[job.Id].Labour.Should().Be(300m, "أجر المرحلة لازم يدخل التعريف الواحد للتكلفة");
        costs[job.Id].LaborRecorded.Should().BeTrue();
    }

    [Fact]
    public async Task Monthly_report_counts_linked_order_labour_once_and_matches_the_department_summary()
    {
        var customer = await CustomerAsync("C-PROF");
        var today = _clock.Today;
        var order = new ProductionOrder
        {
            OrderNumber = "PO-PROF", CustomerId = customer.Id, Department = Departments.Silk,
            OrderDate = today, DueDate = today, Qty = 100, SalePrice = 20m, EstimatedCost = 999m
        };
        _db.ProductionOrders.Add(order);
        await _db.SaveChangesAsync();

        var job = new PrintingJob
        {
            JobNumber = "PJ-PROF", CustomerId = customer.Id, ProductionOrderId = order.Id,
            QtyRequired = 100, QtyPrinted = 90, SalePricePerPiece = 5m, CreatedAt = _clock.UtcNow
        };
        _db.PrintingJobs.Add(job);
        await _db.SaveChangesAsync();

        _db.PrintingCostLines.Add(new PrintingCostLine { JobId = job.Id, Category = "حبر", Amount = 200m });
        // مرحلة الطباعة: الأجر بيتنسب للشغلانة عن طريقها (قاعدة PrintingJobLabour).
        var printStage = await _db.ProductionStages.FirstOrDefaultAsync(s => s.Name == "طباعة");
        if (printStage is null)
        {
            printStage = new ProductionStage { Name = "طباعة", IsActive = true, SortOrder = 200 };
            _db.ProductionStages.Add(printStage);
            await _db.SaveChangesAsync();
        }
        // أجر المرحلة على سجل أمر الإنتاج المربوط (مرحلة الطباعة) — نفس الرقم ٨٠.
        _db.ProductionLogs.Add(new ProductionLog
            { ProductionOrderId = order.Id, StageId = printStage.Id, WorkDate = today, Wage = 80m });
        _db.ProductionLogs.Add(new ProductionLog { ProductionOrderId = order.Id, WorkDate = today, Wage = 300m });
        _db.WasteLogs.Add(new WasteLog { ProductionOrderId = order.Id, WorkDate = today, Qty = 2, CostValue = 25m });
        _db.DeliveryNotes.Add(new DeliveryNote
            { DeliveryNumber = "DN-PROF", ProductionOrderId = order.Id, DeliveryDate = today, Qty = 80 });
        // الصرف بيشاور على صنف ومخزن — القيود الجديدة بترفض صف مش موجود.
        var issueItem = new Item
        {
            Sku = "ITM-ISSUE-SILK", Name = "صنف صرف", BaseUnit = "متر", SalePrice = 10m, AvgCost = 5m,
            IsActive = true, CreatedAt = _clock.UtcNow
        };
        var issueWarehouse = new Warehouse { Code = "W-ISSUE-SILK", NameAr = "مخزن صرف" };
        _db.Items.Add(issueItem);
        _db.Warehouses.Add(issueWarehouse);
        await _db.SaveChangesAsync();
        var sewingIssue = new MaterialIssue
            { IssueNumber = "MI-PROF", ProductionOrderId = order.Id, IssueDate = today, WarehouseId = issueWarehouse.Id };
        var jobIssue = new MaterialIssue
            { IssueNumber = "MI-PROF-JOB", ProductionOrderId = 0, PrintingJobId = job.Id, IssueDate = today, WarehouseId = issueWarehouse.Id };
        _db.MaterialIssues.AddRange(sewingIssue, jobIssue);
        await _db.SaveChangesAsync();
        _db.MaterialIssueLines.AddRange(
            new MaterialIssueLine { IssueId = sewingIssue.Id, ItemId = issueItem.Id, Qty = 1m, TotalCost = 400m },
            new MaterialIssueLine { IssueId = jobIssue.Id, ItemId = issueItem.Id, Qty = 1m, TotalCost = 60m });
        await _db.SaveChangesAsync();

        var summary = await new ProfitabilityService(_db).SummaryAsync(today, today);
        var monthly = await new ReportsAnalyticsService(_db, _clock).ProfitabilityAsync(today, today);

        var orderRow = summary.Orders.Single(o => o.OrderId == order.Id);
        var jobRow = summary.Jobs.Single(j => j.JobId == job.Id);
        var monthlyRow = monthly.Rows.Single(r => r.OrderNumber == order.OrderNumber);

        // ٤٠٠ خياطة + ٣٠٠ أجور إنتاج + ٢٥ هالك + ٣٤٠ حصة الطباعة = ١٬٠٦٥ (الأجر مرة واحدة)
        orderRow.TotalCost.Should().Be(1065m);
        orderRow.LinkedPrintingCost.Should().Be(340m);
        jobRow.Cost.Should().Be(640m, "الشغلانة في شاشتها بتحمل أجور مراحلها");

        monthlyRow.Cost.Should().Be(orderRow.TotalCost,
            "تقرير الشهر لازم يقول نفس رقم ملخص القسم — الأجر مايتحسبش مرتين");
        monthlyRow.Profit.Should().Be(orderRow.Profit);
    }

    /// <summary>أمر إنتاج السلك هو اللي بيحمل مراحل الشغلانة — فأجوره جزء من تكلفتها.</summary>
    [Fact]
    public async Task Linked_silk_order_labour_is_part_of_the_job_cost()
    {
        var customer = await CustomerAsync("C-SILK-LAB");
        var order = new ProductionOrder
        {
            OrderNumber = "PO-SILK", CustomerId = customer.Id, Department = Departments.Silk,
            OrderDate = _clock.Today, DueDate = _clock.Today, Qty = 100, SalePrice = 20m
        };
        _db.ProductionOrders.Add(order);
        await _db.SaveChangesAsync();

        var job = new PrintingJob
        {
            JobNumber = "PJ-SILK", CustomerId = customer.Id, ProductionOrderId = order.Id,
            QtyRequired = 100, QtyPrinted = 100, SalePricePerPiece = 5m, CreatedAt = _clock.UtcNow
        };
        _db.PrintingJobs.Add(job);
        await _db.SaveChangesAsync();

        // مرحلة الطباعة: الأجر بيتنسب للشغلانة عن طريقها (قاعدة PrintingJobLabour).
        var printStage = await _db.ProductionStages.FirstOrDefaultAsync(s => s.Name == "طباعة");
        if (printStage is null)
        {
            printStage = new ProductionStage { Name = "طباعة", IsActive = true, SortOrder = 200 };
            _db.ProductionStages.Add(printStage);
            await _db.SaveChangesAsync();
        }
        _db.ProductionLogs.AddRange(
            new ProductionLog { ProductionOrderId = order.Id, StageId = printStage.Id, WorkDate = _clock.Today, Wage = 500m },
            new ProductionLog { ProductionOrderId = order.Id, WorkDate = _clock.Today, Wage = 300m });
        await _db.SaveChangesAsync();

        var costs = await new PrintingJobCostService(_db).ComputeAsync(new[] { job.Id });

        costs[job.Id].Labour.Should().Be(800m, "أجور مرحلة السلك ٥٠٠ + أجور مراحل أمر الإنتاج السلك ٣٠٠");
        costs[job.Id].LinkedOrderLabour.Should().Be(300m);
    }

    /// <summary>
    /// أمر إنتاج الخياطة أجوره بتتحسب في SewingCost على الأمر نفسه — لو دخلت تكلفة الشغلانة
    /// كمان تبقى متحسبة مرتين. ده العيب اللي كان بيطلّع شغلانة ٩٬٥٠٠ بـ١٣٬٥٠٠.
    /// </summary>
    [Fact]
    public async Task Linked_sewing_order_labour_is_not_counted_twice_in_the_job_cost()
    {
        var customer = await CustomerAsync("C-SEW-LAB");
        var order = new ProductionOrder
        {
            OrderNumber = "PO-SEW", CustomerId = customer.Id, Department = Departments.Sewing,
            OrderDate = _clock.Today, DueDate = _clock.Today, Qty = 100, SalePrice = 25m
        };
        _db.ProductionOrders.Add(order);
        await _db.SaveChangesAsync();

        var job = new PrintingJob
        {
            JobNumber = "PJ-SEW", CustomerId = customer.Id, ProductionOrderId = order.Id,
            QtyRequired = 100, QtyPrinted = 0, SalePricePerPiece = 5m, CreatedAt = _clock.UtcNow
        };
        _db.PrintingJobs.Add(job);
        await _db.SaveChangesAsync();

        _db.PrintingCostLines.AddRange(
            new PrintingCostLine { JobId = job.Id, Category = "ink", Amount = 3_450m },
            new PrintingCostLine { JobId = job.Id, Category = "screen", Amount = 5_550m });
        // مرحلة الطباعة: الأجر بيتنسب للشغلانة عن طريقها (قاعدة PrintingJobLabour).
        var printStage = await _db.ProductionStages.FirstOrDefaultAsync(s => s.Name == "طباعة");
        if (printStage is null)
        {
            printStage = new ProductionStage { Name = "طباعة", IsActive = true, SortOrder = 200 };
            _db.ProductionStages.Add(printStage);
            await _db.SaveChangesAsync();
        }
        _db.ProductionLogs.AddRange(
            new ProductionLog { ProductionOrderId = order.Id, StageId = printStage.Id, WorkDate = _clock.Today, Wage = 500m },
            new ProductionLog { ProductionOrderId = order.Id, WorkDate = _clock.Today, Wage = 4_000m });
        await _db.SaveChangesAsync();

        var costs = await new PrintingJobCostService(_db).ComputeAsync(new[] { job.Id });

        costs[job.Id].Total.Should().Be(9_500m,
            "٩٬٠٠٠ بنود + ٥٠٠ أجور طباعة — وأجور الخياطة ٤٬٠٠٠ مش جزء من تكلفة الشغلانة");
        costs[job.Id].LinkedOrderLabour.Should().Be(0m);
    }

    [Fact]
    public async Task Material_issue_linked_to_a_printing_job_counts_in_its_cost()
    {
        var customer = await CustomerAsync("C-COST");
        var job = new PrintingJob
        {
            JobNumber = "PJ-COST", CustomerId = customer.Id, QtyRequired = 100, QtyPrinted = 100,
            SalePricePerPiece = 5m, CreatedAt = _clock.UtcNow
        };
        _db.PrintingJobs.Add(job);
        await _db.SaveChangesAsync();

        // الصرف بيشاور على صنف ومخزن — القيود الجديدة بترفض صف مش موجود.
        var issueItem = new Item
        {
            Sku = "ITM-ISSUE-COST", Name = "صنف صرف", BaseUnit = "متر", SalePrice = 10m, AvgCost = 5m,
            IsActive = true, CreatedAt = _clock.UtcNow
        };
        var issueWarehouse = new Warehouse { Code = "W-ISSUE-COST", NameAr = "مخزن صرف" };
        _db.Items.Add(issueItem);
        _db.Warehouses.Add(issueWarehouse);
        await _db.SaveChangesAsync();
        var issue = new MaterialIssue
        {
            IssueNumber = "MI-COST", IssueDate = _clock.Today, PrintingJobId = job.Id, ProductionOrderId = 0,
            WarehouseId = issueWarehouse.Id
        };
        var cancelled = new MaterialIssue
        {
            IssueNumber = "MI-CANCELLED", IssueDate = _clock.Today, PrintingJobId = job.Id, ProductionOrderId = 0,
            Status = "cancelled", CancelReason = "صرف بالغلط", WarehouseId = issueWarehouse.Id
        };
        _db.MaterialIssues.AddRange(issue, cancelled);
        await _db.SaveChangesAsync();
        _db.MaterialIssueLines.AddRange(
            new MaterialIssueLine { IssueId = issue.Id, ItemId = issueItem.Id, Qty = 1m, TotalCost = 60m },
            new MaterialIssueLine { IssueId = cancelled.Id, ItemId = issueItem.Id, Qty = 1m, TotalCost = 40m });
        await _db.SaveChangesAsync();

        var costs = await new PrintingJobCostService(_db).ComputeAsync(new[] { job.Id });

        costs[job.Id].Total.Should().Be(60m, "الخامة اللي خرجت على الأمر تدخل تكلفته، والملغي مايدخلش");
        costs[job.Id].MaterialsActual.Should().BeTrue();

        // الفرق كله جاي من السند الملغي: نفس الأمر، نفس السندات، بس من غير إلغاء = +٤٠ بالظبط.
        cancelled.Status = "posted";
        cancelled.CancelReason = null;
        await _db.SaveChangesAsync();
        var afterUncancel = await new PrintingJobCostService(_db).ComputeAsync(new[] { job.Id });
        (afterUncancel[job.Id].Total - costs[job.Id].Total).Should().Be(40m,
            "الفرق بين الرقمين = مجموع السندات الملغية بالظبط (٤٠٫٠٠)، مش أي حاجة تانية");
    }

    [Fact]
    public async Task Stage_wage_follows_the_worker_rate_and_reaches_payroll()
    {
        var customer = await CustomerAsync("C-RATE");
        var user = new FakeUser();
        user.Allowed.Add((Modules.Printing, PermissionAction.Create));
        user.Allowed.Add((Modules.Printing, PermissionAction.Edit));
        var silk = Silk(user);

        var employee = new Employee
        {
            Code = "E-DRY", FullName = "عامل تجفيف", Department = "طباعة", Status = "active",
            HireDate = _clock.Today
        };
        _db.Employees.Add(employee);
        await _db.SaveChangesAsync();

        var created = await silk.CreateAsync(Request(customer.Id, 200));
        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : string.Empty);
        var job = created.Value;

        // المراحل بتتعمل مع أمر الإنتاج المربوط، فبنقراها بعد الإنشاء.
        var stage = await _db.ProductionStages.FirstAsync(s => s.Name == "تجفيف");
        _db.EmployeeStageRates.Add(new EmployeeStageRate
        {
            EmployeeId = employee.Id, StageId = stage.Id, PieceRate = 0.5m
        });
        await _db.SaveChangesAsync();

        // المستخدم اختار العامل وساب خانة الأجر صفر — الأجر لازم يرجع لسعر المرحلة بتاعه.
        var logged = await silk.LogStageProductionAsync(job.Id, "تجفيف", 200, 200, 0, 0m, employee.Id, 0);
        logged.IsSuccess.Should().BeTrue(logged.IsFailure ? logged.Error.Message : string.Empty);

        var orderId = (await _db.PrintingJobs.AsNoTracking().FirstAsync(j => j.Id == job.Id)).ProductionOrderId;
        orderId.Should().NotBeNull();

        var log = await _db.ProductionLogs.AsNoTracking().FirstAsync(l => l.ProductionOrderId == orderId!.Value);
        log.EmployeeId.Should().Be(employee.Id, "المرحلة لازم تتسجل على العامل اللي اختاره المستخدم");
        log.PieceRate.Should().Be(0.5m, "السعر بيرجع من EmployeeStageRates لما الخانة تبقى صفر");
        log.Wage.Should().Be(100m, "٢٠٠ قطعة × ٠٫٥");

        // نفس شرط المسير: سجلات العامل اللي ليه EmployeeId هي اللي بتتدفع.
        var payable = await _db.ProductionLogs.AsNoTracking()
            .Where(l => l.EmployeeId == employee.Id)
            .SumAsync(l => l.Wage);
        payable.Should().Be(100m, "أجر المرحلة لازم يكون له صاحب — قبل كده كان بيتحسب في التكلفة ومايوصلش المسير");

        var costs = await new PrintingJobCostService(_db).ComputeAsync(new[] { job.Id });
        costs[job.Id].Labour.Should().Be(100m, "نفس الرقم في التكلفة وفي المسير — مش رقمين");
    }

    [Fact]
    public async Task Job_status_follows_the_four_stages_and_only_finishing_completes_it()
    {
        var customer = await CustomerAsync("C-FLOW");
        var user = new FakeUser();
        user.Allowed.Add((Modules.Printing, PermissionAction.Create));
        user.Allowed.Add((Modules.Printing, PermissionAction.Edit));
        var silk = Silk(user);

        var created = await silk.CreateAsync(Request(customer.Id, 200));
        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : string.Empty);
        var job = created.Value;

        async Task<string> StatusAsync() =>
            (await _db.PrintingJobs.AsNoTracking().FirstAsync(j => j.Id == job.Id)).Status;

        var prep = await silk.LogStageProductionAsync(job.Id, "تحضير", 200, 200, 0, 1m, null, 0);
        prep.IsSuccess.Should().BeTrue(prep.IsFailure ? prep.Error.Message : string.Empty);
        (await StatusAsync()).Should().Be(SilkStatus.ScreensPrep,
            "تسجيل تحضير ٢٠٠ قطعة ماخلّاش الأمر مكتمل — كان بيعمل كده قبل الإصلاح");

        await silk.LogStageProductionAsync(job.Id, "طباعة", 200, 200, 0, 1m, null, 0);
        (await StatusAsync()).Should().Be(SilkStatus.Printing);

        await silk.LogStageProductionAsync(job.Id, "تجفيف", 200, 200, 0, 1m, null, 0);
        (await StatusAsync()).Should().Be(SilkStatus.Dryer);

        await silk.LogStageProductionAsync(job.Id, "تشطيب", 200, 200, 0, 1m, null, 0);
        (await StatusAsync()).Should().Be(SilkStatus.Completed, "التشطيب هو اللي بيقفل الأمر");
    }
}
