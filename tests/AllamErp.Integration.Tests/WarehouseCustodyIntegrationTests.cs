using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Services;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// تكامل المخازن وأمانة القماش على قاعدة SQLite حقيقية: جرد الأمانة وسند الزيادة/العجز،
/// التحويل الداخلي بين قسمين (مخزون + أرباح)، وشجرة المخازن مع سطر الأمانة تحت السبليميشن.
/// </summary>
public sealed class WarehouseCustodyIntegrationTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-erp-wh-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;
    private readonly int _customerId;
    private readonly int _sewingId;
    private readonly int _silkId;
    private readonly int _subId;
    private readonly int _itemId;

    public WarehouseCustodyIntegrationTests()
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
            Permissions = typeof(Modules).GetFields(System.Reflection.BindingFlags.Public |
                                                    System.Reflection.BindingFlags.Static)
                .Where(f => f.FieldType == typeof(string))
                .Select(f => (string)f.GetValue(null)!)
                .ToDictionary(m => m, _ => new ModulePermission(true, true, true, true, true))
        });

        Db.Database.EnsureCreated();
        Service<DbSeeder>().SeedAsync().GetAwaiter().GetResult();

        var customer = new Customer { Code = "C-WH-1", Name = "مصنع النور", Balance = 0m };
        Db.Customers.Add(customer);

        var sewing = new Warehouse { Code = "WH-SEW", NameAr = "مخزن الخياطة", Kind = WarehouseKinds.Garment };
        var silk = new Warehouse { Code = "WH-SILK", NameAr = "مخزن السلك سكرين", Kind = WarehouseKinds.Printing };
        var sub = new Warehouse { Code = "WH-SUB", NameAr = "مخزن السبليميشن", Kind = WarehouseKinds.Sub };
        Db.Warehouses.AddRange(sewing, silk, sub);

        var item = new Item { Sku = "FAB-001", Name = "قماش أبيض", AvgCost = 30m, BaseUnit = "متر" };
        Db.Items.Add(item);
        Db.SaveChanges();

        _customerId = customer.Id;
        _sewingId = sewing.Id;
        _silkId = silk.Id;
        _subId = sub.Id;
        _itemId = item.Id;

        Db.StockBalances.Add(new StockBalance
        {
            ItemId = _itemId, WarehouseId = _sewingId, Qty = 100m, UpdatedAt = DateTime.UtcNow
        });
        Db.SaveChanges();
    }

    public void Dispose()
    {
        _scope.Dispose();
        _provider.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { if (File.Exists(_path)) File.Delete(_path); } catch (IOException) { }
    }

    private AppDbContext Db => _scope.ServiceProvider.GetRequiredService<AppDbContext>();
    private T Service<T>() where T : notnull => _scope.ServiceProvider.GetRequiredService<T>();

    [Fact]
    public async Task Seeded_first_run_opens_a_wired_tree_without_a_setup_note()
    {
        var central = await Db.Warehouses.SingleAsync(w => w.Kind == WarehouseKinds.Central);
        central.ParentWarehouseId.Should().BeNull();

        var departmentKinds = new[]
        {
            WarehouseKinds.Garment, WarehouseKinds.Printing, WarehouseKinds.Dtf, WarehouseKinds.Sub,
            WarehouseKinds.Finished, WarehouseKinds.Scrap
        };
        var seededCodes = new[] { "GARMENT", "PRINTING", "DTF", "SUB", "FINISHED", "SCRAP" };
        var children = await Db.Warehouses
            .Where(w => w.Id != central.Id && seededCodes.Contains(w.Code) && departmentKinds.Contains(w.Kind))
            .ToListAsync();

        children.Should().HaveCount(6);
        children.Should().OnlyContain(w => w.ParentWarehouseId == central.Id);

        var tree = await Service<InventoryQueryService>().WarehouseTreeAsync();

        tree.Rows[0].Name.Should().Be("المخزن المركزي");
        tree.Rows[0].Depth.Should().Be(0);
        tree.Rows.Should().NotContain(r => (r.Note ?? string.Empty).Contains("اضبط"));
        tree.Rows.Should().NotContain(r => (r.Note ?? string.Empty).Contains("مفيش مخزن متسجل"));
        tree.Rows.Should().NotContain(r => r.Code == "UNCLASSIFIED");
        tree.Rows.Should().Contain(r => r.Code == "DTF" && r.Depth == 1);
        tree.Rows.Should().Contain(r => r.Code == "SUB" && r.Depth == 1);
        tree.Balanced.Should().BeTrue();
    }

    /// <summary>
    /// نسبة عيوب DTF اللي البرنامج بيفتح بيها صفر: مفيش أي نسبة توصل لتكلفة أمر
    /// غير اللي محمد بيكتبها في خانة الهالك بنفسه.
    /// </summary>
    [Fact]
    public async Task Seeded_dtf_defect_rate_is_zero()
    {
        var setting = await Db.AppSettings.SingleAsync(s => s.Key == DtfSettingKeys.DefectRatePct);

        setting.Value.Should().Be("0");
    }

    [Fact]
    public async Task Custody_count_creates_a_deficit_voucher_on_the_customer_and_the_balance_follows_the_count()    {
        var custody = Service<CustomerCustodyService>();
        var received = await custody.ReceiveAsync(new ReceiveCustodyRequest(_customerId, "جيرسيه أبيض", 160m, 4,
            500m, new DateOnly(2026, 12, 25), _subId, null, null));
        received.IsSuccess.Should().BeTrue();

        var issued = await custody.IssueAsync(new IssueCustodyRequest(received.Value.Id, 100m,
            new DateOnly(2026, 12, 25), null, null));
        issued.IsSuccess.Should().BeTrue();
        (await Db.CustomerCustodies.AsNoTracking().SingleAsync(c => c.Id == received.Value.Id))
            .Balance.Should().Be(400m);

        var session = await custody.StartCountAsync(null, new DateOnly(2026, 12, 26));
        session.IsSuccess.Should().BeTrue();
        session.Value.Lines.Should().HaveCount(1);

        var saved = await custody.SaveCountAsync(session.Value.Id, new[] { (received.Value.Id, 385m) });
        saved.IsSuccess.Should().BeTrue();
        saved.Value.Lines.Single().VarianceMetres.Should().Be(-15m);

        var approved = await custody.ApproveCountAsync(session.Value.Id);
        approved.IsSuccess.Should().BeTrue();
        approved.Value.Status.Should().Be("approved");

        var reloaded = await Db.CustomerCustodies.AsNoTracking().SingleAsync(c => c.Id == received.Value.Id);
        reloaded.Balance.Should().Be(385m);
        reloaded.MetresOut.Should().Be(115m);

        var deficit = await Db.CustomerCustodyVouchers.AsNoTracking()
            .SingleAsync(v => v.Kind == CustodyVoucherKind.Deficit);
        deficit.Metres.Should().Be(15m);
        deficit.CustomerId.Should().Be(_customerId);
        deficit.CountSessionId.Should().Be(session.Value.Id);
        deficit.VoucherNumber.Should().StartWith("CFO-");

        var line = await Db.CustomerCustodyCountLines.AsNoTracking().SingleAsync();
        line.VoucherId.Should().Be(deficit.Id);

        var statement = await custody.StatementAsync(_customerId);
        statement.Last().RunningBalance.Should().Be(385m);
        statement.Sum(r => CustodyVoucherKind.Increases(r.Kind) ? r.Metres : -r.Metres).Should().Be(385m);
    }

    [Fact]
    public async Task Custody_count_surplus_increases_the_balance_and_is_attributed_to_the_customer()
    {
        var custody = Service<CustomerCustodyService>();
        var received = await custody.ReceiveAsync(new ReceiveCustodyRequest(_customerId, "قطن", 180m, 2,
            200m, new DateOnly(2026, 12, 25), _subId, null, null));

        var session = await custody.StartCountAsync(_customerId, new DateOnly(2026, 12, 26));
        await custody.SaveCountAsync(session.Value.Id, new[] { (received.Value.Id, 212m) });
        var approved = await custody.ApproveCountAsync(session.Value.Id);

        approved.IsSuccess.Should().BeTrue();
        (await Db.CustomerCustodies.AsNoTracking().SingleAsync(c => c.Id == received.Value.Id))
            .Balance.Should().Be(212m);
        (await Db.CustomerCustodyVouchers.AsNoTracking().CountAsync(v => v.Kind == CustodyVoucherKind.Surplus))
            .Should().Be(1);
    }

    [Fact]
    public async Task Department_transfer_moves_stock_between_two_departments_and_records_it_in_the_profits()
    {
        var transfers = Service<DepartmentTransferService>();

        var result = await transfers.CreateAsync(new DepartmentTransferRequest(_sewingId, _silkId,
            new DateOnly(2026, 12, 25), new[] { new DepartmentTransferLine(_itemId, 40m) }, "قماش للطباعة"));

        result.IsSuccess.Should().BeTrue();
        result.Value.FromDepartment.Should().Be(Departments.Sewing);
        result.Value.ToDepartment.Should().Be(Departments.Silk);
        result.Value.Value.Should().Be(1200m);

        var from = await Db.StockBalances.AsNoTracking()
            .SingleAsync(b => b.WarehouseId == _sewingId && b.ItemId == _itemId);
        from.Qty.Should().Be(60m);

        var to = await Db.StockBalances.AsNoTracking()
            .SingleAsync(b => b.WarehouseId == _silkId && b.ItemId == _itemId);
        to.Qty.Should().Be(40m);

        var stockTransfer = await Db.StockTransfers.AsNoTracking().SingleAsync();
        stockTransfer.Status.Should().Be("approved");
        stockTransfer.TransferNumber.Should().Be(result.Value.TransferNumber);

        var profitRow = await Db.DepartmentTransfers.AsNoTracking().SingleAsync();
        profitRow.FromDepartment.Should().Be(Departments.Sewing);
        profitRow.ToDepartment.Should().Be(Departments.Silk);
        profitRow.Amount.Should().Be(1200m);
        profitRow.StockTransferId.Should().Be(stockTransfer.Id);
    }

    [Fact]
    public async Task Department_transfer_between_the_same_department_is_refused()
    {
        var secondSewing = new Warehouse { Code = "WH-SEW-2", NameAr = "مخزن خياطة تاني", Kind = WarehouseKinds.Garment };
        Db.Warehouses.Add(secondSewing);
        await Db.SaveChangesAsync();

        var result = await Service<DepartmentTransferService>().CreateAsync(new DepartmentTransferRequest(_sewingId,
            secondSewing.Id, new DateOnly(2026, 12, 25), new[] { new DepartmentTransferLine(_itemId, 5m) }, null));

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("deptTransfer.sameDepartment");
        (await Db.StockTransfers.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Warehouse_tree_puts_branches_under_an_explicit_central_and_keeps_custody_out_of_the_value()
    {
        var central = new Warehouse { Code = "WH-C", NameAr = "المخزن المركزي", Kind = WarehouseKinds.Central };
        Db.Warehouses.Add(central);
        await Db.SaveChangesAsync();

        var custody = Service<CustomerCustodyService>();
        await custody.ReceiveAsync(new ReceiveCustodyRequest(_customerId, "جيرسيه", 160m, 4, 1750m,
            new DateOnly(2026, 12, 25), _subId, null, null));

        var tree = await Service<InventoryQueryService>().WarehouseTreeAsync();

        tree.Rows[0].Name.Should().Be("المخزن المركزي");
        tree.CustodyMetres.Should().Be(1750m);
        // المركزي = مجموع كل السطور تحته (فروع + متبقي في المركزي + غير مصنف) — الأرقام المطلقة بتعتمد على داتا التهيئة.
        var childRows = tree.Rows.Where(r => r.Depth == 1).ToList();
        tree.CentralValue.Should().Be(childRows.Sum(r => r.Value));
        tree.CentralItemCount.Should().Be(childRows.Sum(r => r.ItemCount));

        var custodyLine = tree.Rows.Single(r => r.IsCustodyLine);
        custodyLine.Value.Should().Be(0m);
        custodyLine.Note.Should().Contain("جرد منفصل · مش في القيمة");
        custodyLine.Depth.Should().Be(2);

        // سطر الأمانة بييجي مرة واحدة، تحت فرع سبليميشن (ممكن يكون فيه أكتر من مخزن سبليميشن).
        var list = tree.Rows.ToList();
        var custodyIndex = list.FindIndex(r => r.IsCustodyLine);
        custodyIndex.Should().BeGreaterThan(0);
        list[custodyIndex - 1].KindLabel.Should().Be("السبليميشن");
        list[custodyIndex - 1].Depth.Should().Be(1);
        list.Count(r => r.IsCustodyLine).Should().Be(1);
    }

    /// <summary>
    /// السجل الوحيد لوجود أي مخزن هو جدول المخازن: شاشة ضبط الشجرة وشجرة الأرصدة
    /// وفلتر المخزن في الجرد كلهم بيقرأوا نفس الصفوف. مخزن الأمانة كان قبل كده
    /// سطر ثابت في كود الشجرة، فماكانش ليه تعريف ولا فلتر.
    /// </summary>
    [Fact]
    public async Task Warehouse_registry_is_the_only_definition_and_the_custody_line_comes_from_it()
    {
        var custody = await Db.Warehouses.SingleAsync(w => w.Kind == WarehouseKinds.Custody);
        var central = await Db.Warehouses.SingleAsync(w => w.Kind == WarehouseKinds.Central);

        custody.Code.Should().Be("CUSTODY");
        custody.IsDeleted.Should().BeFalse();
        custody.ParentWarehouseId.Should().Be(central.Id);

        var setupRows = await Service<WarehouseTreeService>().RowsAsync();
        setupRows.Should().Contain(r => r.Id == custody.Id && r.KindLabel == "أمانة عملاء");

        var filterList = await Service<WarehouseService>().ListAsync();
        filterList.Should().Contain(w => w.Id == custody.Id);

        var tree = await Service<InventoryQueryService>().WarehouseTreeAsync();
        var custodyLine = tree.Rows.Single(r => r.IsCustodyLine);
        custodyLine.WarehouseId.Should().Be(custody.Id);
        custodyLine.Code.Should().Be(custody.Code);
        custodyLine.Name.Should().Be(custody.NameAr);
        custodyLine.Value.Should().Be(0m);
    }

    /// <summary>أي مخزن عليه رصيد لازم يبقى ليه سطر في الشجرة — التام والهالك بقوا سطرين مش سطر مدموج.</summary>
    [Fact]
    public async Task Every_warehouse_that_holds_a_balance_gets_its_own_row()
    {
        var finished = await Db.Warehouses.SingleAsync(w => w.Kind == WarehouseKinds.Finished);
        var scrap = await Db.Warehouses.SingleAsync(w => w.Kind == WarehouseKinds.Scrap);

        Db.StockBalances.AddRange(
            new StockBalance { ItemId = _itemId, WarehouseId = finished.Id, Qty = 5m, UpdatedAt = DateTime.UtcNow },
            new StockBalance { ItemId = _itemId, WarehouseId = scrap.Id, Qty = 2m, UpdatedAt = DateTime.UtcNow });
        await Db.SaveChangesAsync();

        var tree = await Service<InventoryQueryService>().WarehouseTreeAsync();

        tree.Rows.Should().Contain(r => r.WarehouseId == finished.Id && r.Qty == 5m);
        tree.Rows.Should().Contain(r => r.WarehouseId == scrap.Id && r.Qty == 2m);
        tree.Rows.Where(r => r.Depth == 1).Sum(r => r.Qty).Should().Be(tree.Rows[0].Qty);
    }

    /// <summary>
    /// مخزن رصيده صفر لازم يظهر في الأرصدة زي التام والهالك والأمانة — الإخفاء بيخلّي
    /// المستخدم يفتكر إن إنشاء المخزن فشل.
    /// </summary>
    [Fact]
    public async Task A_zero_stock_warehouse_still_gets_a_row_in_the_balances_tree()
    {
        var odd = new Warehouse { Code = "WH-EMPTY", NameAr = "مخزن لسه فاضي", Kind = "raw" };
        Db.Warehouses.Add(odd);
        await Db.SaveChangesAsync();

        var tree = await Service<InventoryQueryService>().WarehouseTreeAsync();

        tree.Rows.Should().Contain(r => r.WarehouseId == odd.Id && r.Qty == 0m && r.ItemCount == 0);
        tree.Rows.Where(r => r.Depth == 1).Sum(r => r.Value).Should().Be(tree.CentralValue);
    }

    /// <summary>حذف مخزن الأمانة وأمتار العملاء مسجلة بيسيب أمتار من غير سطر — ممنوع.</summary>
    [Fact]
    public async Task Deleting_the_custody_warehouse_is_refused_while_customer_fabric_is_recorded()
    {
        await Service<CustomerCustodyService>().ReceiveAsync(new ReceiveCustodyRequest(_customerId, "قطن", 150m, 2,
            100m, new DateOnly(2026, 12, 25), _subId, null, null));

        var custody = await Db.Warehouses.SingleAsync(w => w.Kind == WarehouseKinds.Custody);
        var result = await Service<WarehouseService>().DeleteAsync(custody.Id);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("warehouse.custody");
        (await Db.Warehouses.AsNoTracking().SingleAsync(w => w.Id == custody.Id)).IsDeleted.Should().BeFalse();
    }

    /// <summary>مخزن بيتعمل مرة واحدة يظهر في التلات شاشات، ولما يتمسح يختفي من التلاتة.</summary>
    [Fact]
    public async Task A_warehouse_created_once_shows_everywhere_and_disappears_everywhere()
    {
        var created = await Service<WarehouseService>().CreateAsync(
            new WarehouseDraft("WH-NEW", "مخزن جديد", WarehouseKinds.Garment, null, null));
        created.IsSuccess.Should().BeTrue();
        var id = created.Value.Id;

        (await Service<WarehouseTreeService>().RowsAsync()).Should().Contain(r => r.Id == id);
        (await Service<WarehouseService>().ListAsync()).Should().Contain(w => w.Id == id);

        Db.StockBalances.Add(new StockBalance
        {
            ItemId = _itemId, WarehouseId = id, Qty = 3m, UpdatedAt = DateTime.UtcNow
        });
        await Db.SaveChangesAsync();

        (await Service<InventoryQueryService>().WarehouseTreeAsync()).Rows
            .Should().Contain(r => r.WarehouseId == id && r.Qty == 3m);

        // فيه رصيد: الحذف ممنوع
        (await Service<WarehouseService>().DeleteAsync(id)).IsFailure.Should().BeTrue();

        Db.StockBalances.Remove(await Db.StockBalances.SingleAsync(b => b.WarehouseId == id));
        await Db.SaveChangesAsync();
        (await Service<WarehouseService>().DeleteAsync(id)).IsSuccess.Should().BeTrue();

        (await Service<WarehouseTreeService>().RowsAsync()).Should().NotContain(r => r.Id == id);
        (await Service<InventoryQueryService>().WarehouseTreeAsync()).Rows.Should().NotContain(r => r.WarehouseId == id);
        (await Service<WarehouseService>().ListAsync()).Should().NotContain(w => w.Id == id);
    }

    /// <summary>
    /// مستخدم مقيّد بمخزن واحد: القوايم والشجرة بتضيق عليه، والعملية على مخزن تاني بترفض.
    /// الاتنين لازم يبقوا صح — قايمة بتعرض حاجة العملية هترفضها بتخلّي المستخدم يفتكر البرنامج بايظ.
    /// </summary>
    [Fact]
    public async Task A_restricted_user_sees_only_their_warehouse_and_cannot_operate_outside_it()
    {
        var garment = await Db.Warehouses.SingleAsync(w => w.Code == "GARMENT");
        var printing = await Db.Warehouses.SingleAsync(w => w.Code == "PRINTING");

        Db.AppSettings.Add(new AppSetting
        {
            Key = WarehouseScopeService.KeyFor(1), Value = garment.Id.ToString(), DataType = "string"
        });
        await Db.SaveChangesAsync();

        var query = Service<InventoryQueryService>();
        (await query.WarehousesAsync()).Select(w => w.Id).Should().Equal(garment.Id);
        (await Service<WarehouseService>().ListAsync()).Select(w => w.Id).Should().Equal(garment.Id);
        // شاشة ضبط الشجرة كاملة: دي اللي النطاق بيتحدد منها.
        (await Service<WarehouseTreeService>().RowsAsync()).Count.Should().BeGreaterThan(1);

        var tree = await query.WarehouseTreeAsync();
        tree.Rows.Where(r => r.WarehouseId is not null).Select(r => r.WarehouseId!.Value)
            .Distinct().Should().Equal(garment.Id);

        // العملية على المخزن المسموح بتعدّي، وعلى مخزن برّه النطاق بترفض.
        var scope = Service<WarehouseScopeService>();
        (await scope.EnsureAccessAsync(garment.Id)).IsSuccess.Should().BeTrue();
        var denied = await scope.EnsureAccessAsync(printing.Id);
        denied.IsFailure.Should().BeTrue();
        denied.Error.Code.Should().Be("scope.warehouse");

        var supplier = new Supplier { Code = "S-SCOPE", Name = "مورد النطاق" };
        Db.Suppliers.Add(supplier);
        await Db.SaveChangesAsync();

        var receipt = await Service<InventoryService>().ReceiveAsync(new ReceiptRequest(supplier.Id, printing.Id,
            new DateOnly(2026, 12, 25), 0m,
            new[] { new ReceiptLineRequest(_itemId, 5m, 5m, 0m, 10m) }));

        receipt.IsFailure.Should().BeTrue();
        receipt.Error.Code.Should().Be("scope.warehouse");
    }

    [Fact]
    public async Task Setting_the_parent_keeps_the_tree_a_tree()
    {
        var central = new Warehouse { Code = "WH-C2", NameAr = "المخزن المركزي", Kind = WarehouseKinds.Central };
        Db.Warehouses.Add(central);
        await Db.SaveChangesAsync();

        var service = Service<WarehouseTreeService>();

        (await service.SetParentAsync(_sewingId, central.Id)).IsSuccess.Should().BeTrue();
        (await Db.Warehouses.AsNoTracking().SingleAsync(w => w.Id == _sewingId))
            .ParentWarehouseId.Should().Be(central.Id);

        // مخزن قسم ميكونش أب
        var wrongParent = await service.SetParentAsync(_silkId, _sewingId);
        wrongParent.IsFailure.Should().BeTrue();
        wrongParent.Error.Code.Should().Be("warehouseTree.parentKind");

        // مفيش دورة: المركزي ميتحطش تحت قسم
        (await service.SetParentAsync(central.Id, _sewingId)).IsFailure.Should().BeTrue();

        // المخزن ميكونش أب نفسه
        (await service.SetParentAsync(_silkId, _silkId)).IsFailure.Should().BeTrue();

        var rows = await service.RowsAsync();
        rows.Single(r => r.Id == _sewingId).ParentName.Should().Be("المخزن المركزي");
    }

    [Fact]
    public async Task Opening_stock_posts_the_quantity_and_the_journal_together()
    {
        var item = new Item { Sku = "OPEN-001", Name = "قماش افتتاحي", BaseUnit = "متر", AvgCost = 0m };
        Db.Items.Add(item);
        await Db.SaveChangesAsync();

        var lines = new[]
        {
            new OpeningBalanceLine("stock", "قماش افتتاحي", 250m, 0m, null, item.Id, _silkId, 10m),
            new OpeningBalanceLine("cash", "خزينة", 0m, 250m, null)
        };

        var result = await Service<PeriodCloseService>().PostOpeningAsync(new DateOnly(2026, 12, 25), lines);

        result.IsSuccess.Should().BeTrue();

        var balance = await Db.StockBalances.AsNoTracking()
            .SingleAsync(b => b.ItemId == item.Id && b.WarehouseId == _silkId);
        balance.Qty.Should().Be(10m);

        var movement = await Db.StockMovements.AsNoTracking().SingleAsync(m => m.ItemId == item.Id);
        movement.MovementType.Should().Be("opening");
        movement.Qty.Should().Be(10m);
        movement.TotalCost.Should().Be(250m);

        (await Db.Items.AsNoTracking().SingleAsync(i => i.Id == item.Id)).AvgCost.Should().Be(25m);
        (await Db.JournalEntries.CountAsync()).Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task Opening_stock_is_refused_on_a_warehouse_that_already_has_stock()
    {
        var lines = new[]
        {
            new OpeningBalanceLine("stock", "قماش", 300m, 0m, null, _itemId, _sewingId, 10m),
            new OpeningBalanceLine("cash", "خزينة", 0m, 300m, null)
        };

        var result = await Service<PeriodCloseService>().PostOpeningAsync(new DateOnly(2026, 12, 25), lines);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("openingStock.notEmpty");
        (await Db.StockBalances.AsNoTracking()
            .SingleAsync(b => b.ItemId == _itemId && b.WarehouseId == _sewingId)).Qty.Should().Be(100m);
        (await Db.StockMovements.CountAsync(m => m.MovementType == "opening")).Should().Be(0);
    }

    [Fact]
    public async Task A_second_opening_posting_is_refused_after_the_first_one()
    {
        var firstItem = new Item { Sku = "OPEN-A", Name = "صنف افتتاحي أول", BaseUnit = "متر" };
        var secondItem = new Item { Sku = "OPEN-B", Name = "صنف افتتاحي تاني", BaseUnit = "متر" };
        Db.Items.AddRange(firstItem, secondItem);
        await Db.SaveChangesAsync();

        var service = Service<PeriodCloseService>();

        var first = await service.PostOpeningAsync(new DateOnly(2026, 12, 25), new[]
        {
            new OpeningBalanceLine("stock", "أول", 200m, 0m, null, firstItem.Id, _silkId, 8m),
            new OpeningBalanceLine("cash", "خزينة", 0m, 200m, null)
        });
        first.IsSuccess.Should().BeTrue();

        var second = await service.PostOpeningAsync(new DateOnly(2026, 12, 25), new[]
        {
            new OpeningBalanceLine("stock", "تاني", 100m, 0m, null, secondItem.Id, _subId, 5m),
            new OpeningBalanceLine("cash", "خزينة", 0m, 100m, null)
        });

        second.IsFailure.Should().BeTrue();
        second.Error.Code.Should().Be("opening.alreadyPosted");
        second.Error.Message.Should().Contain("مرة واحدة");

        (await Db.StockBalances.CountAsync(b => b.ItemId == secondItem.Id)).Should().Be(0);
        (await Db.JournalEntries.CountAsync(e => e.JournalType == "opening")).Should().Be(1);
        (await service.PostedOpeningEntryAsync()).Should().NotBeNull();
    }

    [Fact]
    public async Task An_old_opening_entry_recorded_as_manual_still_blocks_a_second_opening()
    {
        // قاعدة قديمة: قيد افتتاحي اتسجل بنوع manual ومرجعه OpeningBalance.
        Db.JournalEntries.Add(new JournalEntry
        {
            EntryNumber = "JE-OLD-0001",
            JournalType = "manual",
            FiscalYear = 2026,
            EntryDate = new DateOnly(2025, 12, 31),
            ReferenceType = "OpeningBalance",
            IsPosted = true,
            Description = "أرصدة افتتاحية قديمة",
            CreatedAt = DateTime.UtcNow
        });
        await Db.SaveChangesAsync();

        var item = new Item { Sku = "OPEN-OLD", Name = "صنف افتتاحي جديد", BaseUnit = "متر" };
        Db.Items.Add(item);
        await Db.SaveChangesAsync();

        var service = Service<PeriodCloseService>();
        (await service.PostedOpeningEntryAsync()).Should().Be("JE-OLD-0001");

        var result = await service.PostOpeningAsync(new DateOnly(2026, 12, 25), new[]
        {
            new OpeningBalanceLine("stock", "جديد", 100m, 0m, null, item.Id, _silkId, 4m),
            new OpeningBalanceLine("cash", "خزينة", 0m, 100m, null)
        });

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("opening.alreadyPosted");
        (await Db.StockBalances.CountAsync(b => b.ItemId == item.Id)).Should().Be(0);
    }
}
