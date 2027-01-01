using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// سيناريو «المدفوع لحد تاريخ» (InvoicePaymentLedger) — الرقم اللي الأعمار والكشوف والرئيسية
/// كلهم بيقروا منه. بيغطي المسارات اللي القاعدة المولّدة مابتمرهاش: دفعة فاتورة، سند قبض،
/// إشعار دائن، عملة أجنبية، دفعة بتاريخ بعد التقرير، استحقاق مستقبلي، وفاتورة مسددة بالكامل.
/// أي تغيير في المحرك لازم يفضل مطلع نفس الأرقام دي.
/// </summary>
public sealed class OpenInvoiceLedgerTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-erp-ledger-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;
    private static readonly DateOnly Today = new(2027, 1, 1);

    public OpenInvoiceLedgerTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={_path}");
        _provider = services.BuildServiceProvider();
        _scope = _provider.CreateScope();
    }

    private AppDbContext Db => _scope.ServiceProvider.GetRequiredService<AppDbContext>();

    private async Task SeedAsync()
    {
        var db = Db;
        await db.Database.EnsureCreatedAsync();
        var customer = new Customer { Code = "C1", Name = "عميل واحد", PaymentTermsDays = 30 };
        // السند بقى بيشاور على خزنة موجودة.
        var cashBox = new CashBox { Code = "CB-1", Name = "خزينة رئيسية" };
        db.Customers.Add(customer);
        db.CashBoxes.Add(cashBox);
        await db.SaveChangesAsync();

        Invoice Make(string number, decimal subtotal, decimal fx, DateOnly? due, decimal paid = 0m) => new()
        {
            InvoiceNumber = number, CustomerId = customer.Id, InvoiceDate = Today.AddDays(-60), DueDate = due,
            Subtotal = subtotal, VatAmount = 0m, Total = subtotal, PaidAmount = paid, FxRate = fx,
            Status = "issued", Kind = InvoiceKinds.Tax, CurrencyCode = CurrencyCodes.Base,
            BaseTotal = subtotal * fx, CreatedAt = DateTime.UtcNow
        };

        var inv1 = Make("INV-1", 1000m, 1m, Today.AddDays(-30));
        var inv2 = Make("INV-2", 500m, 1.30m, Today.AddDays(-30));
        var inv3 = Make("INV-3", 2000m, 1m, Today.AddDays(-30), 2000m);
        var inv4 = Make("INV-4", 3000m, 1m, Today.AddDays(-30), 1000m);
        var inv5 = Make("INV-5", 800m, 1m, Today.AddDays(-30));
        var inv6 = Make("INV-6", 2000m, 1m, Today.AddDays(-30), 400m);
        var inv7 = Make("INV-7", 1500m, 1m, Today.AddDays(10));
        var inv8 = Make("INV-8", 1000m, 1m, Today.AddDays(-30));
        db.Invoices.AddRange(inv1, inv2, inv3, inv4, inv5, inv6, inv7, inv8);
        await db.SaveChangesAsync();

        db.InvoicePayments.AddRange(
            new InvoicePayment { InvoiceId = inv3.Id, PaymentDate = Today.AddDays(-5), Amount = 2000m, BaseAmount = 2000m, FxRate = 1m },
            new InvoicePayment { InvoiceId = inv8.Id, PaymentDate = Today.AddDays(1), Amount = 400m, BaseAmount = 400m, FxRate = 1m });
        await db.SaveChangesAsync();

        var voucher = new Voucher
        {
            VoucherNumber = "RV-1", VoucherDate = Today.AddDays(-3), VoucherType = "receipt",
            Amount = 1000m, Status = "posted", FxRate = 1m, CashBoxId = cashBox.Id
        };
        db.Vouchers.Add(voucher);
        await db.SaveChangesAsync();
        db.VoucherAllocations.Add(new VoucherAllocation
        {
            VoucherId = voucher.Id, TargetType = "invoice", TargetId = inv4.Id, Amount = 1000m
        });
        db.CreditNotes.Add(new CreditNote
        {
            NoteNumber = "CN-1", InvoiceId = inv5.Id, CustomerId = customer.Id, IssueDate = Today.AddDays(-2),
            Subtotal = 300m, VatAmount = 0m, Total = 300m, Status = "issued"
        });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Open_invoices_keep_the_same_remaining_after_payments_vouchers_credits_and_fx()
    {
        await SeedAsync();
        var db = Db;

        var open = await InvoicePaymentLedger.OpenInvoicesAsync(db, Today, default, dueBefore: Today);

        open.Select(o => $"{o.InvoiceNumber}={o.Remaining:0.00}").Should().BeEquivalentTo(new[]
        {
            "INV-1=1000.00",  // فاتورة عادية
            "INV-2=650.00",   // ٥٠٠ دولار × ١٫٣٠
            "INV-4=2000.00",  // سند قبض ١٠٠٠
            "INV-5=500.00",   // إشعار دائن ٣٠٠
            "INV-6=1600.00",  // PaidAmount=٤٠٠ من غير دفعة مؤرخة
            "INV-8=1000.00"   // دفعتها بتاريخ بكرة
        });
        // INV-3 مسددة بالكامل، وINV-7 استحقاقها في المستقبل.
        open.Should().NotContain(o => o.InvoiceNumber == "INV-3" || o.InvoiceNumber == "INV-7");
    }

    [Fact]
    public async Task Count_matches_the_list_exactly()
    {
        await SeedAsync();
        var db = Db;

        var list = await InvoicePaymentLedger.OpenInvoicesAsync(db, Today, default, dueBefore: Today);
        var count = await InvoicePaymentLedger.CountOpenInvoicesAsync(db, Today, default, dueBefore: Today);

        count.Should().Be(list.Count);
        count.Should().Be(6);
    }

    [Fact]
    public async Task Without_the_overdue_filter_the_future_due_invoice_is_included()
    {
        await SeedAsync();
        var db = Db;

        var all = await InvoicePaymentLedger.OpenInvoicesAsync(db, Today, default);

        all.Should().Contain(o => o.InvoiceNumber == "INV-7");
        all.Count.Should().Be(7);
    }

    public void Dispose()
    {
        _scope.Dispose();
        _provider.Dispose();
        try { if (File.Exists(_path)) File.Delete(_path); } catch { }
    }
}
