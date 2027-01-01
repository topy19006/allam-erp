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
/// المخزون والمشتريات على قاعدة SQLite الحقيقية: التحويل والجرد والمرتجع والعهدة والاستلام الجزئي
/// وفاتورة المورد وطلب الشراء وإعادة الطلب وصلاحية الشحنات — والداتا بتتقرأ تاني من القاعدة.
/// </summary>
public sealed class InventoryPurchasingTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-erp-inv-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public InventoryPurchasingTests()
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
            // A pooled handle can outlive the context briefly; the temp file is harmless.
        }
    }

    private async Task<(AppDbContext Db, int ItemId, int WarehouseA, int WarehouseB, int SupplierId)> SeedAsync()
    {
        var db = _scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        await _scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync();

        var warehouses = await db.Warehouses.OrderBy(w => w.Id).Take(2).ToListAsync();
        var item = new Item { Sku = "INV-1", Name = "حبر بلاستيسول أبيض", AvgCost = 200m, MinQty = 10m, SalePrice = 320m };
        db.Items.Add(item);
        var supplier = new Supplier { Code = "SUP-1", Name = "شركة النصر للأصباغ" };
        db.Suppliers.Add(supplier);
        await db.SaveChangesAsync();

        db.StockBalances.Add(new StockBalance
        {
            ItemId = item.Id, WarehouseId = warehouses[0].Id, Qty = 100m, UpdatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();

        return (db, item.Id, warehouses[0].Id, warehouses[1].Id, supplier.Id);
    }

    private InventoryService Inventory => _scope.ServiceProvider.GetRequiredService<InventoryService>();
    private InventoryQueryService Queries => _scope.ServiceProvider.GetRequiredService<InventoryQueryService>();
    private PurchasesQueryService PurchaseQueries => _scope.ServiceProvider.GetRequiredService<PurchasesQueryService>();
    private IClock Clock => _scope.ServiceProvider.GetRequiredService<IClock>();

    private async Task<decimal> BalanceAsync(int itemId, int warehouseId)
    {
        var db = _scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.StockBalances.AsNoTracking()
            .Where(b => b.ItemId == itemId && b.WarehouseId == warehouseId)
            .Select(b => b.Qty).FirstOrDefaultAsync();
    }

    [Fact]
    public async Task Transfer_moves_stock_only_when_approved_and_survives_a_reload()
    {
        var (db, itemId, warehouseA, warehouseB, _) = await SeedAsync();

        var created = await Inventory.CreateTransferAsync(warehouseA, warehouseB, Clock.Today,
            new[] { (itemId, 25m) }, "نقل حبر للطباعة");
        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : string.Empty);

        (await BalanceAsync(itemId, warehouseA)).Should().Be(100m);
        (await BalanceAsync(itemId, warehouseB)).Should().Be(0m);

        var approved = await Inventory.ApproveTransferAsync(created.Value.Id);
        approved.IsSuccess.Should().BeTrue(approved.IsFailure ? approved.Error.Message : string.Empty);

        (await BalanceAsync(itemId, warehouseA)).Should().Be(75m);
        (await BalanceAsync(itemId, warehouseB)).Should().Be(25m);

        var stored = await db.StockTransfers.AsNoTracking().FirstAsync(t => t.Id == created.Value.Id);
        stored.Status.Should().Be("approved");

        var movements = await db.StockMovements.AsNoTracking()
            .Where(m => m.ReferenceType == nameof(StockTransfer)).ToListAsync();
        movements.Should().HaveCount(2);
        movements.Sum(m => m.Qty).Should().Be(0m);

        var again = await Inventory.ApproveTransferAsync(created.Value.Id);
        again.IsFailure.Should().BeTrue();
    }

    [Fact]
    public async Task Stock_count_posts_the_variance_and_keeps_it()
    {
        var (db, itemId, warehouseA, _, _) = await SeedAsync();

        var created = await Inventory.CreateCountAsync(warehouseA, Clock.Today, false,
            new[] { (itemId, 92m, (string?)"تلف شحنة") });
        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : string.Empty);
        created.Value.Lines.Single().VarianceQty.Should().Be(-8m);

        var value = await Inventory.CountVarianceValueAsync(created.Value.Id);
        value.Should().Be(1600m);

        var approved = await Inventory.ApproveCountAsync(created.Value.Id);
        approved.IsSuccess.Should().BeTrue(approved.IsFailure ? approved.Error.Message : string.Empty);

        (await BalanceAsync(itemId, warehouseA)).Should().Be(92m);
        var stored = await db.StockCounts.AsNoTracking().FirstAsync(c => c.Id == created.Value.Id);
        stored.Status.Should().Be("approved");

        var debits = await db.JournalLines.SumAsync(l => l.Debit);
        var credits = await db.JournalLines.SumAsync(l => l.Credit);
        debits.Should().Be(credits);
    }

    [Fact]
    public async Task Supplier_return_lowers_stock_and_payable_together()
    {
        var (db, itemId, warehouseA, _, supplierId) = await SeedAsync();

        var created = await Inventory.CreateSupplierReturnAsync(supplierId, warehouseA, null, Clock.Today,
            new[] { (itemId, 10m, 200m, "لون غلط") });
        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : string.Empty);
        created.Value.TotalValue.Should().Be(2000m);

        (await BalanceAsync(itemId, warehouseA)).Should().Be(90m);
        var supplier = await db.Suppliers.AsNoTracking().FirstAsync(s => s.Id == supplierId);
        supplier.Balance.Should().Be(-2000m);

        var stored = await db.SupplierReturns.AsNoTracking().ToListAsync();
        stored.Should().HaveCount(1);
        stored[0].ReturnNumber.Should().Be(created.Value.ReturnNumber);

        var debits = await db.JournalLines.SumAsync(l => l.Debit);
        var credits = await db.JournalLines.SumAsync(l => l.Credit);
        debits.Should().Be(credits);
    }

    [Fact]
    public async Task Custody_leaves_inventory_until_it_is_consumed()
    {
        var (db, itemId, warehouseA, _, _) = await SeedAsync();

        var created = await Inventory.CreateCustodyAsync(warehouseA, "ورشة الخياطة", Clock.Today,
            new[] { new CustodyLineRequest(itemId, 20m) });
        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : string.Empty);

        (await BalanceAsync(itemId, warehouseA)).Should().Be(80m);
        (await db.JournalLines.CountAsync()).Should().Be(0);

        var line = created.Value.Lines.Single();
        var consumed = await Inventory.ConsumeCustodyAsync(created.Value.Id, new[] { (line.Id, 5m) });
        consumed.IsSuccess.Should().BeTrue(consumed.IsFailure ? consumed.Error.Message : string.Empty);

        var returned = await Inventory.ReturnCustodyAsync(created.Value.Id, new[] { (line.Id, 15m) });
        returned.IsSuccess.Should().BeTrue(returned.IsFailure ? returned.Error.Message : string.Empty);

        (await BalanceAsync(itemId, warehouseA)).Should().Be(95m);
        var stored = await db.WorkshopCustodyLines.AsNoTracking().FirstAsync(l => l.Id == line.Id);
        stored.ConsumedQty.Should().Be(5m);
        stored.ReturnedQty.Should().Be(15m);
        stored.Qty.Should().Be(20m);

        var custody = await db.WorkshopCustodies.AsNoTracking().FirstAsync(c => c.Id == created.Value.Id);
        custody.Status.Should().Be("closed");
    }

    [Fact]
    public async Task Partial_receipt_updates_only_what_arrived_and_leaves_the_rest_open()
    {
        var (db, itemId, warehouseA, _, supplierId) = await SeedAsync();

        var order = await Inventory.CreatePurchaseOrderAsync(supplierId, Clock.Today, Clock.Today.AddDays(5), null,
            "أحمد", "issued", new[] { (itemId, 50m, 210m, 0m) });
        order.IsSuccess.Should().BeTrue(order.IsFailure ? order.Error.Message : string.Empty);
        var lineId = order.Value.Lines.Single().Id;

        var first = await Inventory.ReceiveAgainstPoAsync(order.Value.Id, warehouseA, Clock.Today, 0m,
            new[] { new PoReceiptLineRequest(lineId, 20m, 20m, 0m, 210m) });
        first.IsSuccess.Should().BeTrue(first.IsFailure ? first.Error.Message : string.Empty);

        (await BalanceAsync(itemId, warehouseA)).Should().Be(120m);
        var partially = await db.PurchaseOrders.AsNoTracking().FirstAsync(p => p.Id == order.Value.Id);
        partially.Status.Should().Be("partially_received");
        (await db.PurchaseOrderLines.AsNoTracking().Where(l => l.Id == lineId).Select(l => l.ReceivedQty)
            .FirstAsync()).Should().Be(20m);

        var over = await Inventory.ReceiveAgainstPoAsync(order.Value.Id, warehouseA, Clock.Today, 0m,
            new[] { new PoReceiptLineRequest(lineId, 40m, 40m, 0m, 210m) });
        over.IsFailure.Should().BeTrue();

        var second = await Inventory.ReceiveAgainstPoAsync(order.Value.Id, warehouseA, Clock.Today, 0m,
            new[] { new PoReceiptLineRequest(lineId, 30m, 30m, 0m, 210m) });
        second.IsSuccess.Should().BeTrue(second.IsFailure ? second.Error.Message : string.Empty);

        var received = await db.PurchaseOrders.AsNoTracking().FirstAsync(p => p.Id == order.Value.Id);
        received.Status.Should().Be("received");
        (await BalanceAsync(itemId, warehouseA)).Should().Be(150m);
    }

    [Fact]
    public async Task Remaining_to_supply_never_exceeds_the_order_value()
    {
        var (db, itemId, _, _, supplierId) = await SeedAsync();

        var order = await Inventory.CreatePurchaseOrderAsync(supplierId, Clock.Today, Clock.Today.AddDays(5), null,
            "أحمد", "issued", new[] { (itemId, 50m, 210m, 0m) });
        order.IsSuccess.Should().BeTrue(order.IsFailure ? order.Error.Message : string.Empty);

        // السطور مجموعها 10,500 — نخلي ترويسة الأمر أقل شوية، زي ما بيحصل لما السطور
        // تتعدل بعد حساب الإجمالي. المتبقي مايصحّش يطلع أكبر من القيمة.
        var stored = await db.PurchaseOrders.FirstAsync(p => p.Id == order.Value.Id);
        stored.Total = 10483m;
        await db.SaveChangesAsync();

        var page = await PurchaseQueries.ScreenAsync(
            new PurchaseScreenFilter(null, "all", supplierId, null, null, 1, 50));
        var row = page.Rows.Single(r => r.Id == order.Value.Id);

        row.RemainingValue.Should().BeLessThanOrEqualTo(row.Total);
        row.RemainingValue.Should().Be(row.Total);
    }

    [Fact]
    public async Task Supplier_invoice_posts_only_the_price_difference()
    {
        var (db, itemId, warehouseA, _, supplierId) = await SeedAsync();

        var order = await Inventory.CreatePurchaseOrderAsync(supplierId, Clock.Today, null, null, null, "issued",
            new[] { (itemId, 10m, 200m, 0m) });
        var lineId = order.Value.Lines.Single().Id;

        var receipt = await Inventory.ReceiveAgainstPoAsync(order.Value.Id, warehouseA, Clock.Today, 0m,
            new[] { new PoReceiptLineRequest(lineId, 10m, 10m, 0m, 200m) });
        receipt.IsSuccess.Should().BeTrue(receipt.IsFailure ? receipt.Error.Message : string.Empty);

        var supplierAfterReceipt = await db.Suppliers.AsNoTracking().FirstAsync(s => s.Id == supplierId);
        supplierAfterReceipt.Balance.Should().Be(2000m);

        var bill = await Inventory.CreateSupplierInvoiceAsync(supplierId, order.Value.Id, "BILL-77", Clock.Today,
            Clock.Today.AddDays(30), 2200m);
        bill.IsSuccess.Should().BeTrue(bill.IsFailure ? bill.Error.Message : string.Empty);
        bill.Value.PriceVariance.Should().Be(200m);
        bill.Value.ReceivedValue.Should().Be(2000m);

        var supplierAfterBill = await db.Suppliers.AsNoTracking().FirstAsync(s => s.Id == supplierId);
        supplierAfterBill.Balance.Should().Be(2200m);

        var duplicate = await Inventory.CreateSupplierInvoiceAsync(supplierId, order.Value.Id, "BILL-77", Clock.Today,
            null, 2200m);
        duplicate.IsFailure.Should().BeTrue();

        var debits = await db.JournalLines.SumAsync(l => l.Debit);
        var credits = await db.JournalLines.SumAsync(l => l.Credit);
        debits.Should().Be(credits);
    }

    [Fact]
    public async Task Purchase_request_becomes_an_order_after_approval()
    {
        var (db, itemId, _, _, supplierId) = await SeedAsync();

        var request = await Inventory.CreatePurchaseRequestAsync("ورشة الطباعة", "الورشة", Clock.Today,
            new[] { (itemId, 30m, (string?)"الحبر قرب يخلص") });
        request.IsSuccess.Should().BeTrue(request.IsFailure ? request.Error.Message : string.Empty);

        var early = await Inventory.ConvertPurchaseRequestToOrderAsync(request.Value.Id, supplierId, null);
        early.IsFailure.Should().BeTrue();

        var approved = await Inventory.ApprovePurchaseRequestAsync(request.Value.Id);
        approved.IsSuccess.Should().BeTrue(approved.IsFailure ? approved.Error.Message : string.Empty);

        var converted = await Inventory.ConvertPurchaseRequestToOrderAsync(request.Value.Id, supplierId,
            Clock.Today.AddDays(3));
        converted.IsSuccess.Should().BeTrue(converted.IsFailure ? converted.Error.Message : string.Empty);

        var stored = await db.PurchaseRequests.AsNoTracking().FirstAsync(r => r.Id == request.Value.Id);
        stored.Status.Should().Be("converted");
        stored.PurchaseOrderId.Should().Be(converted.Value.Id);
        converted.Value.Lines.Single().Qty.Should().Be(30m);
    }

    [Fact]
    public async Task Reorder_generates_one_draft_order_per_supplier()
    {
        var (db, itemId, warehouseA, _, supplierId) = await SeedAsync();

        var order = await Inventory.CreatePurchaseOrderAsync(supplierId, Clock.Today.AddDays(-10), null, null, null,
            "received", new[] { (itemId, 40m, 200m, 0m) });
        order.IsSuccess.Should().BeTrue(order.IsFailure ? order.Error.Message : string.Empty);

        var balance = await db.StockBalances.FirstAsync(b => b.ItemId == itemId && b.WarehouseId == warehouseA);
        balance.Qty = 4m;
        await db.SaveChangesAsync();

        var suggestions = await Queries.ReorderSuggestionsAsync();
        suggestions.Should().ContainSingle();
        suggestions[0].SuggestedQty.Should().Be(16m);

        var generated = await Inventory.GenerateReorderPurchaseOrdersAsync(null, Clock.Today);
        generated.IsSuccess.Should().BeTrue(generated.IsFailure ? generated.Error.Message : string.Empty);
        generated.Value.OrderNumbers.Should().ContainSingle();
        generated.Value.ItemsCovered.Should().Be(1);

        var draft = await db.PurchaseOrders.AsNoTracking()
            .Where(p => p.PoNumber == generated.Value.OrderNumbers[0]).Include(p => p.Lines).FirstAsync();
        draft.Status.Should().Be("draft");
        draft.SupplierId.Should().Be(supplierId);
        draft.Lines.Single().Qty.Should().Be(16m);
        draft.Lines.Single().UnitPrice.Should().Be(200m);
    }

    [Fact]
    public async Task Expired_batch_cannot_be_issued()
    {
        var (db, itemId, warehouseA, _, supplierId) = await SeedAsync();

        var order = await Inventory.CreatePurchaseOrderAsync(supplierId, Clock.Today.AddDays(-60), null, null, null,
            "issued", new[] { (itemId, 10m, 200m, 0m) });
        var lineId = order.Value.Lines.Single().Id;

        var receipt = await Inventory.ReceiveAgainstPoAsync(order.Value.Id, warehouseA, Clock.Today.AddDays(-60), 0m,
            new[]
            {
                new PoReceiptLineRequest(lineId, 10m, 10m, 0m, 200m, null, "LOT-OLD", Clock.Today.AddDays(-5))
            });
        receipt.IsSuccess.Should().BeTrue(receipt.IsFailure ? receipt.Error.Message : string.Empty);

        (await db.ItemBatches.CountAsync()).Should().Be(1);

        var printingJob = new PrintingJob
        {
            JobNumber = "PJ-EXP-1", CustomerId = await db.Customers.Select(c => c.Id).FirstOrDefaultAsync(),
            QtyRequired = 10, Status = "printing", ColorsCount = 1, ScreensCount = 1, CreatedAt = Clock.UtcNow
        };
        if (printingJob.CustomerId == 0)
        {
            var customer = new Customer { Code = "C-EXP", Name = "عميل اختبار" };
            db.Customers.Add(customer);
            await db.SaveChangesAsync();
            printingJob.CustomerId = customer.Id;
        }

        db.PrintingJobs.Add(printingJob);
        await db.SaveChangesAsync();

        // الرصيد 110 لكن 10 منها منتهية الصلاحية، فصرف 105 ممنوع.
        var blocked = await Inventory.IssueAsync(warehouseA, Clock.Today, new[] { (itemId, 105m) },
            printingJobId: printingJob.Id);
        blocked.IsFailure.Should().BeTrue();
        blocked.Error.Code.Should().Be("issue.expired");

        var allowed = await Inventory.IssueAsync(warehouseA, Clock.Today, new[] { (itemId, 100m) },
            printingJobId: printingJob.Id);
        allowed.IsSuccess.Should().BeTrue(allowed.IsFailure ? allowed.Error.Message : string.Empty);
    }

    /// <summary>
    /// «آخر سعر» لازم يرجع لآخر أمر **ساري** لما الأمر الأحدث يتلغى — مش يفضل على سعر أمر ملغي.
    /// </summary>
    [Fact]
    public async Task Cancelling_the_newest_order_puts_the_last_price_back_to_the_previous_one()
    {
        var (_, itemId, _, _, supplierId) = await SeedAsync();

        var older = await Inventory.CreatePurchaseOrderAsync(supplierId, Clock.Today.AddDays(-10), null, null, null,
            "issued", new[] { (itemId, 5m, 100m, 0m) });
        older.IsSuccess.Should().BeTrue(older.IsFailure ? older.Error.Message : string.Empty);

        var newer = await Inventory.CreatePurchaseOrderAsync(supplierId, Clock.Today, null, null, null, "issued",
            new[] { (itemId, 5m, 150m, 0m) });
        newer.IsSuccess.Should().BeTrue(newer.IsFailure ? newer.Error.Message : string.Empty);

        var before = await PurchaseQueries.SupplierPriceComparisonAsync(null);
        before.Items.Should().Contain(r => r.Sku == "INV-1" && r.LastPrice == 150m, "الأحدث هو آخر سعر");

        var cancelled = await PurchaseQueries.CancelOrdersAsync(new[] { newer.Value.Id });
        cancelled.Should().Be(1);

        var after = await PurchaseQueries.SupplierPriceComparisonAsync(null);
        after.Items.Should().Contain(r => r.Sku == "INV-1" && r.LastPrice == 100m, "الأمر الملغي مش آخر سعر");
    }

    [Fact]
    public async Task Read_models_report_valuation_dead_stock_prices_and_statement()
    {
        var (db, itemId, warehouseA, _, supplierId) = await SeedAsync();

        var order = await Inventory.CreatePurchaseOrderAsync(supplierId, Clock.Today, null, null, null, "issued",
            new[] { (itemId, 10m, 250m, 0m) });
        var lineId = order.Value.Lines.Single().Id;
        await Inventory.ReceiveAgainstPoAsync(order.Value.Id, warehouseA, Clock.Today, 0m,
            new[] { new PoReceiptLineRequest(lineId, 10m, 10m, 0m, 250m) });

        var card = await Queries.ItemCardAsync(itemId);
        card.Should().NotBeNull();
        card!.Header.Qty.Should().Be(110m);
        card.Movements.Should().NotBeEmpty();
        card.LastPurchasePrice.Should().Be(250m);
        card.LastSupplier.Should().Be("شركة النصر للأصباغ");

        var valuation = await Queries.ValuationVsLastPurchaseAsync();
        valuation.Should().Contain(r => r.Sku == "INV-1" && r.LastPrice == 250m);

        // صنف تاني اتحرك آخر مرة من ٩٠ يوم — هو اللي المفروض يظهر في الراكد.
        var stale = new Item { Sku = "INV-STALE", Name = "فيلم قديم", AvgCost = 40m, MinQty = 1m };
        db.Items.Add(stale);
        await db.SaveChangesAsync();
        db.StockBalances.Add(new StockBalance
        {
            ItemId = stale.Id, WarehouseId = warehouseA, Qty = 5m, UpdatedAt = DateTime.UtcNow.AddDays(-90)
        });
        db.StockMovements.Add(new StockMovement
        {
            ItemId = stale.Id, WarehouseId = warehouseA, MovementType = "in", Qty = 5m, UnitCost = 40m,
            TotalCost = 200m, CreatedAt = DateTime.UtcNow.AddDays(-90)
        });
        await db.SaveChangesAsync();

        var (dead, _) = await Queries.DeadAndFastAsync(30);
        dead.Should().Contain(r => r.Sku == "INV-STALE");
        // الصنف اللي اتورّد ومحصّلش صرف هو أرقد حاجة في المخزن — موجود في التقرير مش متشال.
        // اللي كان غلط هو رقم الأيام المخترع (٣٠) على حاجة ممكن تكون وصلت امبارح:
        // ٩٩٩ = «مش مقاس»، والشاشة بتعرض «—» و«لم يُصرف بعد».
        dead.Should().Contain(r => r.Sku == "INV-1", "استلام بلا صرف هو ركود، بس من غير رقم أيام مخترع");
        dead.Single(r => r.Sku == "INV-1").DaysIdle.Should().BeNull("مفيش صرف خالص: الأيام مش مقاسة — مش صفر ولا ٩٩٩");
        dead.Single(r => r.Sku == "INV-1").LastMovement.Should().BeNull();

        var prices = await PurchaseQueries.SupplierPriceComparisonAsync(null);
        prices.Items.Should().Contain(r => r.Sku == "INV-1" && r.LastPrice == 250m);
        prices.Total.Should().BeGreaterThan(0);

        var followUp = await PurchaseQueries.DeliveryFollowUpAsync();
        followUp.Items.Should().NotBeNull();

        var statement = await PurchaseQueries.SupplierStatementAsync(supplierId);
        statement.Supplier.Should().Be("شركة النصر للأصباغ");
        statement.Rows.Should().NotBeEmpty();
    }

    [Fact]
    public void Item_label_barcode_encodes_the_sku_with_code39_markers()
    {
        var bars = AllamErp.Infrastructure.Reporting.ItemLabelDocument.Bars("INV-1");

        // البداية والنهاية حرف * في Code39، وكل حرف ٩ عناصر + فاصل.
        bars.Should().NotBeEmpty();
        (bars.Count % 10).Should().Be(0);
        bars.Count(b => b.IsBar).Should().BeGreaterThan(0);
        bars.Count(b => b.IsWide).Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task Printing_material_classification_drives_the_report()
    {
        var (db, itemId, _, _, _) = await SeedAsync();

        var item = await db.Items.FirstAsync(i => i.Id == itemId);
        item.MaterialKind = "ink";
        await db.SaveChangesAsync();

        var rows = await PurchaseQueries.PrintingMaterialsAsync("ink");
        rows.Items.Should().ContainSingle();
        rows.Items[0].Kind.Should().Be("ink");

        var none = await PurchaseQueries.PrintingMaterialsAsync("film");
        none.Items.Should().BeEmpty();
    }
}
