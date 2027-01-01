using System.Reflection;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// مرجع القيد: أي قيد بيتولد من مستند لازم يشاور على المستند بالرقم مش بالنوع بس.
/// المستندات اللي بتتحفظ بعد الترحيل كانت بتسجّل القيد بـ«نوع المستند» من غير رقمه،
/// فأي مطابقة أو تتبّع بالمرجع كان بيرجع فاضي والمحاسب مايلاقيش السند.
/// </summary>
public sealed class JournalReferenceTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-erp-ref-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public JournalReferenceTests()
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
        SqliteConnection.ClearAllPools();
        try
        {
            if (File.Exists(_path)) File.Delete(_path);
        }
        catch (IOException)
        {
        }
    }

    private T Service<T>() where T : notnull => _scope.ServiceProvider.GetRequiredService<T>();
    private AppDbContext Db => Service<AppDbContext>();
    private DateOnly Today => Service<IClock>().Today;

    private async Task SeedAsync()
    {
        await Db.Database.EnsureCreatedAsync();
        await Service<DbSeeder>().SeedAsync();
    }

    private async Task<int> CashBoxAsync(decimal balance)
    {
        var box = new CashBox
        {
            Code = $"B-{Guid.NewGuid():N}"[..10], Name = "خزينة اختبار", AccountCode = "1110", Balance = balance
        };
        Db.CashBoxes.Add(box);
        await Db.SaveChangesAsync();
        return box.Id;
    }

    private async Task<JournalEntry> EntryAsync(int entryId) =>
        await Db.JournalEntries.AsNoTracking().SingleAsync(e => e.Id == entryId);

    [Fact]
    public async Task Expense_entry_carries_the_expense_id()
    {
        await SeedAsync();

        var created = await Service<ExpenseService>().CreateAsync(new ExpenseRequest("كهرباء", "تشغيل",
            175.49m, "none", null, null, Today, null, null));
        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : string.Empty);

        var entry = await EntryAsync(created.Value.JournalEntryId!.Value);
        entry.ReferenceType.Should().Be(nameof(Expense));
        entry.ReferenceId.Should().Be(created.Value.Id, "قيد المصروف لازم يشاور على سنده");
    }

    [Fact]
    public async Task Stock_adjustment_entry_carries_the_adjustment_id()
    {
        await SeedAsync();
        var item = new Item { Sku = $"I-{Guid.NewGuid():N}"[..10], Name = "خامة اختبار", AvgCost = 10m };
        var warehouse = new Warehouse { Code = $"W-{Guid.NewGuid():N}"[..10], NameAr = "مخزن اختبار" };
        Db.Items.Add(item);
        Db.Warehouses.Add(warehouse);
        await Db.SaveChangesAsync();
        Db.StockBalances.Add(new StockBalance
        {
            ItemId = item.Id, WarehouseId = warehouse.Id, Qty = 20m, UpdatedAt = DateTime.UtcNow
        });
        await Db.SaveChangesAsync();

        var adjusted = await Service<InventoryService>()
            .AdjustAsync(warehouse.Id, item.Id, -3m, StockAdjustmentReason.Damage, "اختبار مرجع القيد");
        adjusted.IsSuccess.Should().BeTrue(adjusted.IsFailure ? adjusted.Error.Message : string.Empty);

        var entry = await EntryAsync(adjusted.Value.JournalEntryId!.Value);
        entry.ReferenceType.Should().Be(nameof(StockAdjustment));
        entry.ReferenceId.Should().Be(adjusted.Value.Id, "قيد التسوية لازم يشاور على التسوية");
    }

    [Fact]
    public async Task Cash_count_entry_carries_the_count_id()
    {
        await SeedAsync();
        var boxId = await CashBoxAsync(balance: 100m);

        var counted = await Service<CashCountService>().CountAsync(boxId, Today, 90m, "فرق جرد");
        counted.IsSuccess.Should().BeTrue(counted.IsFailure ? counted.Error.Message : string.Empty);
        counted.Value.Difference.Should().Be(-10m);

        var entry = await EntryAsync(counted.Value.JournalEntryId!.Value);
        entry.ReferenceType.Should().Be(nameof(CashCount));
        entry.ReferenceId.Should().Be(counted.Value.Id, "قيد فرق الجرد لازم يشاور على الجرد");
    }

    [Fact]
    public async Task Credit_note_entry_carries_the_note_id()
    {
        await SeedAsync();
        var customer = new Customer { Code = $"C-{Guid.NewGuid():N}"[..10], Name = "عميل اختبار" };
        Db.Customers.Add(customer);
        await Db.SaveChangesAsync();

        var sales = Service<SalesService>();
        var invoice = await sales.CreateInvoiceAsync(new InvoiceRequest(customer.Id, Today, Today.AddDays(30),
            new[] { new SalesLineRequest(1, null, "خدمة", 2m, 100m, 0m, 14m) }, DiscountKind.None, 0m, 0m, null));
        invoice.IsSuccess.Should().BeTrue(invoice.IsFailure ? invoice.Error.Message : string.Empty);

        var note = await sales.CreateCreditNoteAsync(invoice.Value.Id, 100m, Today, "خصم تجاري");
        note.IsSuccess.Should().BeTrue(note.IsFailure ? note.Error.Message : string.Empty);

        var entry = await EntryAsync(note.Value.JournalEntryId!.Value);
        entry.ReferenceType.Should().Be(nameof(CreditNote));
        entry.ReferenceId.Should().Be(note.Value.Id, "قيد الإشعار لازم يشاور على الإشعار");
    }

    [Fact]
    public async Task Receipt_voucher_entry_carries_the_voucher_id()
    {
        await SeedAsync();
        var boxId = await CashBoxAsync(balance: 0m);
        var customer = new Customer { Code = $"C-{Guid.NewGuid():N}"[..10], Name = "عميل اختبار" };
        Db.Customers.Add(customer);
        await Db.SaveChangesAsync();

        var receipt = await Service<VoucherService>().CreateReceiptAsync(customer.Id, boxId, 500m, Today,
            Array.Empty<VoucherAllocationRequest>());
        receipt.IsSuccess.Should().BeTrue(receipt.IsFailure ? receipt.Error.Message : string.Empty);

        var entry = await EntryAsync(receipt.Value.JournalEntryId!.Value);
        entry.ReferenceType.Should().Be(nameof(Voucher));
        entry.ReferenceId.Should().Be(receipt.Value.Id, "قيد سند القبض لازم يشاور على السند");
    }

    [Fact]
    public async Task Payment_voucher_entry_carries_the_voucher_id()
    {
        await SeedAsync();
        var boxId = await CashBoxAsync(balance: 0m);
        var supplier = new Supplier { Code = $"S-{Guid.NewGuid():N}"[..10], Name = "مورد اختبار" };
        Db.Suppliers.Add(supplier);
        await Db.SaveChangesAsync();

        var payment = await Service<VoucherService>().CreatePaymentAsync(supplier.Id, boxId, 300m, Today);
        payment.IsSuccess.Should().BeTrue(payment.IsFailure ? payment.Error.Message : string.Empty);

        var entry = await EntryAsync(payment.Value.JournalEntryId!.Value);
        entry.ReferenceType.Should().Be(nameof(Voucher));
        entry.ReferenceId.Should().Be(payment.Value.Id, "قيد سند الصرف لازم يشاور على السند");
    }
}
