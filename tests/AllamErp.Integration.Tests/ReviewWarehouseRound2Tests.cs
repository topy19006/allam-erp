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
/// مراجعة الجولة الثانية للمخازن على قاعدة SQLite حقيقية جديدة:
/// الجرد الفعلي، التحويل بين المخازن، عهدة الورش، أمانة القماش، وحركات المخزون.
/// كل اختبار بيثبت السلوك الصح المتوقع، والفشل معناه عيب مسجّل.
/// </summary>
public sealed class ReviewWarehouseRound2Tests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-erp-r2-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;
    private readonly int _fromId;
    private readonly int _toId;
    private readonly int _emptyId;
    private readonly int _itemId;

    public ReviewWarehouseRound2Tests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={_path}");
        _provider = services.BuildServiceProvider();
        _scope = _provider.CreateScope();

        SignIn(all: true);

        Db.Database.EnsureCreated();
        Service<DbSeeder>().SeedAsync().GetAwaiter().GetResult();

        var from = new Warehouse { Code = "R2-A", NameAr = "مخزن أ", Kind = WarehouseKinds.Garment };
        var to = new Warehouse { Code = "R2-B", NameAr = "مخزن ب", Kind = WarehouseKinds.Printing };
        var empty = new Warehouse { Code = "R2-EMPTY", NameAr = "مخزن فاضي", Kind = WarehouseKinds.Sub };
        Db.Warehouses.AddRange(from, to, empty);

        var item = new Item { Sku = "R2-ITEM", Name = "خامة اختبار", AvgCost = 10m, BaseUnit = "متر" };
        Db.Items.Add(item);
        Db.SaveChanges();

        _fromId = from.Id;
        _toId = to.Id;
        _emptyId = empty.Id;
        _itemId = item.Id;

        Db.StockBalances.Add(new StockBalance { ItemId = _itemId, WarehouseId = _fromId, Qty = 100m, UpdatedAt = DateTime.UtcNow });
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

    private void SignIn(bool all, bool create = true, bool edit = true)
    {
        var user = _scope.ServiceProvider.GetRequiredService<ICurrentUser>();
        var modules = typeof(Modules).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.FieldType == typeof(string))
            .Select(f => (string)f.GetValue(null)!)
            .ToList();
        var permissions = modules.ToDictionary(m => m, _ => new ModulePermission(
            CanView: true, CanCreate: create, CanEdit: edit, CanDelete: all));
        user.SignIn(new SessionUser
        {
            UserId = 1, UserName = "admin", RoleName = "مدير النظام", CanViewCost = true, Permissions = permissions
        });
    }

    private async Task<decimal> BalanceAsync(int warehouseId)
    {
        var balance = await Db.StockBalances.AsNoTracking()
            .FirstOrDefaultAsync(b => b.ItemId == _itemId && b.WarehouseId == warehouseId);
        return balance?.Qty ?? 0m;
    }

    // ============ ١ — الجرد الفعلي ============

    [Fact]
    public async Task Count_with_the_same_item_twice_is_refused()
    {
        var inventory = Service<InventoryService>();
        var created = await inventory.CreateCountAsync(_fromId, DateOnly.FromDateTime(DateTime.Today), false,
            new[] { (_itemId, 90m, (string?)null), (_itemId, 95m, (string?)null) });

        created.IsFailure.Should().BeTrue("سطرين لنفس الصنف في جرد واحد لازم يترفضوا — الاعتماد كان بيخصم الفرق مرتين");
    }

    [Fact]
    public async Task Approving_a_count_needs_edit_permission()
    {
        var inventory = Service<InventoryService>();
        var created = await inventory.CreateCountAsync(_fromId, DateOnly.FromDateTime(DateTime.Today), false,
            new[] { (_itemId, 90m, (string?)null) });
        created.IsSuccess.Should().BeTrue();

        SignIn(all: false, create: true, edit: false);
        var approved = await inventory.ApproveCountAsync(created.Value.Id);
        SignIn(all: true);

        approved.IsFailure.Should().BeTrue("اعتماد الجرد بيغيّر أرصدة المخزن — لازم صلاحية تعديل مخزون");
        (await BalanceAsync(_fromId)).Should().Be(100m);
    }

    [Fact]
    public async Task Approving_a_count_moves_the_balance_by_the_variance_once()
    {
        var inventory = Service<InventoryService>();
        var created = await inventory.CreateCountAsync(_fromId, DateOnly.FromDateTime(DateTime.Today), false,
            new[] { (_itemId, 88m, (string?)null) });
        created.IsSuccess.Should().BeTrue();

        var approved = await inventory.ApproveCountAsync(created.Value.Id);
        approved.IsSuccess.Should().BeTrue(approved.IsFailure ? approved.Error.Message : "");
        (await BalanceAsync(_fromId)).Should().Be(88m);

        var again = await inventory.ApproveCountAsync(created.Value.Id);
        again.IsFailure.Should().BeTrue("الجرد المعتمد مايتعمدش تاني");
        (await BalanceAsync(_fromId)).Should().Be(88m);
    }

    [Fact]
    public async Task A_failed_approval_does_not_leave_the_warehouse_locked_forever()
    {
        // جرد أعمى بيقفل المخزن. لو الاعتماد فشل، لازم يبقى فيه طريق لفتح القفل،
        // وإلا الاستلام والصرف يفضلوا واقفين على المخزن ده.
        var inventory = Service<InventoryService>();
        var created = await inventory.CreateBlindCountAsync(_fromId, DateOnly.FromDateTime(DateTime.Today),
            new[] { (_itemId, 70m, (string?)null) });
        created.IsSuccess.Should().BeTrue();

        (await inventory.IsWarehouseLockedAsync(_fromId)).Should().BeTrue("الجرد الأعمى بيقفل المخزن");

        var unlocked = await inventory.UnlockWarehouseAsync(created.Value.Id, "اختبار");
        unlocked.IsSuccess.Should().BeTrue();
        (await inventory.IsWarehouseLockedAsync(_fromId)).Should().BeFalse("فتح القفل لازم يشتغل");
    }

    [Fact]
    public async Task Count_sheet_covers_items_that_have_no_balance_row_yet()
    {
        var inventory = Service<InventoryService>();
        var sheet = await inventory.BuildCountSheetAsync(_emptyId, false);
        sheet.Should().NotBeEmpty("مخزن مفيهوش أرصدة لازم يتجرد برضه — الورقة الفاضية مش جرد");
        sheet.Should().Contain(r => r.ItemId == _itemId && r.OnHandQty == 0m);
    }

    // ============ ٢ — التحويل بين المخازن ============

    [Fact]
    public async Task An_approved_transfer_cannot_be_sent_again()
    {
        var inventory = Service<InventoryService>();
        var created = await inventory.CreateTransferAsync(_fromId, _toId, DateOnly.FromDateTime(DateTime.Today),
            new[] { (_itemId, 30m) });
        created.IsSuccess.Should().BeTrue();

        var approved = await inventory.ApproveTransferAsync(created.Value.Id);
        approved.IsSuccess.Should().BeTrue(approved.IsFailure ? approved.Error.Message : "");

        var sent = await inventory.SendTransferAsync(created.Value.Id);
        sent.IsFailure.Should().BeTrue("التحويل المعتمد اتحرّك رصيده خلاص — إرساله تاني بينقص المخزن مرتين");

        (await BalanceAsync(_fromId)).Should().Be(70m);
        (await BalanceAsync(_toId)).Should().Be(30m);
    }

    [Fact]
    public async Task A_received_transfer_cannot_be_approved_again()
    {
        var inventory = Service<InventoryService>();
        var created = await inventory.CreateTransferAsync(_fromId, _toId, DateOnly.FromDateTime(DateTime.Today),
            new[] { (_itemId, 25m) });
        created.IsSuccess.Should().BeTrue();

        (await inventory.SendTransferAsync(created.Value.Id)).IsSuccess.Should().BeTrue();
        (await inventory.ReceiveTransferAsync(created.Value.Id)).IsSuccess.Should().BeTrue();
        (await BalanceAsync(_fromId)).Should().Be(75m);
        (await BalanceAsync(_toId)).Should().Be(25m);

        var approved = await inventory.ApproveTransferAsync(created.Value.Id);
        approved.IsFailure.Should().BeTrue("تحويل مستلم اتحرّك مرتين — اعتماده كمان مرة بيحرّك الرصيد تالت");

        (await BalanceAsync(_fromId)).Should().Be(75m);
        (await BalanceAsync(_toId)).Should().Be(25m);
    }

    [Fact]
    public async Task A_transfer_out_of_a_locked_warehouse_is_refused()
    {
        var inventory = Service<InventoryService>();
        var count = await inventory.CreateBlindCountAsync(_fromId, DateOnly.FromDateTime(DateTime.Today),
            new[] { (_itemId, 100m, (string?)null) });
        count.IsSuccess.Should().BeTrue();

        var created = await inventory.CreateTransferAsync(_fromId, _toId, DateOnly.FromDateTime(DateTime.Today),
            new[] { (_itemId, 10m) });
        created.IsSuccess.Should().BeTrue();
        var approved = await inventory.ApproveTransferAsync(created.Value.Id);

        approved.IsFailure.Should().BeTrue("المخزن مقفول لجرد — التحويل بيحرّك الرصيد في وسط الجرد");
        (await BalanceAsync(_fromId)).Should().Be(100m);
    }

    [Fact]
    public async Task A_failed_transfer_approval_leaves_no_pending_balance_change()
    {
        var inventory = Service<InventoryService>();
        var created = await inventory.CreateTransferAsync(_fromId, _toId, DateOnly.FromDateTime(DateTime.Today),
            new[] { (_itemId, 500m) });
        created.IsSuccess.Should().BeTrue();

        var approved = await inventory.ApproveTransferAsync(created.Value.Id);
        approved.IsFailure.Should().BeTrue("الرصيد مش كافي");

        // أي حفظ بعد الفشل مايصرفش الرصيد — التعديل لازم يكون اتشال من الـChangeTracker.
        await Db.SaveChangesAsync();
        (await BalanceAsync(_fromId)).Should().Be(100m);
        (await BalanceAsync(_toId)).Should().Be(0m);
    }

    // ============ ٣ — العهدة وأمانة القماش ============

    [Fact]
    public async Task Workshop_custody_flow_keeps_the_item_card_equal_to_the_stock()
    {
        var inventory = Service<InventoryService>();
        var custody = await inventory.CreateCustodyAsync(_fromId, "ورشة الاختبار",
            DateOnly.FromDateTime(DateTime.Today), new[] { new CustodyLineRequest(_itemId, 100m) });
        custody.IsSuccess.Should().BeTrue(custody.IsFailure ? custody.Error.Message : "");

        var lineId = custody.Value.Lines.First().Id;
        (await inventory.ConsumeCustodyAsync(custody.Value.Id, new[] { (lineId, 40m) })).IsSuccess.Should().BeTrue();
        (await inventory.ReturnCustodyAsync(custody.Value.Id, new[] { (lineId, 20m) })).IsSuccess.Should().BeTrue();

        (await BalanceAsync(_fromId)).Should().Be(20m);

        var card = await Service<InventoryQueryService>().ItemCardAsync(_itemId);
        card.Should().NotBeNull();
        var cardBalance = card!.Movements.LastOrDefault()?.Balance ?? 0m;
        // الرصيد الافتتاحي (١٠٠) اتزرع في القاعدة من غير حركة افتتاحية،
        // فالكارت بيبدأ من صفر: المطلوب إن حركاته تتطابق مع التغيّر الفعلي في الرصيد.
        var dump = string.Join(" | ", card!.Movements.Select(m => $"{m.TypeLabel}:{m.InQty}/{m.OutQty}@{m.Balance}"));
        (100m + cardBalance).Should().Be(20m,
            $"كارت الصنف لازم يطابق الرصيد الفعلي — الاستهلاك مش بيصرف من المخزن تاني [{dump}]");
    }

    [Fact]
    public async Task Movements_totals_count_the_stock_that_actually_left_the_warehouse()
    {
        var inventory = Service<InventoryService>();
        var custody = await inventory.CreateCustodyAsync(_fromId, "ورشة الاختبار",
            DateOnly.FromDateTime(DateTime.Today), new[] { new CustodyLineRequest(_itemId, 100m) });
        custody.IsSuccess.Should().BeTrue();
        var lineId = custody.Value.Lines.First().Id;
        (await inventory.ConsumeCustodyAsync(custody.Value.Id, new[] { (lineId, 40m) })).IsSuccess.Should().BeTrue();

        var today = DateOnly.FromDateTime(DateTime.Today);
        var page = await Service<InventoryQueryService>().MovementsAsync(
            new MovementFilter(_fromId, today, today, null, 500));

        page.Totals.OutQty.Should().Be(100m,
            "الخارج من المخزن ١٠٠ متر مرة واحدة وقت العهدة — استهلاك الورشة مش خارج تاني");
        (page.Totals.InQty - page.Totals.OutQty).Should().Be(-100m);
    }

    [Fact]
    public async Task Customer_fabric_custody_numbers_reconcile_end_to_end()
    {
        var service = Service<CustomerCustodyService>();
        var customer = new Customer { Code = "R2-C", Name = "عميل أمانة" };
        Db.Customers.Add(customer);
        await Db.SaveChangesAsync();

        var received = await service.ReceiveAsync(new ReceiveCustodyRequest(customer.Id, "قطن أبيض", 140m, 3, 100m,
            DateOnly.FromDateTime(DateTime.Today), _fromId, null, null));
        received.IsSuccess.Should().BeTrue(received.IsFailure ? received.Error.Message : "");

        var custodyId = received.Value.Id;
        (await service.IssueAsync(new IssueCustodyRequest(custodyId, 30m, DateOnly.FromDateTime(DateTime.Today), null, null)))
            .IsSuccess.Should().BeTrue();
        (await service.DeliverAsync(custodyId, 20m, DateOnly.FromDateTime(DateTime.Today))).IsSuccess.Should().BeTrue();

        var table = await service.TableAsync(customerId: customer.Id);
        table.Should().ContainSingle();
        table[0].MetresIn.Should().Be(100m);
        table[0].MetresOut.Should().Be(50m);
        table[0].Balance.Should().Be(50m);

        // جرد الأمانة: المعدود 45 يعني عجز 5 منسوب للعميل.
        var session = await service.StartCountAsync(customer.Id, DateOnly.FromDateTime(DateTime.Today));
        session.IsSuccess.Should().BeTrue(session.IsFailure ? session.Error.Message : "");
        (await service.SaveCountAsync(session.Value.Id, new[] { (custodyId, 45m) })).IsSuccess.Should().BeTrue();
        (await service.ApproveCountAsync(session.Value.Id)).IsSuccess.Should().BeTrue();

        var after = await service.TableAsync(customerId: customer.Id);
        after[0].Balance.Should().Be(45m, "العجز بينزل على رصيد العميل");

        var statement = await service.StatementAsync(customer.Id);
        statement.Last().RunningBalance.Should().Be(45m, "كشف الحساب لازم يطابق الرصيد");
        statement.Sum(r => CustodyVoucherKind.Increases(r.Kind) ? r.Metres : -r.Metres).Should().Be(45m);
    }

    [Fact]
    public async Task Customer_fabric_issue_beyond_the_balance_is_refused()
    {
        var service = Service<CustomerCustodyService>();
        var customer = new Customer { Code = "R2-C2", Name = "عميل أمانة ٢" };
        Db.Customers.Add(customer);
        await Db.SaveChangesAsync();

        var received = await service.ReceiveAsync(new ReceiveCustodyRequest(customer.Id, "كتان", 150m, 1, 40m,
            DateOnly.FromDateTime(DateTime.Today), _fromId, null, null));
        received.IsSuccess.Should().BeTrue();

        var issue = await service.IssueAsync(new IssueCustodyRequest(received.Value.Id, 60m,
            DateOnly.FromDateTime(DateTime.Today), null, null));
        issue.IsFailure.Should().BeTrue("الرصيد ٤٠ والمطلوب ٦٠");

        var table = await service.TableAsync(customerId: customer.Id);
        table[0].Balance.Should().Be(40m);
    }

    // ============ ٦ — حركات المخزون ============

    [Fact]
    public async Task Movements_report_returns_every_movement_in_the_period_or_says_how_many_it_left_out()
    {
        // الطابع الزمني بيتحسب من بداية اليوم نفسه مش من الساعة الحالية: الفلتر بيوم واحد،
        // ولما التست بيشتغل بعد نص الليل UTC كانت معظم الحركات بتقع في اليوم اللي قبله
        // فبيرجع ٣٩ حركة بدل ٣٥٠ (فشل حقيقي في CI الساعة ١٢:٣٦ ص).
        var now = DateTime.Today.AddSeconds(1);
        for (var i = 0; i < 350; i++)
        {
            Db.StockMovements.Add(new StockMovement
            {
                ItemId = _itemId,
                WarehouseId = _fromId,
                MovementType = i % 2 == 0 ? "in" : "issue",
                Qty = i % 2 == 0 ? 1m : -1m,
                UnitCost = 10m,
                TotalCost = 10m,
                ReferenceType = "Review",
                CreatedAt = now.AddSeconds(i % 30)
            });
        }

        await Db.SaveChangesAsync();

        var today = DateOnly.FromDateTime(DateTime.Today);
        var page = await Service<InventoryQueryService>().MovementsAsync(
            new MovementFilter(_fromId, today, today, null));

        page.Totals.Count.Should().Be(350);
        page.Rows.Count.Should().Be(page.Totals.Count,
            "الشاشة بتقول ٣٥٠ حركة وبتعرض ٣٠٠ بس — مفيش ترحيل ولا تنبيه، والتصدير بيصدّر المعروض بس");
    }
}
