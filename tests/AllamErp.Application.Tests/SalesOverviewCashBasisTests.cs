using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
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

namespace AllamErp.Application.Tests;

/// <summary>
/// التحصيل والمستحق على شاشة المبيعات: التحصيل = نقد دخل **الفترة** (تاريخ الدفعة)،
/// والمستحق = كل فاتورة **لسه مفتوحة** لحد آخر الفترة — مش فواتير الفترة بس.
/// قبل كده الاتنين كانوا على <c>Invoice.PaidAmount</c> بتاريخ الفاتورة.
/// </summary>
public sealed class SalesOverviewCashBasisTests : IDisposable
{
    private readonly string _databasePath =
        Path.Combine(Path.GetTempPath(), $"allam-cashbasis-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;

    public SalesOverviewCashBasisTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={_databasePath}");
        _provider = services.BuildServiceProvider();
    }

    public void Dispose()
    {
        _provider.Dispose();
        try { File.Delete(_databasePath); } catch { /* ملف مؤقت */ }
    }

    private sealed class FixedClock : IClock
    {
        public DateTime UtcNow { get; } = new(2026, 6, 15, 9, 0, 0, DateTimeKind.Utc);
        public DateOnly Today { get; } = new(2026, 6, 15);
    }

    private static readonly DateOnly Today = new(2026, 6, 15);
    private static readonly DateOnly MonthStart = new(2026, 6, 1);

    private static async Task<Invoice> NewInvoiceAsync(AppDbContext db, decimal total, DateOnly date)
    {
        var customer = await db.Customers.FirstOrDefaultAsync(c => c.Code == "C-CASH")
                       ?? new Customer { Code = "C-CASH", Name = "عميل نقدية", CreatedAt = DateTime.UtcNow };
        if (customer.Id == 0) db.Customers.Add(customer);
        await db.SaveChangesAsync();

        var invoice = new Invoice
        {
            InvoiceNumber = $"INV-{Guid.NewGuid():N}"[..12], CustomerId = customer.Id, InvoiceDate = date,
            DueDate = date.AddDays(15), Status = InvoiceStatus.Issued, Subtotal = total, Total = total,
            PaidAmount = 0m
        };
        db.Invoices.Add(invoice);
        await db.SaveChangesAsync();
        return invoice;
    }

    [Fact]
    public async Task Payment_dated_outside_the_period_is_not_collected_in_it()
    {
        using var scope = _provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Database.EnsureCreated();
        db.Database.OpenConnection();

        // فاتورة جوه الشهر، ودفعة عليها قبل الشهر بأسبوعين.
        var invoice = await NewInvoiceAsync(db, 1000m, MonthStart.AddDays(2));
        db.InvoicePayments.Add(new InvoicePayment
        {
            InvoiceId = invoice.Id, PaymentDate = MonthStart.AddDays(-14), Amount = 400m, BaseAmount = 400m,
            Method = "cash"
        });
        await db.SaveChangesAsync();

        var sales = scope.ServiceProvider.GetRequiredService<SalesService>();
        var page = await sales.SalesOverviewAsync(MonthStart, Today, null, null, 1, 10);

        page.Summary.Collected.Should().Be(0m,
            "الدفعة تاريخها بره الفترة — مش نقد دخل في الفترة، حتى لو الفاتورة جوه الفترة");
        page.Summary.Outstanding.Should().Be(600m, "المتبقي على الفاتورة بعد الدفعة");
    }

    [Fact]
    public async Task Old_open_invoice_is_still_outstanding()
    {
        using var scope = _provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Database.EnsureCreated();
        db.Database.OpenConnection();

        // فاتورة من ٣ شهور لسه متدفعتش: لازم تبان في المستحق.
        await NewInvoiceAsync(db, 750m, Today.AddDays(-90));

        var sales = scope.ServiceProvider.GetRequiredService<SalesService>();
        var page = await sales.SalesOverviewAsync(MonthStart, Today, null, null, 1, 10);

        page.Summary.Outstanding.Should().Be(750m,
            "المستحق = كل الفواتير المفتوحة لحد آخر الفترة، مش فواتير الفترة بس");
        page.Summary.Collected.Should().Be(0m);
    }

    [Fact]
    public async Task Receipt_voucher_is_collected_and_is_not_double_counted()
    {
        using var scope = _provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Database.EnsureCreated();
        db.Database.OpenConnection();

        var invoice = await NewInvoiceAsync(db, 1000m, MonthStart.AddDays(2));

        // تحصيل مباشر ٣٠٠ + سند قبض ٢٠٠ على نفس الفاتورة.
        db.InvoicePayments.Add(new InvoicePayment
        {
            InvoiceId = invoice.Id, PaymentDate = MonthStart.AddDays(3), Amount = 300m, BaseAmount = 300m,
            Method = "cash"
        });
        // CashBoxId مطلوب وله مفتاح خارجي: على SQL Server صفر بيرمي FK violation،
        // وعلى SQLite القيود مش مفعّلة افتراضيًا فالتست كان بيعدّي محليًا وبيفشل في الـCI.
        var cashBox = await db.CashBoxes.FirstOrDefaultAsync();
        if (cashBox is null)
        {
            cashBox = new CashBox { Code = "MAIN", Name = "الخزينة الرئيسية", BoxType = "cash", Balance = 0m };
            db.CashBoxes.Add(cashBox);
            await db.SaveChangesAsync();
        }

        var voucher = new Voucher
        {
            VoucherNumber = $"RV-{Guid.NewGuid():N}"[..18], VoucherType = "receipt", CashBoxId = cashBox.Id,
            PartyType = "customer", PartyId = invoice.CustomerId, Amount = 200m,
            CurrencyCode = CurrencyCodes.Base, FxRate = 1m,
            BaseAmount = 200m, PaymentMethod = "cash", VoucherDate = MonthStart.AddDays(4), Status = "posted",
            CreatedAt = DateTime.UtcNow
        };
        db.Vouchers.Add(voucher);
        await db.SaveChangesAsync();
        db.VoucherAllocations.Add(new VoucherAllocation
        {
            VoucherId = voucher.Id, TargetType = "invoice", TargetId = invoice.Id, Amount = 200m
        });
        await db.SaveChangesAsync();

        var sales = scope.ServiceProvider.GetRequiredService<SalesService>();
        var page = await sales.SalesOverviewAsync(MonthStart, Today, null, null, 1, 10);

        page.Summary.Collected.Should().Be(500m,
            "التحصيل = الدفعة المباشرة + سند القبض، والاتنين متسجلين مرة واحدة");
    }
}
