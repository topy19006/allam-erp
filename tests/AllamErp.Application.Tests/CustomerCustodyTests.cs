using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Services;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// أمانة قماش العملاء: الاستلام والصرف والتسليم، كشف الحساب، الجرد المستقل،
/// شجرة المخازن (مجموع الفروع = المركزي)، والتحذير لما رصيد العميل ميكفيش الأمر.
/// </summary>
public sealed class CustomerCustodyTests : IDisposable
{
    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), $"allam-custody-{Guid.NewGuid():N}.db");
    private readonly AppDbContext _db;
    private readonly TestClock _clock = new();
    private readonly FakeAudit _audit = new();
    private readonly FakeUser _user = new(1,
        (Modules.Stock, new ModulePermission(true, true, true, true, true)));
    private readonly CustomerCustodyService _service;
    private readonly InventoryQueryService _inventory;

    private readonly int _customerId;
    private readonly int _secondCustomerId;
    private readonly int _centralId;
    private readonly int _sewingId;
    private readonly int _subId;

    public CustomerCustodyTests()
    {
        _db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite($"Data Source={_databasePath}")
            .Options);
        _db.Database.EnsureCreated();

        _service = new CustomerCustodyService(_db, new DocumentSequenceService(_db), _audit, _user, _clock);
        _inventory = new InventoryQueryService(_db, _clock);

        var first = new Customer { Code = "C0001", Name = "مصنع النور", Balance = 0m };
        var second = new Customer { Code = "C0002", Name = "براند الهدى", Balance = 0m };
        _db.Customers.AddRange(first, second);
        _db.SaveChanges();
        _customerId = first.Id;
        _secondCustomerId = second.Id;

        var central = new Warehouse { Code = "WH-C", NameAr = "المخزن المركزي", Kind = "raw" };
        var sewing = new Warehouse { Code = "WH-SEW", NameAr = "مخزن الخياطة", Kind = WarehouseKinds.Garment };
        var sub = new Warehouse { Code = "WH-SUB", NameAr = "مخزن السبليميشن", Kind = WarehouseKinds.Sub };
        var custody = new Warehouse { Code = "CUSTODY", NameAr = "أمانة عملاء", Kind = WarehouseKinds.Custody };
        _db.Warehouses.AddRange(central, sewing, sub, custody);
        _db.SaveChanges();
        _centralId = central.Id;
        _sewingId = sewing.Id;
        _subId = sub.Id;
        sewing.ParentWarehouseId = central.Id;
        sub.ParentWarehouseId = central.Id;
        _db.SaveChanges();
    }

    public void Dispose()
    {
        _db.Dispose();
        try
        {
            File.Delete(_databasePath);
        }
        catch (IOException)
        {
            // ملف مقفول: التنظيف مش جزء من الاختبار
        }
    }

    private sealed class TestClock : IClock
    {
        public DateTime UtcNow { get; set; } = new(2026, 12, 25, 6, 0, 0, DateTimeKind.Utc);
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

    private sealed class FakeUser : ICurrentUser
    {
        private readonly Dictionary<string, ModulePermission> _permissions;

        public FakeUser(int? userId, params (string Module, ModulePermission Permission)[] permissions)
        {
            UserId = userId;
            _permissions = permissions.ToDictionary(p => p.Module, p => p.Permission);
        }

        public int? UserId { get; }
        public string? UserName => "tester";
        public string? FullName => "مستخدم اختبار";
        public string? RoleName => "اختبار";
        public bool CanViewCost => true;
        public void SignIn(SessionUser user) { }
        public void SignOut() { }

        public bool HasPermission(string moduleKey, PermissionAction action)
        {
            if (!_permissions.TryGetValue(moduleKey, out var permission)) return false;
            return action switch
            {
                PermissionAction.View => permission.CanView,
                PermissionAction.Create => permission.CanCreate,
                PermissionAction.Edit => permission.CanEdit,
                PermissionAction.Delete => permission.CanDelete,
                PermissionAction.Export => permission.CanExport,
                _ => false
            };
        }
    }

    private Task<Result<CustomerCustody>> ReceiveAsync(decimal metres, decimal width = 160m, int rolls = 4,
        int? orderId = null, int? customerId = null) =>
        _service.ReceiveAsync(new ReceiveCustodyRequest(customerId ?? _customerId, "جيرسيه أبيض ١٨٠ جرام", width,
            rolls, metres, new DateOnly(2026, 12, 20), _subId, orderId, null));

    private async Task<int> SeedSewingOrderAsync(decimal fabricMetres, string unit = "م", int? customerId = null)
    {
        var order = new ProductionOrder
        {
            OrderNumber = "PRD-2026-0001",
            CustomerId = customerId ?? _customerId,
            Department = "sewing",
            Status = "new",
            OrderDate = new DateOnly(2026, 12, 18),
            DueDate = new DateOnly(2026, 12, 30),
            Qty = 300
        };
        _db.ProductionOrders.Add(order);
        await _db.SaveChangesAsync();
        _db.OrderComponents.Add(new OrderComponent
        {
            ProductionOrderId = order.Id,
            Kind = "fabric",
            Description = "قماش العميل",
            Qty = fabricMetres,
            Unit = unit
        });
        await _db.SaveChangesAsync();
        return order.Id;
    }

    [Fact]
    public async Task Receive_creates_custody_with_balance_equal_to_metres_and_a_receipt_voucher()
    {
        var result = await ReceiveAsync(500m);

        result.IsSuccess.Should().BeTrue();
        var custody = result.Value;
        custody.MetresIn.Should().Be(500m);
        custody.MetresOut.Should().Be(0m);
        custody.Balance.Should().Be(500m);
        custody.RollWidthCm.Should().Be(160m);
        custody.RollCount.Should().Be(4);

        var voucher = await _db.CustomerCustodyVouchers.SingleAsync();
        voucher.Kind.Should().Be(CustodyVoucherKind.Receipt);
        voucher.Metres.Should().Be(500m);
        voucher.VoucherNumber.Should().StartWith("CFR-2026-");
        _audit.Actions.Should().Contain("custody.receive");
    }

    [Fact]
    public async Task Issue_reduces_the_balance_and_keeps_in_minus_out_equal_to_balance()
    {
        var custody = (await ReceiveAsync(500m)).Value;

        var issue = await _service.IssueAsync(new IssueCustodyRequest(custody.Id, 180m,
            new DateOnly(2026, 12, 22), null, "صرف لأمر الخياطة"));

        issue.IsSuccess.Should().BeTrue();
        var reloaded = await _db.CustomerCustodies.SingleAsync(c => c.Id == custody.Id);
        reloaded.MetresIn.Should().Be(500m);
        reloaded.MetresOut.Should().Be(180m);
        reloaded.Balance.Should().Be(320m);
        (reloaded.MetresIn - reloaded.MetresOut).Should().Be(reloaded.Balance);
    }

    [Fact]
    public async Task Issue_above_the_balance_is_refused_with_the_shortfall_in_the_message()
    {
        var custody = (await ReceiveAsync(200m)).Value;

        var issue = await _service.IssueAsync(new IssueCustodyRequest(custody.Id, 260m,
            new DateOnly(2026, 12, 22), null, null));

        issue.IsFailure.Should().BeTrue();
        issue.Error.Message.Should().Contain("مش كافي");
        issue.Error.Message.Should().Contain("60");

        var reloaded = await _db.CustomerCustodies.SingleAsync(c => c.Id == custody.Id);
        reloaded.Balance.Should().Be(200m);
        (await _db.CustomerCustodyVouchers.CountAsync(v => v.Kind == CustodyVoucherKind.Issue)).Should().Be(0);
    }

    [Fact]
    public async Task Delivery_leaves_the_custody_and_shows_in_the_statement_as_out()
    {
        var custody = (await ReceiveAsync(400m)).Value;
        await _service.IssueAsync(new IssueCustodyRequest(custody.Id, 120m, new DateOnly(2026, 12, 22), null, null));

        var delivery = await _service.DeliverAsync(custody.Id, 280m, new DateOnly(2026, 12, 24), "تسليم الباقي");

        delivery.IsSuccess.Should().BeTrue();
        var reloaded = await _db.CustomerCustodies.SingleAsync(c => c.Id == custody.Id);
        reloaded.Balance.Should().Be(0m);

        var statement = await _service.StatementAsync(_customerId);
        statement.Should().HaveCount(3);
        statement.Last().Kind.Should().Be(CustodyVoucherKind.Delivery);
        statement.Last().RunningBalance.Should().Be(0m);
        statement.Sum(r => CustodyVoucherKind.Increases(r.Kind) ? r.Metres : -r.Metres).Should().Be(0m);
    }

    [Fact]
    public async Task Statement_running_balance_matches_the_custody_balance()
    {
        var first = (await ReceiveAsync(300m)).Value;
        var second = (await ReceiveAsync(150m)).Value;
        await _service.IssueAsync(new IssueCustodyRequest(first.Id, 90m, new DateOnly(2026, 12, 21), null, null));
        await _service.IssueAsync(new IssueCustodyRequest(second.Id, 40m, new DateOnly(2026, 12, 23), null, null));

        var statement = await _service.StatementAsync(_customerId);
        var balances = await _db.CustomerCustodies.Select(c => c.Balance).ToListAsync();

        statement.Last().RunningBalance.Should().Be(balances.Sum());
        statement.Last().RunningBalance.Should().Be(320m);
    }

    [Fact]
    public async Task Count_shortage_is_attributed_to_the_customer_and_the_balance_follows_the_count()
    {
        var custody = (await ReceiveAsync(500m)).Value;
        await _service.IssueAsync(new IssueCustodyRequest(custody.Id, 100m, new DateOnly(2026, 12, 22), null, null));

        var session = await _service.StartCountAsync(null, new DateOnly(2026, 12, 25));
        session.IsSuccess.Should().BeTrue();
        session.Value.Lines.Single().SystemMetres.Should().Be(400m);

        var saved = await _service.SaveCountAsync(session.Value.Id, new[] { (custody.Id, 385m) });
        saved.IsSuccess.Should().BeTrue();
        saved.Value.Lines.Single().VarianceMetres.Should().Be(-15m);

        var approved = await _service.ApproveCountAsync(session.Value.Id);
        approved.IsSuccess.Should().BeTrue();

        var reloaded = await _db.CustomerCustodies.SingleAsync(c => c.Id == custody.Id);
        reloaded.Balance.Should().Be(385m);
        reloaded.MetresOut.Should().Be(115m);

        var deficit = await _db.CustomerCustodyVouchers.SingleAsync(v => v.Kind == CustodyVoucherKind.Deficit);
        deficit.Metres.Should().Be(15m);
        deficit.CustomerId.Should().Be(_customerId);
        deficit.CountSessionId.Should().Be(session.Value.Id);

        var statement = await _service.StatementAsync(_customerId);
        statement.Last().RunningBalance.Should().Be(385m);
    }

    [Fact]
    public async Task Count_surplus_increases_the_balance_and_the_second_approval_is_refused()
    {
        var custody = (await ReceiveAsync(200m)).Value;
        var session = (await _service.StartCountAsync(_customerId, new DateOnly(2026, 12, 25))).Value;
        await _service.SaveCountAsync(session.Id, new[] { (custody.Id, 212m) });

        var approved = await _service.ApproveCountAsync(session.Id);
        approved.IsSuccess.Should().BeTrue();
        (await _db.CustomerCustodies.SingleAsync(c => c.Id == custody.Id)).Balance.Should().Be(212m);

        var again = await _service.ApproveCountAsync(session.Id);
        again.IsFailure.Should().BeTrue();
    }

    [Fact]
    public async Task Table_status_follows_the_running_order_requirement()
    {
        var orderId = await SeedSewingOrderAsync(500m);
        var custody = (await ReceiveAsync(300m, orderId: orderId)).Value;

        var row = (await _service.TableAsync()).Single();
        row.Status.Should().Be("منخفض");
        row.StatusKind.Should().Be("low");
        row.RequiredMetres.Should().Be(500m);
        row.OrderNumber.Should().Be("PRD-2026-0001");

        await _service.IssueAsync(new IssueCustodyRequest(custody.Id, 300m, new DateOnly(2026, 12, 22), orderId, null));
        var afterIssue = (await _service.TableAsync()).Single();
        afterIssue.Status.Should().Be("مش كافي");
        afterIssue.Balance.Should().Be(0m);
    }

    [Fact]
    public async Task Table_status_is_ok_when_the_balance_covers_the_order()
    {
        var orderId = await SeedSewingOrderAsync(300m);
        await ReceiveAsync(320m, orderId: orderId);

        var row = (await _service.TableAsync()).Single();
        row.Status.Should().Be("كافي");
        row.StatusKind.Should().Be("ok");
    }

    [Fact]
    public async Task Component_in_pieces_does_not_count_as_metres_for_the_requirement()
    {
        var orderId = await SeedSewingOrderAsync(500m, unit: "قطعة");
        await ReceiveAsync(300m, orderId: orderId);

        var row = (await _service.TableAsync()).Single();
        row.RequiredMetres.Should().Be(0m);
        row.Status.Should().Be("كافي");
    }

    [Fact]
    public async Task Shortages_warns_only_when_the_running_order_needs_more_than_the_balance()
    {
        var orderId = await SeedSewingOrderAsync(500m);
        await ReceiveAsync(300m, orderId: orderId);

        var shortages = await _service.ShortagesAsync();
        var shortage = shortages.Single();
        shortage.OrderNumber.Should().Be("PRD-2026-0001");
        shortage.RequiredMetres.Should().Be(500m);
        shortage.Balance.Should().Be(300m);
        shortage.Shortfall.Should().Be(200m);
        shortage.CustomerName.Should().Be("مصنع النور");

        await ReceiveAsync(250m, orderId: orderId);
        (await _service.ShortagesAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task Totals_add_up_the_same_rows_the_user_sees()
    {
        var first = (await ReceiveAsync(300m, rolls: 3)).Value;
        await ReceiveAsync(120m, rolls: 1, customerId: _secondCustomerId);
        await _service.IssueAsync(new IssueCustodyRequest(first.Id, 70m, new DateOnly(2026, 12, 22), null, null));

        var totals = await _service.TotalsAsync();

        totals.Records.Should().Be(2);
        totals.Customers.Should().Be(2);
        totals.Rolls.Should().Be(4);
        totals.MetresIn.Should().Be(420m);
        totals.MetresOut.Should().Be(70m);
        totals.Balance.Should().Be(350m);
    }

    [Fact]
    public async Task Tree_puts_the_central_on_top_and_the_branches_under_it_with_equal_totals()
    {
        await SeedStockAsync(_sewingId, qty: 10m, cost: 5m);
        await SeedStockAsync(_subId, qty: 4m, cost: 25m);

        var tree = await _inventory.WarehouseTreeAsync();

        tree.Rows[0].Name.Should().Be("المخزن المركزي");
        tree.Rows[0].Depth.Should().Be(0);
        tree.BranchItemCount.Should().Be(2);
        tree.BranchValue.Should().Be(150m);
        tree.CentralItemCount.Should().Be(2);
        tree.CentralValue.Should().Be(150m);
        tree.Balanced.Should().BeTrue();
        tree.Rows.Should().Contain(r => r.WarehouseId == _sewingId && r.Depth == 1);
        tree.Rows.Should().Contain(r => r.WarehouseId == _subId && r.Depth == 1);
    }

    [Fact]
    public async Task Tree_shows_the_custody_line_under_sublimation_and_keeps_it_out_of_the_value()
    {
        await SeedStockAsync(_subId, qty: 4m, cost: 25m);
        await ReceiveAsync(1750m);

        var tree = await _inventory.WarehouseTreeAsync();

        tree.CustodyMetres.Should().Be(1750m);
        tree.CentralValue.Should().Be(100m);

        var custodyLine = tree.Rows.Single(r => r.IsCustodyLine);
        custodyLine.Depth.Should().Be(2);
        custodyLine.Value.Should().Be(0m);
        custodyLine.Note.Should().Contain("1,750");
        custodyLine.Note.Should().Contain("جرد منفصل · مش في القيمة");

        var subIndex = tree.Rows.ToList().FindIndex(r => r.WarehouseId == _subId);
        var custodyIndex = tree.Rows.ToList().FindIndex(r => r.IsCustodyLine);
        custodyIndex.Should().Be(subIndex + 1);
    }

    [Fact]
    public async Task Tree_shows_the_central_own_stock_in_its_own_line_so_the_sum_still_matches()
    {
        await SeedStockAsync(_centralId, qty: 7m, cost: 10m);
        await SeedStockAsync(_sewingId, qty: 10m, cost: 5m);

        var tree = await _inventory.WarehouseTreeAsync();

        tree.CentralItemCount.Should().Be(2);
        tree.CentralValue.Should().Be(120m);
        tree.BranchValue.Should().Be(50m);
        tree.CentralOwnValue.Should().Be(70m);
        tree.Balanced.Should().BeFalse();
        tree.GapValue.Should().Be(70m);

        // رصيد المركزي نفسه بقى سطر بمعرّف المخزن، مش سطر مركّب باسم ثابت في الكود.
        var own = tree.Rows.Single(r => r.WarehouseId == _centralId && r.Depth == 1);
        own.Value.Should().Be(70m);
        own.Code.Should().Be("WH-C");
        own.Role.Should().Be(WarehouseTreeRoles.Unclassified);
        (tree.BranchValue + tree.CentralOwnValue).Should().Be(tree.CentralValue);
    }

    /// <summary>
    /// التام والهالك مخازن تابعة للمركزي: رصيدهم بيتجمع جوه سطر المركزي، ومش بيتعاملوا
    /// كـ«غير مصنفة»، فمفيش سطر تحذير ومفيش ملاحظة ضبط على الشاشة.
    /// </summary>
    [Fact]
    public async Task Finished_and_scrap_count_inside_the_central_row_and_are_not_unclassified()
    {
        var central = await _db.Warehouses.SingleAsync(w => w.Id == _centralId);
        central.Kind = WarehouseKinds.Central;

        var finished = new Warehouse
        {
            Code = "WH-FIN", NameAr = "مخزن التام", Kind = WarehouseKinds.Finished, ParentWarehouseId = _centralId
        };
        var scrap = new Warehouse
        {
            Code = "WH-SCR", NameAr = "مخزن الهالك", Kind = WarehouseKinds.Scrap, ParentWarehouseId = _centralId
        };
        _db.Warehouses.AddRange(finished, scrap);
        await _db.SaveChangesAsync();

        await SeedStockAsync(_sewingId, qty: 10m, cost: 5m);
        await SeedStockAsync(finished.Id, qty: 2m, cost: 40m);
        await SeedStockAsync(scrap.Id, qty: 1m, cost: 3m);

        var tree = await _inventory.WarehouseTreeAsync();

        tree.Rows[0].Note.Should().BeNull();
        tree.Rows.Should().NotContain(r => r.Code == "UNCLASSIFIED");
        tree.BranchValue.Should().Be(50m);
        tree.CentralOwnValue.Should().Be(83m);
        tree.CentralValue.Should().Be(133m);
        (tree.BranchValue + tree.CentralOwnValue).Should().Be(tree.CentralValue);
        // التام والهالك كل واحد بسطر وبمعرّفه — قبل كده كانوا مدموجين في سطر واحد.
        tree.Rows.Single(r => r.WarehouseId == finished.Id).Value.Should().Be(80m);
        tree.Rows.Single(r => r.WarehouseId == scrap.Id).Value.Should().Be(3m);
        tree.Rows.Count(r => r.Depth == 1 && r.Role == WarehouseTreeRoles.CentralOwned).Should().Be(2);
    }

    private async Task SeedStockAsync(int warehouseId, decimal qty, decimal cost)
    {
        var item = new Item
        {
            Sku = $"SKU-{Guid.NewGuid():N}"[..12],
            Name = "صنف اختبار",
            AvgCost = cost,
            BaseUnit = "قطعة",
            IsActive = true,
            CreatedAt = _clock.UtcNow
        };
        _db.Items.Add(item);
        await _db.SaveChangesAsync();
        _db.StockBalances.Add(new StockBalance
        {
            ItemId = item.Id, WarehouseId = warehouseId, Qty = qty, UpdatedAt = _clock.UtcNow
        });
        await _db.SaveChangesAsync();
    }
}
