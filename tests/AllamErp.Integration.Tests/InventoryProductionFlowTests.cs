using System.Reflection;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// بنود القسم ٥ (المخزون والمشتريات) والقسم ٦ (الإنتاج والسلك سكرين) على قاعدة SQLite حقيقية:
/// الحجز، التحويل بخطوتين، الوحدات، الجرد الأعمى والقفل، أسعار الموردين، المطابقة الثلاثية،
/// موافقات المشتريات، الباركود، كشف التكلفة، التسويات، الطاقة والجدولة، المؤقتات،
/// التسليم الجزئي، المكونات، الشبلونات، الاستهلاك، الإغلاق بالتكلفة الفعلية، والإجراءات التصحيحية.
/// </summary>
public sealed class InventoryProductionFlowTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-erp-flow-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;
    private readonly IClock _clock;

    public InventoryProductionFlowTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={_path}");
        _provider = services.BuildServiceProvider();
        _scope = _provider.CreateScope();

        var user = _scope.ServiceProvider.GetRequiredService<ICurrentUser>();
        user.SignIn(new SessionUser
        {
            UserId = 1,
            UserName = "admin",
            RoleName = "مدير النظام",
            CanViewCost = true,
            Permissions = typeof(Modules).GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(f => f.FieldType == typeof(string))
                .Select(f => (string)f.GetValue(null)!)
                .ToDictionary(m => m, _ => new ModulePermission(true, true, true, true))
        });

        _clock = _scope.ServiceProvider.GetRequiredService<IClock>();
    }

    public void Dispose()
    {
        _scope.Dispose();
        _provider.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            if (File.Exists(_path)) File.Delete(_path);
        }
        catch (IOException)
        {
            // pooled handle may outlive the context briefly
        }
    }

    private sealed record Seed(AppDbContext Db, int ItemId, int InkId, int WarehouseA, int WarehouseB,
        int SupplierId, int CustomerId, int OrderId, int JobId);

    private async Task<Seed> SeedAsync()
    {
        var db = _scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        await _scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync();

        var warehouses = await db.Warehouses.OrderBy(w => w.Id).Take(2).ToListAsync();
        var item = new Item { Sku = "FAB-1", Name = "قماش قطن", AvgCost = 40m, MinQty = 20m, SalePrice = 90m, BaseUnit = "متر" };
        var ink = new Item { Sku = "INK-1", Name = "حبر أبيض", AvgCost = 200m, MinQty = 5m, MaterialKind = "ink", BaseUnit = "كجم" };
        var supplier = new Supplier { Code = "SUP-FLOW", Name = "مورد الاختبار" };
        var customer = new Customer { Code = "CUS-FLOW", Name = "عميل الاختبار" };
        db.Items.AddRange(item, ink);
        db.Suppliers.Add(supplier);
        db.Customers.Add(customer);
        await db.SaveChangesAsync();

        db.StockBalances.AddRange(
            new StockBalance { ItemId = item.Id, WarehouseId = warehouses[0].Id, Qty = 100m, UpdatedAt = DateTime.UtcNow },
            new StockBalance { ItemId = ink.Id, WarehouseId = warehouses[0].Id, Qty = 10m, UpdatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();

        var order = new ProductionOrder
        {
            OrderNumber = "PRD-FLOW-1",
            CustomerId = customer.Id,
            Department = "sewing",
            Status = "in_progress",
            OrderDate = _clock.Today,
            DueDate = _clock.Today.AddDays(10),
            Qty = 100,
            SalePrice = 120m
        };
        var job = new PrintingJob
        {
            JobNumber = "PJ-FLOW-1",
            CustomerId = customer.Id,
            QtyRequired = 100,
            ColorsCount = 1,
            ScreensCount = 1,
            CostPerPiece = 5m,
            Status = "printing",
            CreatedAt = _clock.UtcNow
        };
        db.ProductionOrders.Add(order);
        db.PrintingJobs.Add(job);
        await db.SaveChangesAsync();

        return new Seed(db, item.Id, ink.Id, warehouses[0].Id, warehouses[1].Id, supplier.Id, customer.Id,
            order.Id, job.Id);
    }

    private InventoryService Inventory() => _scope.ServiceProvider.GetRequiredService<InventoryService>();
    private InventoryQueryService InventoryQuery() => _scope.ServiceProvider.GetRequiredService<InventoryQueryService>();
    private ProductionService Production() => _scope.ServiceProvider.GetRequiredService<ProductionService>();
    private SilkScreenService Silk() => _scope.ServiceProvider.GetRequiredService<SilkScreenService>();
    private SettingsService Settings() => _scope.ServiceProvider.GetRequiredService<SettingsService>();

    [Fact]
    public async Task Reservation_reduces_available_and_is_consumed_by_the_issue()
    {
        var seed = await SeedAsync();
        var inventory = Inventory();

        var reserved = await inventory.ReserveAsync(seed.ItemId, seed.WarehouseA, 30m, "production_order", seed.OrderId);
        reserved.IsSuccess.Should().BeTrue(reserved.IsFailure ? reserved.Error.Message : string.Empty);

        var available = await inventory.AvailableAsync(seed.ItemId, seed.WarehouseA);
        available.OnHand.Should().Be(100m);
        available.Reserved.Should().Be(30m);
        available.Available.Should().Be(70m);

        // أمر تاني مايقدرش يصرف الـ٣٠ المحجوزين.
        var other = await inventory.IssueAsync(seed.WarehouseA, _clock.Today, new[] { (seed.ItemId, 80m) },
            productionOrderId: seed.OrderId + 1);
        other.IsFailure.Should().BeTrue();

        var issued = await inventory.IssueReservationAsync(reserved.Value.Id, _clock.Today);
        issued.IsSuccess.Should().BeTrue(issued.IsFailure ? issued.Error.Message : string.Empty);

        var stored = await seed.Db.StockReservations.AsNoTracking().FirstAsync(r => r.Id == reserved.Value.Id);
        stored.Status.Should().Be("issued");
        (await seed.Db.StockBalances.Where(b => b.ItemId == seed.ItemId && b.WarehouseId == seed.WarehouseA)
            .Select(b => b.Qty).FirstAsync()).Should().Be(70m);
    }

    [Fact]
    public async Task Two_step_transfer_shows_in_transit_and_stale_ones_return_to_source()
    {
        var seed = await SeedAsync();
        var inventory = Inventory();

        var created = await inventory.CreateTransferAsync(seed.WarehouseA, seed.WarehouseB, _clock.Today,
            new[] { (seed.ItemId, 25m) });
        created.IsSuccess.Should().BeTrue();

        var sent = await inventory.SendTransferAsync(created.Value.Id);
        sent.IsSuccess.Should().BeTrue(sent.IsFailure ? sent.Error.Message : string.Empty);
        sent.Value.Status.Should().Be("sent");

        (await inventory.InTransitQtyAsync(seed.ItemId, seed.WarehouseB)).Should().Be(25m);
        (await seed.Db.StockBalances.Where(b => b.ItemId == seed.ItemId && b.WarehouseId == seed.WarehouseA)
            .Select(b => b.Qty).FirstAsync()).Should().Be(75m);

        var received = await inventory.ReceiveTransferAsync(created.Value.Id);
        received.IsSuccess.Should().BeTrue(received.IsFailure ? received.Error.Message : string.Empty);
        (await seed.Db.StockBalances.Where(b => b.ItemId == seed.ItemId && b.WarehouseId == seed.WarehouseB)
            .Select(b => b.Qty).FirstAsync()).Should().Be(25m);
        (await inventory.InTransitQtyAsync(seed.ItemId, seed.WarehouseB)).Should().Be(0m);

        // تحويل تاني بيتبعت وما بيتستلمش — بيتقفل تلقائيًا ويرجع للمصدر.
        var stale = await inventory.CreateTransferAsync(seed.WarehouseA, seed.WarehouseB, _clock.Today,
            new[] { (seed.ItemId, 10m) });
        await inventory.SendTransferAsync(stale.Value.Id);
        await seed.Db.StockTransfers.Where(t => t.Id == stale.Value.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.AutoCloseAt, DateTime.UtcNow.AddDays(-1)));

        (await inventory.CloseStaleTransfersAsync(_clock.Today)).Should().Be(1);
        var closed = await seed.Db.StockTransfers.AsNoTracking().FirstAsync(t => t.Id == stale.Value.Id);
        closed.Status.Should().Be("closed_unreceived");
        (await seed.Db.StockBalances.Where(b => b.ItemId == seed.ItemId && b.WarehouseId == seed.WarehouseA)
            .Select(b => b.Qty).FirstAsync()).Should().Be(75m);
    }

    [Fact]
    public async Task Unit_conversion_is_used_to_reach_the_base_unit()
    {
        var seed = await SeedAsync();
        var inventory = Inventory();

        (await inventory.SaveUnitConversionAsync(seed.ItemId, "لفة", "متر", 50m)).IsSuccess.Should().BeTrue();

        var baseQty = await inventory.ToBaseUnitAsync(seed.ItemId, 3m, "لفة");
        baseQty.IsSuccess.Should().BeTrue();
        baseQty.Value.Should().Be(150m);

        var missing = await inventory.ToBaseUnitAsync(seed.ItemId, 1m, "كرتونة");
        missing.IsFailure.Should().BeTrue();
    }

    [Fact]
    public async Task Blind_count_hides_the_system_quantity_and_locks_the_warehouse_until_approved()
    {
        var seed = await SeedAsync();
        var inventory = Inventory();

        var sheet = await inventory.BuildCountSheetAsync(seed.WarehouseA, blind: true);
        sheet.Should().OnlyContain(row => row.SystemQty == null);

        var count = await inventory.CreateBlindCountAsync(seed.WarehouseA, _clock.Today,
            new[] { (seed.ItemId, 95m, (string?)null) });
        count.IsSuccess.Should().BeTrue(count.IsFailure ? count.Error.Message : string.Empty);

        (await inventory.IsWarehouseLockedAsync(seed.WarehouseA)).Should().BeTrue();

        var blocked = await inventory.IssueAsync(seed.WarehouseA, _clock.Today, new[] { (seed.ItemId, 1m) },
            productionOrderId: seed.OrderId);
        blocked.IsFailure.Should().BeTrue();

        (await inventory.ApproveCountAsync(count.Value.Id)).IsSuccess.Should().BeTrue();
        (await inventory.IsWarehouseLockedAsync(seed.WarehouseA)).Should().BeFalse();

        var after = await inventory.IssueAsync(seed.WarehouseA, _clock.Today, new[] { (seed.ItemId, 1m) },
            productionOrderId: seed.OrderId);
        after.IsSuccess.Should().BeTrue(after.IsFailure ? after.Error.Message : string.Empty);
    }

    [Fact]
    public async Task Supplier_prices_pick_the_best_supplier()
    {
        var seed = await SeedAsync();
        var inventory = Inventory();

        await inventory.SaveSupplierPriceAsync(seed.SupplierId, seed.ItemId, 44m);
        var second = new Supplier { Code = "SUP-FLOW-2", Name = "مورد أرخص" };
        seed.Db.Suppliers.Add(second);
        await seed.Db.SaveChangesAsync();
        await inventory.SaveSupplierPriceAsync(second.Id, seed.ItemId, 38m);

        var rows = await inventory.SupplierPricesAsync(seed.ItemId);
        rows.Should().HaveCount(2);
        rows[0].UnitPrice.Should().Be(38m);
        rows[0].IsLowest.Should().BeTrue();

        var best = await inventory.BestSupplierPerItemAsync();
        best.Should().Contain(row => row.ItemId == seed.ItemId && row.BestPrice == 38m);
    }

    [Fact]
    public async Task Three_way_match_flags_price_variance_and_blocks_the_posting_until_approved()
    {
        var seed = await SeedAsync();
        var inventory = Inventory();

        var po = await inventory.CreatePurchaseOrderAsync(seed.SupplierId, _clock.Today, _clock.Today.AddDays(5),
            null, null, "issued", new[] { (seed.ItemId, 50m, 40m, 0m) });
        po.IsSuccess.Should().BeTrue(po.IsFailure ? po.Error.Message : string.Empty);
        var poLineId = (await seed.Db.PurchaseOrderLines.AsNoTracking().FirstAsync(l => l.PoId == po.Value.Id)).Id;

        var receipt = await inventory.ReceiveAgainstPoAsync(po.Value.Id, seed.WarehouseA, _clock.Today, 0m,
            new[] { new PoReceiptLineRequest(poLineId, 50m, 50m, 0m, 40m) });
        receipt.IsSuccess.Should().BeTrue(receipt.IsFailure ? receipt.Error.Message : string.Empty);

        var match = await inventory.CreateSupplierInvoiceWithLinesAsync(seed.SupplierId, po.Value.Id, "BILL-1",
            _clock.Today, null, new[] { (seed.ItemId, 50m, 44m, (int?)poLineId) });
        match.IsSuccess.Should().BeTrue(match.IsFailure ? match.Error.Message : string.Empty);
        match.Value.Status.Should().Be("variance");

        var bill = await seed.Db.SupplierBills.AsNoTracking().FirstAsync(b => b.BillNumber == "BILL-1");
        bill.Status.Should().Be("pending_match");

        (await inventory.ApproveInvoiceVarianceAsync(bill.Id)).IsSuccess.Should().BeTrue();

        var threeWay = await inventory.ThreeWayMatchAsync(po.Value.Id);
        threeWay.Should().NotBeNull();
        threeWay!.Lines.Should().ContainSingle();
        threeWay.Lines[0].ReceivedQty.Should().Be(50m);
        threeWay.Lines[0].InvoicedPrice.Should().Be(44m);
    }

    [Fact]
    public async Task Purchase_orders_over_the_threshold_wait_for_approval()
    {
        var seed = await SeedAsync();
        var inventory = Inventory();
        await Settings().SetAsync(InventoryService.PurchaseApproval.ThresholdKey, "1000");

        var po = await inventory.CreatePurchaseOrderAsync(seed.SupplierId, _clock.Today, null, null, null, "draft",
            new[] { (seed.ItemId, 100m, 40m, 0m) });
        po.IsSuccess.Should().BeTrue();
        po.Value.Status.Should().Be("pending_approval");
        po.Value.ApprovalRequestId.Should().NotBeNull();

        var approved = await inventory.ApprovePurchaseOrderAsync(po.Value.Id, "موافقة المدير");
        approved.IsSuccess.Should().BeTrue(approved.IsFailure ? approved.Error.Message : string.Empty);
        approved.Value.Status.Should().Be("issued");
    }

    [Fact]
    public async Task Consolidated_request_gathers_every_item_below_its_minimum()
    {
        var seed = await SeedAsync();
        var inventory = Inventory();

        await seed.Db.StockBalances.Where(b => b.ItemId == seed.ItemId)
            .ExecuteUpdateAsync(s => s.SetProperty(b => b.Qty, 5m));

        var request = await inventory.GenerateConsolidatedPurchaseRequestAsync("أمين المخزن", "store", _clock.Today);
        request.IsSuccess.Should().BeTrue(request.IsFailure ? request.Error.Message : string.Empty);
        request.Value.Lines.Should().NotBeEmpty();
        request.Value.Lines.Should().Contain(line => line.ItemId == seed.ItemId);
    }

    [Fact]
    public async Task Barcode_lookup_returns_the_item_and_the_batch()
    {
        var seed = await SeedAsync();
        var inventory = Inventory();

        var barcode = await inventory.EnsureItemBarcodeAsync(seed.ItemId);
        barcode.IsSuccess.Should().BeTrue();

        var lookup = await inventory.ResolveBarcodeAsync(barcode.Value.Code, seed.WarehouseA);
        lookup.Should().NotBeNull();
        lookup!.ItemId.Should().Be(seed.ItemId);
        lookup.Available.Should().Be(100m);

        var bySku = await inventory.ResolveBarcodeAsync("FAB-1");
        bySku!.ItemId.Should().Be(seed.ItemId);
    }

    [Fact]
    public async Task Cost_timeline_shows_the_average_after_every_movement()
    {
        var seed = await SeedAsync();
        var inventory = Inventory();
        var query = InventoryQuery();

        await inventory.ReceiveAsync(new ReceiptRequest(seed.SupplierId, seed.WarehouseA, _clock.Today, 0m,
            new[] { new ReceiptLineRequest(seed.ItemId, 10m, 10m, 0m, 60m) }));

        var timeline = await query.ItemCostTimelineAsync(seed.ItemId, seed.WarehouseA);
        timeline.Should().NotBeEmpty();
        timeline[^1].BalanceQty.Should().Be(10m);
        timeline[^1].AvgCostAfter.Should().Be(60m);
    }

    [Fact]
    public async Task Adjustment_needs_a_reason_and_reports_the_variance_by_reason()
    {
        var seed = await SeedAsync();
        var inventory = Inventory();

        var noReason = await inventory.AdjustAsync(seed.WarehouseA, seed.ItemId, -5m, "nonsense");
        noReason.IsFailure.Should().BeTrue();

        var adjusted = await inventory.AdjustAsync(seed.WarehouseA, seed.ItemId, -5m,
            StockAdjustmentReason.Damage, "كيس اتقطع");
        adjusted.IsSuccess.Should().BeTrue(adjusted.IsFailure ? adjusted.Error.Message : string.Empty);

        var report = await inventory.VarianceByReasonAsync(_clock.Today, _clock.Today);
        report.Should().Contain(row => row.ReasonCode == StockAdjustmentReason.Damage && row.ShortageValue == 200m);
    }

    [Fact]
    public async Task Overdue_custody_blocks_a_new_custody_for_the_same_custodian()
    {
        var seed = await SeedAsync();
        var inventory = Inventory();

        var custody = await inventory.CreateCustodyAsync(seed.WarehouseA, "ورشة الخياطة", _clock.Today.AddDays(-40),
            new[] { new CustodyLineRequest(seed.ItemId, 10m) });
        custody.IsSuccess.Should().BeTrue(custody.IsFailure ? custody.Error.Message : string.Empty);

        var overdue = await inventory.OverdueCustodiesAsync();
        overdue.Should().Contain(row => row.CustodianName == "ورشة الخياطة");

        var blocked = await inventory.CreateCustodyAsync(seed.WarehouseA, "ورشة الخياطة", _clock.Today,
            new[] { new CustodyLineRequest(seed.ItemId, 5m) });
        blocked.IsFailure.Should().BeTrue();
    }

    [Fact]
    public async Task Capacity_guards_scheduling_and_maintenance_machines_cannot_be_scheduled()
    {
        var seed = await SeedAsync();
        var production = Production();
        var stage = await seed.Db.ProductionStages.OrderBy(s => s.SortOrder).FirstAsync();

        (await production.SaveStageCapacityAsync(stage.Id, 100m, 480m, 4m)).IsSuccess.Should().BeTrue();

        var first = await production.ScheduleAsync(seed.OrderId, stage.Id, _clock.Today, 60);
        first.IsSuccess.Should().BeTrue(first.IsFailure ? first.Error.Message : string.Empty);

        var over = await production.ScheduleAsync(seed.OrderId, stage.Id, _clock.Today, 60);
        over.IsFailure.Should().BeTrue();

        var machine = await production.SaveMachineAsync(null, "M-1", "ماكينة طباعة", stage.Id, 100m, 480m);
        machine.IsSuccess.Should().BeTrue();
        (await production.SetMachineStatusAsync(machine.Value.Id, "maintenance", "صيانة دورية")).IsSuccess.Should().BeTrue();

        var onMaintenance = await production.ScheduleAsync(seed.OrderId, stage.Id, _clock.Today.AddDays(1), 10,
            machine.Value.Id);
        onMaintenance.IsFailure.Should().BeTrue();

        var load = await production.CapacityLoadAsync(_clock.Today, 7);
        load.Should().Contain(row => row.StageId == stage.Id && row.WorkDate == _clock.Today && row.QtyPlanned == 60);
    }

    [Fact]
    public async Task Stage_timer_records_minutes_and_efficiency()
    {
        var seed = await SeedAsync();
        var production = Production();
        var stage = await seed.Db.ProductionStages.OrderBy(s => s.SortOrder).FirstAsync();
        await production.SaveStageCapacityAsync(stage.Id, 100m, 480m, 4m);

        var started = await production.StartTimerAsync(seed.OrderId, stage.Id);
        started.IsSuccess.Should().BeTrue();
        (await production.StartTimerAsync(seed.OrderId, stage.Id)).IsFailure.Should().BeTrue();

        var stopped = await production.StopTimerAsync(started.Value.Id, 10);
        stopped.IsSuccess.Should().BeTrue();
        stopped.Value.IsRunning.Should().BeFalse();

        var efficiency = await production.StageEfficiencyAsync(seed.OrderId);
        efficiency.Should().ContainSingle();
        efficiency[0].Qty.Should().Be(10);
    }

    [Fact]
    public async Task Work_card_scan_starts_and_stops_the_stage()
    {
        var seed = await SeedAsync();
        var production = Production();
        var stage = await seed.Db.ProductionStages.OrderBy(s => s.SortOrder).FirstAsync();

        var card = await production.WorkCardAsync(seed.OrderId);
        card.IsSuccess.Should().BeTrue();
        card.Value.QrPayload.Should().Contain("ALLAM:WO:");

        var start = await production.ScanStageAsync(card.Value.Token, stage.Id, "start");
        start.IsSuccess.Should().BeTrue(start.IsFailure ? start.Error.Message : string.Empty);

        var stop = await production.ScanStageAsync(card.Value.Token, stage.Id, "stop", qtyCompleted: 5);
        stop.IsSuccess.Should().BeTrue(stop.IsFailure ? stop.Error.Message : string.Empty);
        stop.Value.QtyCompleted.Should().Be(5);
    }

    [Fact]
    public async Task Partial_delivery_keeps_the_remainder_and_the_full_one_closes_the_order()
    {
        var seed = await SeedAsync();
        var production = Production();

        var first = await production.DeliverAsync(seed.OrderId, 40, _clock.Today);
        first.IsSuccess.Should().BeTrue(first.IsFailure ? first.Error.Message : string.Empty);

        var status = await production.DeliveryStatusAsync(seed.OrderId);
        status!.DeliveredQty.Should().Be(40);
        status.Remaining.Should().Be(60);
        status.IsClosed.Should().BeFalse();

        (await production.DeliverAsync(seed.OrderId, 60, _clock.Today)).IsSuccess.Should().BeTrue();
        (await production.DeliveryStatusAsync(seed.OrderId))!.IsClosed.Should().BeTrue();
        (await seed.Db.ProductionOrders.AsNoTracking().FirstAsync(o => o.Id == seed.OrderId)).Status.Should().Be("delivered");
    }

    [Fact]
    public async Task Components_roll_up_into_the_order_cost()
    {
        var seed = await SeedAsync();
        var production = Production();

        var saved = await production.SaveComponentsAsync(seed.OrderId, new[]
        {
            ("fabric", "قماش", 100m, "متر", 40m, (int?)seed.ItemId),
            ("sewing", "خياطة", 100m, "قطعة", 10m, (int?)null)
        });
        saved.IsSuccess.Should().BeTrue(saved.IsFailure ? saved.Error.Message : string.Empty);

        var order = await seed.Db.ProductionOrders.Include(o => o.CostLines).AsNoTracking()
            .FirstAsync(o => o.Id == seed.OrderId);
        order.CostLines.Should().HaveCount(2);
        order.EstimatedCost.Should().Be(5000m);
    }

    [Fact]
    public async Task Screen_registry_tracks_usage_and_cost_on_the_job()
    {
        var seed = await SeedAsync();
        var silk = Silk();

        var screen = await silk.SaveScreenAsync(null, "S-100", "A3", 2, 90, 3, 120m);
        screen.IsSuccess.Should().BeTrue(screen.IsFailure ? screen.Error.Message : string.Empty);

        (await silk.RegisterScreenUseAsync("S-100", seed.JobId, 120m)).IsSuccess.Should().BeTrue();
        (await silk.RegisterScreenUseAsync("S-100", seed.JobId, 120m)).IsSuccess.Should().BeTrue();
        var third = await silk.RegisterScreenUseAsync("S-100", seed.JobId, 120m);
        third.Value.State.Should().Be("needs_refresh");

        var costLine = await seed.Db.PrintingCostLines.AsNoTracking()
            .FirstOrDefaultAsync(l => l.JobId == seed.JobId && l.Category == "screen");
        costLine.Should().NotBeNull();
        costLine!.Amount.Should().Be(120m);
    }

    [Fact]
    public async Task Closing_a_printing_job_records_the_actual_cost_and_its_variance()
    {
        var seed = await SeedAsync();
        var silk = Silk();
        var inventory = Inventory();

        await silk.IssueMaterialsAsync(seed.JobId, seed.WarehouseA, _clock.Today, new[] { (seed.InkId, 2m) });

        var closed = await silk.CloseWithActualCostAsync(seed.JobId, "إغلاق بعد الطباعة");
        closed.IsSuccess.Should().BeTrue(closed.IsFailure ? closed.Error.Message : string.Empty);
        closed.Value.ActualCost.Should().Be(400m);
        closed.Value.EstimatedCostTotal.Should().Be(500m);
        closed.Value.CostVariance.Should().Be(-100m);
        closed.Value.ClosedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task Corrective_action_is_created_and_closed()
    {
        var seed = await SeedAsync();
        var silk = Silk();

        var created = await silk.CreateCorrectiveActionAsync(seed.JobId, null, "reprint", "محمود", _clock.Today.AddDays(2));
        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : string.Empty);

        (await silk.OpenCorrectiveActionsAsync()).Should().Contain(row => row.JobId == seed.JobId);
        (await silk.CloseCorrectiveActionAsync(created.Value.Id, "تمت إعادة الطباعة")).IsSuccess.Should().BeTrue();
        (await silk.OpenCorrectiveActionsAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task Status_message_carries_the_job_number_stage_and_expected_delivery()
    {
        var seed = await SeedAsync();
        var message = await Silk().BuildStatusMessageAsync(seed.JobId);

        message.Should().NotBeNull();
        message!.Should().Contain("PJ-FLOW-1");
        message.Should().Contain("جاري الطباعة");
    }

    [Fact]
    public async Task Department_performance_compares_cost_and_waste()
    {
        var seed = await SeedAsync();
        var production = Production();

        await production.LogWasteAsync(seed.OrderId, null, _clock.Today, 3, WasteReason.Misprint, 120m);
        var rows = await production.DepartmentPerformanceAsync(_clock.Today.AddDays(-1), _clock.Today.AddDays(1));

        rows.Should().Contain(row => row.Department == "sewing");
        var sewing = rows.First(row => row.Department == "sewing");
        sewing.Orders.Should().Be(1);
        sewing.WastePct.Should().BeGreaterThan(0m);
    }

    [Fact]
    public async Task Order_approval_reserves_its_fabric()
    {
        var seed = await SeedAsync();
        var inventory = Inventory();
        var production = Production();

        await production.SaveComponentsAsync(seed.OrderId, new[]
        {
            ("fabric", "قماش", 30m, "متر", 40m, (int?)seed.ItemId)
        });
        await seed.Db.OrderComponents.Where(c => c.ProductionOrderId == seed.OrderId)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.SourceId, seed.ItemId));

        var approved = await inventory.ApproveProductionOrderAsync(seed.OrderId, seed.WarehouseA);
        approved.IsSuccess.Should().BeTrue(approved.IsFailure ? approved.Error.Message : string.Empty);
        approved.Value.Should().ContainSingle();

        var available = await inventory.AvailableAsync(seed.ItemId, seed.WarehouseA);
        available.Reserved.Should().Be(30m);
        available.Available.Should().Be(70m);
    }

    [Fact]
    public async Task Stages_board_shows_the_available_qty_and_the_bottleneck_after_production_starts()
    {
        var seed = await SeedAsync();
        var production = Production();

        var created = await production.CreateOrderAsync(new ProductionOrderRequest(seed.CustomerId, "sewing", "cmt",
            _clock.Today, _clock.Today.AddDays(7), 100, 120m, 20m));
        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : string.Empty);
        var order = created.Value;

        var stages = await seed.Db.ProductionStages.OrderBy(s => s.SortOrder).ToListAsync();
        stages.Should().HaveCountGreaterThanOrEqualTo(3);

        // قبل أي إنتاج: المرحلة الأولى بتستلم كمية الأمر، ومفيش عنق زجاجة ولا إنجاز.
        var before = await production.StagesBoardAsync("sewing");
        var rowBefore = before.Orders.Single(o => o.OrderId == order.Id);
        rowBefore.Stages[0].QtyAvailable.Should().Be(100);
        rowBefore.Stages[0].IsBottleneck.Should().BeFalse();
        rowBefore.OverallCompletionPct.Should().Be(0m);

        // قص 60 من 100: المرحلة اللي بعدها متاح لها 60، والـ40 الواقفة عند القص هي عنق الزجاجة.
        var logged = await production.LogBatchAsync(order.Id, _clock.Today, new[]
        {
            new ProductionLogRow(null, stages[0].Id, 60, 0, 0, 0)
        });
        logged.IsSuccess.Should().BeTrue(logged.IsFailure ? logged.Error.Message : string.Empty);

        var board = await production.StagesBoardAsync("sewing");
        var row = board.Orders.Single(o => o.OrderId == order.Id);
        row.Stages[0].QtyCompleted.Should().Be(60);
        row.Stages[0].CompletionPct.Should().Be(60m);
        row.Stages[0].QtyRemaining.Should().Be(40);
        row.Stages[1].QtyAvailable.Should().Be(60);
        row.Stages[1].QtyCompleted.Should().Be(0);
        // الشغل وقف عند المرحلة اللي بعد القص (60 قطعة مستنية) — دي عنق الزجاجة زي المشروع القديم.
        row.Stages[1].IsBottleneck.Should().BeTrue();
        row.Stages[0].IsBottleneck.Should().BeFalse();

        // الإنجاز الكلي = آخر مرحلة في التسلسل (لسه صفر) والمرحلة الحالية = اللي عليها شغل.
        row.OverallCompletionPct.Should().Be(0m);
        row.CurrentStageName.Should().Be(stages[0].Name);
        board.TopBottleneck.Should().Be(stages[1].Name);
    }

    [Fact]
    public async Task Stages_board_reaches_full_completion_when_the_last_stage_is_done()
    {
        var seed = await SeedAsync();
        var production = Production();

        var created = await production.CreateOrderAsync(new ProductionOrderRequest(seed.CustomerId, "sewing", "cmt",
            _clock.Today, _clock.Today.AddDays(7), 50, 120m, 20m));
        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : string.Empty);
        var order = created.Value;

        var stages = await seed.Db.ProductionStages.OrderBy(s => s.SortOrder).ToListAsync();
        foreach (var stage in stages)
        {
            var logged = await production.LogBatchAsync(order.Id, _clock.Today, new[]
            {
                new ProductionLogRow(null, stage.Id, 50, 0, 0, 0)
            });
            logged.IsSuccess.Should().BeTrue(logged.IsFailure ? logged.Error.Message : string.Empty);
        }

        var board = await production.StagesBoardAsync("sewing");
        var row = board.Orders.Single(o => o.OrderId == order.Id);
        row.OverallCompletionPct.Should().Be(100m);
        row.RemainingQty.Should().Be(0);
        row.Stages.Should().OnlyContain(s => s.IsComplete);
        row.Stages.Should().OnlyContain(s => !s.IsBottleneck);
        row.CurrentStageName.Should().Be("جاهز للتسليم");
    }
}
