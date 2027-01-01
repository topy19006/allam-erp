using System.Reflection;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;

namespace AllamErp.Integration.Tests;

/// <summary>
/// مجسّ المراجعة: بيشغّل خدمات المخزن على قاعدة SQLite جديدة ويجرّب الحالات الحدّية
/// (كمية صفر، صرف أكبر من المتاح، رصيد مش موجود، أرقام كبيرة، عربي).
/// </summary>
public sealed class ReviewProbeTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"review-probe-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;
    private readonly IClock _clock;

    public ReviewProbeTests(ITestOutputHelper output)
    {
        _out = output;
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
        try { if (File.Exists(_path)) File.Delete(_path); } catch (IOException) { }
    }

    private async Task<(AppDbContext Db, InventoryService Inv, Item Item, int Wh, Supplier Sup, int OrderId)> SeedAsync(decimal onHand, bool createBalance = true)
    {
        var db = _scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        await _scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync();

        var wh = await db.Warehouses.OrderBy(w => w.Id).Select(w => w.Id).FirstAsync();
        var item = new Item { Sku = "PROBE-1", Name = "قماش بروب", AvgCost = 40m, SalePrice = 90m, BaseUnit = "متر" };
        var sup = new Supplier { Code = "SUP-PROBE", Name = "مورد بروب" };
        // أمر إنتاج حقيقي للصرف عليه — الصرف بيتسجل بأمر موجود، مش برقم ١ وخلاص.
        var customer = new Customer { Code = "C-PROBE", Name = "عميل بروب", CreatedAt = DateTime.UtcNow };
        db.Customers.Add(customer);
        db.Items.Add(item);
        db.Suppliers.Add(sup);
        await db.SaveChangesAsync();
        var order = new ProductionOrder
        {
            OrderNumber = "PO-PROBE", CustomerId = customer.Id, OrderDate = _clock.Today,
            Qty = 100, ProductName = "بروب", Status = "new", CreatedAt = DateTime.UtcNow
        };
        db.ProductionOrders.Add(order);
        await db.SaveChangesAsync();
        if (createBalance)
        {
            db.StockBalances.Add(new StockBalance { ItemId = item.Id, WarehouseId = wh, Qty = onHand, UpdatedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }
        return (db, _scope.ServiceProvider.GetRequiredService<InventoryService>(), item, wh, sup, order.Id);
    }

    private async Task AllowNegativeAsync(AppDbContext db)
    {
        var existing = await db.AppSettings.FirstOrDefaultAsync(a => a.Key == SettingKeys.AllowNegativeStock);
        if (existing is null)
            db.AppSettings.Add(new AppSetting { Key = SettingKeys.AllowNegativeStock, Value = "true" });
        else
            existing.Value = "true";
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task P1_issue_more_than_available_is_rejected()
    {
        var s = await SeedAsync(10m);
        var r = await s.Inv.IssueAsync(s.Wh, _clock.Today, new[] { (s.Item.Id, 15m) }, productionOrderId: s.OrderId);
        _out.WriteLine($"issue 15 of 10 -> {r.IsFailure} / {r.Error?.Message}");
        r.IsFailure.Should().BeTrue();
    }

    [Fact]
    public async Task P2_negative_issue_without_balance_row_should_write_a_negative_balance()
    {
        var s = await SeedAsync(0m, createBalance: false);
        await AllowNegativeAsync(s.Db);

        var r = await s.Inv.IssueAsync(s.Wh, _clock.Today, new[] { (s.Item.Id, 5m) },
            productionOrderId: s.OrderId, negativeReason: "تجربة مراجعة");
        _out.WriteLine($"issue 5 with no balance row -> {r.IsFailure} / {r.Error?.Message}");
        r.IsSuccess.Should().BeTrue();

        var all = await s.Db.StockBalances.AsNoTracking().ToListAsync();
        _out.WriteLine($"success={r.IsSuccess} err={r.Error?.Message} balances={all.Count} :: " +
            string.Join(" | ", all.Select(b => $"item={b.ItemId} wh={b.WarehouseId} qty={b.Qty}")));
        _out.WriteLine($"movements={await s.Db.StockMovements.AsNoTracking().CountAsync()} issueRows={await s.Db.MaterialIssues.AsNoTracking().CountAsync()}");
        var balance = await s.Db.StockBalances.AsNoTracking()
            .FirstOrDefaultAsync(b => b.ItemId == s.Item.Id && b.WarehouseId == s.Wh);
        balance.Should().NotBeNull("الصرف بالسالب لازم يظهر في رصيد المخزن");
        balance!.Qty.Should().Be(-5m);
    }

    [Fact]
    public async Task P3_zero_and_negative_qty_are_rejected()
    {
        var s = await SeedAsync(10m);
        var zero = await s.Inv.IssueAsync(s.Wh, _clock.Today, new[] { (s.Item.Id, 0m) }, productionOrderId: s.OrderId);
        var neg = await s.Inv.IssueAsync(s.Wh, _clock.Today, new[] { (s.Item.Id, -3m) }, productionOrderId: s.OrderId);
        _out.WriteLine($"zero -> {zero.IsFailure}; negative -> {neg.IsFailure}");
        zero.IsFailure.Should().BeTrue();
        neg.IsFailure.Should().BeTrue();
    }

    [Fact]
    public async Task P4_failed_multiline_issue_must_not_leave_partial_changes_in_the_context()
    {
        var s = await SeedAsync(10m);
        var short1 = new Item { Sku = "PROBE-2", Name = "صنف ناقص", AvgCost = 10m, SalePrice = 20m, BaseUnit = "قطعة" };
        s.Db.Items.Add(short1);
        await s.Db.SaveChangesAsync();
        s.Db.StockBalances.Add(new StockBalance { ItemId = short1.Id, WarehouseId = s.Wh, Qty = 1m, UpdatedAt = DateTime.UtcNow });
        await s.Db.SaveChangesAsync();

        // سطر أول سليم (١٠ من ١٠) وسطر تاني أكتر من المتاح (٥ من ١)
        var r = await s.Inv.IssueAsync(s.Wh, _clock.Today,
            new[] { (s.Item.Id, 10m), (short1.Id, 5m) }, productionOrderId: s.OrderId);
        _out.WriteLine($"multi-line issue -> {r.IsFailure} / {r.Error?.Message}");
        r.IsFailure.Should().BeTrue();

        // المستدعي لو حفظ التغييرات المعلّقة بعد الفشل، الرصيد هينزل من غير أي حركة أو قيد
        await s.Db.SaveChangesAsync();
        var qty = await s.Db.StockBalances.AsNoTracking()
            .Where(b => b.ItemId == s.Item.Id && b.WarehouseId == s.Wh).Select(b => b.Qty).FirstAsync();
        var movements = await s.Db.StockMovements.AsNoTracking().CountAsync(m => m.ItemId == s.Item.Id);
        _out.WriteLine($"balance of line 1 after failed issue + SaveChanges = {qty}; movements = {movements}");
        qty.Should().Be(10m, "سطر فشل في نفس السند مايخصمش رصيد سطر تاني من غير حركة ولا قيد");
    }

    [Fact]
    public async Task P5_zero_quantity_receipt()
    {
        var s = await SeedAsync(0m);
        var r = await s.Inv.ReceiveAsync(new ReceiptRequest(s.Sup.Id, s.Wh, _clock.Today, 0m,
            new[] { new ReceiptLineRequest(s.Item.Id, 0m, 0m, 0m, 50m) }));
        _out.WriteLine($"zero receipt -> {r.IsFailure} / {r.Error?.Message}");
        r.IsFailure.Should().BeTrue("سند بلا كمية مايتسجلش");
        r.Error.Message.Should().Contain("مفيهوش كمية");
        var balances = await s.Db.StockBalances.AsNoTracking().CountAsync(b => b.ItemId == s.Item.Id);
        var receipts = await s.Db.GoodsReceipts.AsNoTracking().CountAsync();
        _out.WriteLine($"balance rows = {balances}; receipts = {receipts}");
    }

    [Fact]
    public async Task P6_big_numbers_receipt_and_issue()
    {
        var s = await SeedAsync(0m);
        var huge = 1_000_000_000_000m; // تريليون
        var r = await s.Inv.ReceiveAsync(new ReceiptRequest(s.Sup.Id, s.Wh, _clock.Today, 0m,
            new[] { new ReceiptLineRequest(s.Item.Id, huge, huge, 0m, 999_999m) }));
        _out.WriteLine($"huge receipt -> {r.IsFailure} / {r.Error?.Message}");
        if (r.IsSuccess)
        {
            var bal = await s.Db.StockBalances.AsNoTracking().Where(b => b.ItemId == s.Item.Id).Select(b => b.Qty).FirstAsync();
            var avg = await s.Db.Items.AsNoTracking().Where(i => i.Id == s.Item.Id).Select(i => i.AvgCost).FirstAsync();
            _out.WriteLine($"balance = {bal}; avgCost = {avg}");
        }
    }

    [Fact]
    public async Task P7_arabic_customer_names_roundtrip_and_duplicate_code()
    {
        var db = _scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        await _scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync();
        db.Customers.Add(new Customer { Code = "C-AR-1", Name = "شركة النور للطباعة — فرع طنطا" });
        await db.SaveChangesAsync();
        var read = await db.Customers.AsNoTracking().FirstAsync(c => c.Code == "C-AR-1");
        _out.WriteLine($"name back = {read.Name}");
        read.Name.Should().Be("شركة النور للطباعة — فرع طنطا");

        db.Customers.Add(new Customer { Code = "C-AR-1", Name = "تاني بنفس الكود" });
        var dup = async () => await db.SaveChangesAsync();
        var threw = false;
        try { await dup(); } catch (DbUpdateException) { threw = true; }
        _out.WriteLine($"duplicate customer code rejected = {threw}");
        threw.Should().BeTrue("كود العميل لازم يكون فريد");
    }

    [Fact]
    public async Task P8_same_item_twice_on_one_issue_cannot_oversell_the_balance()
    {
        var s = await SeedAsync(10m);
        var r = await s.Inv.IssueAsync(s.Wh, _clock.Today,
            new[] { (s.Item.Id, 6m), (s.Item.Id, 6m) }, productionOrderId: s.OrderId);
        _out.WriteLine($"6+6 of 10 -> {r.IsFailure} / {r.Error?.Message}");
        r.IsFailure.Should().BeTrue("سطرين لنفس الصنف مايعدّوش الرصيد");
    }

    [Fact]
    public async Task P9_fully_rejected_receipt_is_recorded_without_a_journal()
    {
        var s = await SeedAsync(0m);
        var r = await s.Inv.ReceiveAsync(new ReceiptRequest(s.Sup.Id, s.Wh, _clock.Today, 0m,
            new[] { new ReceiptLineRequest(s.Item.Id, 5m, 0m, 5m, 50m, "تالف") }));
        _out.WriteLine($"fully rejected receipt -> {r.IsFailure} / {r.Error?.Message}");
        r.IsSuccess.Should().BeTrue("لازم تسجيل رفض كامل من غير حركة مخزن ولا قيد");
        (await s.Db.GoodsReceipts.AsNoTracking().CountAsync()).Should().Be(1);
        (await s.Db.StockMovements.AsNoTracking().CountAsync(m => m.ItemId == s.Item.Id)).Should().Be(0);
    }

    // ===== الجولة التانية: تحويلات، أوامر خياطة، رصيد سالب ثم استلام =====

    [Fact]
    public async Task P10_transfer_more_than_available_is_rejected()
    {
        var s = await SeedAsync(10m);
        var wh2 = await s.Db.Warehouses.OrderBy(w => w.Id).Skip(1).Select(w => w.Id).FirstAsync();
        // التحويل بيتعمل مسودة، والرصيد بيتحقق وقت الاعتماد.
        var draft = await s.Inv.CreateTransferAsync(s.Wh, wh2, _clock.Today, new[] { (s.Item.Id, 25m) });
        _out.WriteLine($"draft transfer 25 of 10 -> {draft.IsFailure} / {draft.Error?.Message}");
        draft.IsSuccess.Should().BeTrue();
        var approve = await s.Inv.ApproveTransferAsync(draft.Value.Id);
        _out.WriteLine($"approve transfer 25 of 10 -> {approve.IsFailure} / {approve.Error?.Message}");
        approve.IsFailure.Should().BeTrue("اعتماد تحويل أكبر من الرصيد لازم يترفض");

        var zero = await s.Inv.CreateTransferAsync(s.Wh, wh2, _clock.Today, new[] { (s.Item.Id, 0m) });
        _out.WriteLine($"transfer 0 -> {zero.IsFailure} / {zero.Error?.Message}");
        zero.IsFailure.Should().BeTrue("سطر بكمية صفر مايتعملش تحويل");
    }

    [Fact]
    public async Task P11_sewing_order_without_customer_or_with_zero_qty_is_rejected()
    {
        var s = await SeedAsync(0m);
        var sewing = _scope.ServiceProvider.GetRequiredService<SewingService>();
        var stage = await s.Db.ProductionStages.OrderBy(x => x.SortOrder).Select(x => x.Id).FirstAsync();
        SewingOrderRequest Req(int customer, int qty) => new(
            customer, "تيشيرت", OperationMode.OwnAccount, true, 0m, qty, 150m, 30m, 60m, 10m, 20m, 30m,
            _clock.Today, _clock.Today.AddDays(7), null,
            new[] { new SewingStageEntry(stage, qty, 5m, 4m, 10m) });

        var noCustomer = await sewing.SaveAsync(null, Req(0, 100));
        _out.WriteLine($"sewing no customer -> {noCustomer.IsFailure} / {noCustomer.Error?.Message}");
        noCustomer.IsFailure.Should().BeTrue();

        var customer = new Customer { Code = "CUS-SEW", Name = "عميل خياطة" };
        s.Db.Customers.Add(customer);
        await s.Db.SaveChangesAsync();

        var zeroQty = await sewing.SaveAsync(null, Req(customer.Id, 0));
        _out.WriteLine($"sewing zero qty -> {zeroQty.IsFailure} / {zeroQty.Error?.Message}");
        zeroQty.IsFailure.Should().BeTrue();
    }

    [Fact]
    public async Task P12_receipt_onto_a_negative_balance_keeps_the_numbers_straight()
    {
        var s = await SeedAsync(0m);
        var existing = await s.Db.StockBalances.FirstAsync(b => b.ItemId == s.Item.Id && b.WarehouseId == s.Wh);
        existing.Qty = -5m;
        await s.Db.SaveChangesAsync();

        var r = await s.Inv.ReceiveAsync(new ReceiptRequest(s.Sup.Id, s.Wh, _clock.Today, 0m,
            new[] { new ReceiptLineRequest(s.Item.Id, 10m, 10m, 0m, 100m) }));
        _out.WriteLine($"receipt 10 onto -5 -> {r.IsFailure} / {r.Error?.Message}");
        r.IsSuccess.Should().BeTrue();

        var bal = await s.Db.StockBalances.AsNoTracking().Where(b => b.ItemId == s.Item.Id && b.WarehouseId == s.Wh).Select(b => b.Qty).FirstAsync();
        var avg = await s.Db.Items.AsNoTracking().Where(i => i.Id == s.Item.Id).Select(i => i.AvgCost).FirstAsync();
        _out.WriteLine($"balance after = {bal}; avgCost = {avg}");
        bal.Should().Be(5m);
        _out.WriteLine($"stock value at avg = {bal * avg}");
    }

    // ===== الجولة التالتة: تكلفة DTF بدون إعدادات، مقاسات صفر، وحدات =====

    private DtfCostRequest DtfReq(int qty = 10, decimal w = 20m, decimal h = 30m, int? printer = null, int? film = null) =>
        new(new[] { new DtfDesignRequest("تصميم", w, h, qty, false, true) },
            printer, null, "عادي", false, null, false, true, 0m, 500m, true, 0m, film);

    [Fact]
    public async Task P13_dtf_cost_preview_without_printer_or_film_gives_a_clear_error()
    {
        var s = await SeedAsync(0m);
        var cost = _scope.ServiceProvider.GetRequiredService<DtfCostService>();
        try
        {
            var preview = await cost.PreviewAsync(DtfReq(), "ORDER");
            _out.WriteLine($"preview without printer -> ok, total={preview.Cost.TotalCost}");
        }
        catch (Exception ex)
        {
            _out.WriteLine($"preview without printer -> {ex.GetType().Name}: {ex.Message}");
            ex.Should().BeOfType<DomainException>("لازم رسالة عربية واضحة مش انهيار");
            ex.Message.Should().NotBeNullOrWhiteSpace();
        }
    }

    [Fact]
    public async Task P14_dtf_design_with_zero_size_or_qty_is_rejected()
    {
        var s = await SeedAsync(0m);
        var cost = _scope.ServiceProvider.GetRequiredService<DtfCostService>();
        foreach (var (label, req) in new[]
                 {
                     ("zero width", DtfReq(w: 0m)),
                     ("zero height", DtfReq(h: 0m)),
                     ("zero qty", DtfReq(qty: 0)),
                 })
        {
            try
            {
                var preview = await cost.PreviewAsync(req, "ORDER");
                _out.WriteLine($"{label} -> ok total={preview.Cost.TotalCost} (مفيش رفض)");
            }
            catch (Exception ex)
            {
                _out.WriteLine($"{label} -> {ex.GetType().Name}: {ex.Message}");
            }
        }
    }

    [Fact]
    public async Task P15_unit_conversion_roundtrip_and_missing_conversion()
    {
        var s = await SeedAsync(10m);
        var save = await s.Inv.SaveUnitConversionAsync(s.Item.Id, "لفة", "متر", 50m);
        save.IsSuccess.Should().BeTrue(save.IsFailure ? save.Error.Message : "");
        var toBase = await s.Inv.ToBaseUnitAsync(s.Item.Id, 2m, "لفة");
        _out.WriteLine($"2 لفة -> {toBase.Value} متر");
        toBase.Value.Should().Be(100m);

        var missing = await s.Inv.ToBaseUnitAsync(s.Item.Id, 2m, "كرتونة");
        _out.WriteLine($"unknown unit -> {missing.IsFailure} / {missing.Error?.Message}");
        missing.IsFailure.Should().BeTrue();

        var zeroFactor = await s.Inv.SaveUnitConversionAsync(s.Item.Id, "كرتونة", "متر", 0m);
        _out.WriteLine($"zero factor -> {zeroFactor.IsFailure} / {zeroFactor.Error?.Message}");
        zeroFactor.IsFailure.Should().BeTrue();
    }

    // ===== الجولة الرابعة: أوامر الطباعة/السلك بقيم حدّية =====

    [Fact]
    public async Task P16_printing_job_with_zero_colors_or_negative_price()
    {
        var s = await SeedAsync(0m);
        var printing = _scope.ServiceProvider.GetRequiredService<PrintingService>();
        var customer = new Customer { Code = "CUS-PRN", Name = "عميل طباعة" };
        s.Db.Customers.Add(customer);
        await s.Db.SaveChangesAsync();

        var ok = await printing.CreateJobAsync(new PrintingJobRequest(customer.Id, "تصميم", 500, "عميل", 50m, 1, 1));
        _out.WriteLine($"normal job -> {ok.IsFailure} / {ok.Error?.Message}");

        var noColors = await printing.CreateJobAsync(new PrintingJobRequest(customer.Id, "تصميم", 500, "عميل", 50m, 0, 0));
        _out.WriteLine($"zero colors/screens -> {noColors.IsFailure} / {noColors.Error?.Message}");
        noColors.IsFailure.Should().BeTrue("أمر طباعة بلا ألوان ولا شاشات مايتسجلش");

        var negativePrice = await printing.CreateJobAsync(new PrintingJobRequest(customer.Id, "تصميم", 500, "عميل", -50m, 1, 1));
        _out.WriteLine($"negative sale price -> {negativePrice.IsFailure} / {negativePrice.Error?.Message}");
        negativePrice.IsFailure.Should().BeTrue("سعر بيع سالب مايتقبلش");

        var emptyDesign = await printing.CreateJobAsync(new PrintingJobRequest(customer.Id, "   ", 500, "عميل", 50m, 1, 1));
        _out.WriteLine($"empty design name -> {emptyDesign.IsFailure} / {emptyDesign.Error?.Message}");
        emptyDesign.IsFailure.Should().BeTrue("اسم التصميم مطلوب");
    }

    [Fact]
    public async Task P17_po_receipt_all_rejected_is_recorded_without_a_journal()
    {
        var s = await SeedAsync(0m);
        var po = new PurchaseOrder
        {
            PoNumber = "PO-PROBE-1", SupplierId = s.Sup.Id, OrderDate = _clock.Today,
            Status = "approved", Subtotal = 500m, Total = 500m, CreatedAt = DateTime.UtcNow
        };
        s.Db.PurchaseOrders.Add(po);
        await s.Db.SaveChangesAsync();
        var line = new PurchaseOrderLine { PoId = po.Id, ItemId = s.Item.Id, Qty = 10m, UnitPrice = 50m };
        s.Db.PurchaseOrderLines.Add(line);
        await s.Db.SaveChangesAsync();

        var r = await s.Inv.ReceiveAgainstPoAsync(po.Id, s.Wh, _clock.Today, 0m,
            new[] { new PoReceiptLineRequest(line.Id, 10m, 0m, 10m, 50m, "تالف", null, null) });
        _out.WriteLine($"po receipt all rejected -> {r.IsFailure} / {r.Error?.Message}");
        r.IsSuccess.Should().BeTrue("لازم تسجيل استلام كله مرفوض من غير قيد");
        (await s.Db.StockMovements.AsNoTracking().CountAsync(m => m.ItemId == s.Item.Id)).Should().Be(0);
    }
}
