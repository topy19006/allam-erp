using System.Reflection;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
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
/// دورة الشراء كاملة بالأرقام: أمر شراء → استلام → فاتورة مورد → سداد جزئي → مرتجع → رصيد المورد.
/// البذرة: ١٠٠ وحدة × ٥٠ = ٥,٠٠٠ · سداد ٣,٠٠٠ · مرتجع ١٠ وحدات.
/// </summary>
public sealed class PurchaseCycleBaselineTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-purchase-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    private const int Qty = 100;
    private const decimal UnitPrice = 50m;
    private const decimal Paid = 3_000m;
    private const int ReturnedQty = 10;

    private const decimal OrderedValue = Qty * UnitPrice;                 // 5,000
    private const decimal ReturnedValue = ReturnedQty * UnitPrice;        // 500
    private const decimal SupplierBalance = OrderedValue - Paid - ReturnedValue; // 1,500
    private const decimal ClosingStockQty = Qty - ReturnedQty;            // 90
    private const decimal ClosingStockValue = ClosingStockQty * UnitPrice; // 4,500

    public PurchaseCycleBaselineTests(ITestOutputHelper output)
    {
        _output = output;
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
            FullName = "محمد علام",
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
            // ملف مؤقت
        }
    }

    private T Service<T>() where T : notnull => _scope.ServiceProvider.GetRequiredService<T>();
    private AppDbContext Db => Service<AppDbContext>();
    private DateOnly Today => Service<IClock>().Today;

    [Fact]
    public async Task Purchase_cycle_matches_the_hand_written_numbers()
    {
        await Db.Database.EnsureCreatedAsync();
        await Service<DbSeeder>().SeedAsync();
        var today = Today;

        var supplier = new Supplier { Code = "S-PUR", Name = "مورد دورة شراء", PaymentTermsDays = 30, CreatedAt = DateTime.UtcNow };
        Db.Suppliers.Add(supplier);
        var item = new Item { Sku = "PUR-1", Name = "قماش قطن", AvgCost = 0m, SalePrice = 90m };
        Db.Items.Add(item);
        await Db.SaveChangesAsync();

        var warehouseId = await Db.Warehouses.OrderBy(w => w.Id).Select(w => w.Id).FirstAsync();
        var cashBoxId = await Db.CashBoxes.OrderBy(c => c.Id).Select(c => c.Id).FirstAsync();
        var cashBoxBefore = await Db.CashBoxes.Where(c => c.Id == cashBoxId).Select(c => c.Balance).FirstAsync();
        var inventory = Service<InventoryService>();

        // ===== ١) أمر شراء ١٠٠ × ٥٠ = ٥,٠٠٠ =====
        var po = await inventory.CreatePurchaseOrderAsync(supplier.Id, today.AddDays(-20), today.AddDays(-10), null,
            null, "open", new[] { (item.Id, (decimal)Qty, UnitPrice, 0m) });
        po.IsSuccess.Should().BeTrue(po.IsFailure ? po.Error.Message : string.Empty);
        po.Value.Total.Should().Be(OrderedValue);
        var poLineId = await Db.PurchaseOrderLines.Where(l => l.PoId == po.Value.Id)
            .Select(l => l.Id).FirstAsync();

        // ===== ٢) استلام الكمية كاملة =====
        var receipt = await inventory.ReceiveAgainstPoAsync(po.Value.Id, warehouseId, today.AddDays(-12), 0m,
            new[] { new PoReceiptLineRequest(poLineId, Qty, Qty, 0m, UnitPrice) });
        receipt.IsSuccess.Should().BeTrue(receipt.IsFailure ? receipt.Error.Message : string.Empty);

        (await StockAsync(item.Id, warehouseId)).Should().Be(Qty, "المخزون زاد ١٠٠");
        var avgCost = (await Db.Items.AsNoTracking().FirstAsync(i => i.Id == item.Id)).AvgCost;
        avgCost.Should().Be(UnitPrice, "تكلفة الوحدة = سعر الشراء ٥٠");

        // ===== ٣) فاتورة المورد =====
        var bill = await inventory.CreateSupplierInvoiceAsync(supplier.Id, po.Value.Id, "BILL-PUR-1",
            today.AddDays(-10), today.AddDays(20), OrderedValue);
        bill.IsSuccess.Should().BeTrue(bill.IsFailure ? bill.Error.Message : string.Empty);
        bill.Value.Bill.Total.Should().Be(OrderedValue);
        bill.Value.PriceVariance.Should().Be(0m, "سعر الفاتورة = سعر الأمر");

        var supplierAfterBill = (await Db.Suppliers.AsNoTracking().FirstAsync(s => s.Id == supplier.Id)).Balance;
        supplierAfterBill.Should().Be(OrderedValue, "رصيد المورد = قيمة الفاتورة");

        // ===== ٤) سداد جزئي ٣,٠٠٠ =====
        var payment = await Service<VoucherService>()
            .CreatePaymentAsync(supplier.Id, cashBoxId, Paid, today.AddDays(-5), "دفعة على الحساب");
        payment.IsSuccess.Should().BeTrue(payment.IsFailure ? payment.Error.Message : string.Empty);

        var supplierAfterPay = (await Db.Suppliers.AsNoTracking().FirstAsync(s => s.Id == supplier.Id)).Balance;
        supplierAfterPay.Should().Be(OrderedValue - Paid, "٥,٠٠٠ − ٣,٠٠٠ = ٢,٠٠٠");
        var cashBoxAfterPay = (await Db.CashBoxes.AsNoTracking().FirstAsync(c => c.Id == cashBoxId)).Balance;
        cashBoxAfterPay.Should().Be(cashBoxBefore - Paid, "الخزنة دفعت ٣,٠٠٠");

        // ===== ٥) مرتجع ١٠ وحدات × ٥٠ = ٥٠٠ =====
        var supplierReturn = await inventory.CreateSupplierReturnAsync(supplier.Id, warehouseId, receipt.Value.Id,
            today.AddDays(-3), new[] { (item.Id, (decimal)ReturnedQty, UnitPrice, (string?)"عيب مصنع") });
        supplierReturn.IsSuccess.Should().BeTrue(supplierReturn.IsFailure ? supplierReturn.Error.Message : string.Empty);

        (await StockAsync(item.Id, warehouseId)).Should().Be(ClosingStockQty, "١٠٠ − ١٠ مرتجع = ٩٠");
        var stockValue = await Db.StockBalances.AsNoTracking()
            .Where(b => b.ItemId == item.Id && b.WarehouseId == warehouseId)
            .Select(b => b.Qty).FirstAsync() * UnitPrice;
        stockValue.Should().Be(ClosingStockValue, "قيمة المخزون = ٩٠ × ٥٠");

        var supplierFinal = (await Db.Suppliers.AsNoTracking().FirstAsync(s => s.Id == supplier.Id)).Balance;
        supplierFinal.Should().Be(SupplierBalance, "٥,٠٠٠ − ٣,٠٠٠ − ٥٠٠ = ١,٥٠٠");

        // ===== ٦) كشف حساب المورد والمخزون =====
        var statement = await Service<PurchasesQueryService>().SupplierStatementAsync(supplier.Id);
        statement.Rows.Should().Contain(r => r.Type == "فاتورة مورد");
        statement.Rows.Should().Contain(r => r.Type == "سداد");
        statement.Rows.Should().Contain(r => r.Type == "مرتجع", "مرتجع المورد لازم يظهر في كشفه");
        statement.Rows[^1].Balance.Should().Be(SupplierBalance,
            "٥,٠٠٠ فاتورة − ٣,٠٠٠ سداد − ٥٠٠ مرتجع = ١,٥٠٠ = رصيد المورد نفسه");
        statement.Balance.Should().Be(SupplierBalance, "رصيد ترويسة الكشف = رصيد المورد");

        var balance = await Db.StockBalances.AsNoTracking()
            .FirstAsync(b => b.ItemId == item.Id && b.WarehouseId == warehouseId);
        balance.Qty.Should().Be(ClosingStockQty);

        _output.WriteLine($"الشراء: أمر {OrderedValue} → استلام {Qty} (تكلفة الوحدة {avgCost}) → فاتورة " +
                          $"{bill.Value.Bill.Total} → سداد {Paid} → مرتجع {ReturnedValue} → " +
                          $"مخزون {ClosingStockQty} وحدة بقيمة {stockValue} · رصيد المورد {supplierFinal} · " +
                          $"الخزنة {cashBoxBefore} → {cashBoxAfterPay}");
    }

    private async Task<decimal> StockAsync(int itemId, int warehouseId) =>
        await Db.StockBalances.AsNoTracking()
            .Where(b => b.ItemId == itemId && b.WarehouseId == warehouseId)
            .Select(b => b.Qty).FirstOrDefaultAsync();
}
