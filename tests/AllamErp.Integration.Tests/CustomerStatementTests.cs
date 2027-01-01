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
using Xunit.Abstractions;

namespace AllamErp.Integration.Tests;

/// <summary>
/// كشف حساب العميل على قاعدة SQLite حقيقية: الرصيد الافتتاحي للفترة والرصيد الجاري
/// والتحصيل والمرتجعات — الأرقام اللي العميل بيشوفها في الورق.
/// </summary>
public sealed class CustomerStatementTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"statement-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public CustomerStatementTests(ITestOutputHelper output)
    {
        _out = output;
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={_path}");
        _provider = services.BuildServiceProvider();
        _scope = provider_scope();
    }

    private IServiceScope provider_scope() => _provider.CreateScope();

    public void Dispose()
    {
        _scope.Dispose();
        _provider.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { if (File.Exists(_path)) File.Delete(_path); } catch (IOException) { }
    }

    private async Task<(AppDbContext Db, Customer Customer, ReportsAnalyticsService Reports)> SeedAsync()
    {
        var db = _scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        await _scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync();

        var customer = new Customer
        {
            Code = "CUS-ST", Name = "عميل كشف الحساب",
            OpeningBalance = 1000m, Balance = 1000m
        };
        db.Customers.Add(customer);
        db.CashBoxes.Add(new CashBox { Code = "CB-ST", Name = "خزينة كشف الحساب" });
        await db.SaveChangesAsync();
        return (db, customer, new ReportsAnalyticsService((IInsightsDbContext)db,
            _scope.ServiceProvider.GetRequiredService<IClock>()));
    }

    private async Task<int> AddInvoiceAsync(AppDbContext db, int customerId, DateOnly date, decimal total, string number)
    {
        var invoice = new Invoice
        {
            InvoiceNumber = number, CustomerId = customerId, InvoiceDate = date, Status = "posted",
            Subtotal = total, Total = total, CreatedAt = DateTime.UtcNow
        };
        db.Invoices.Add(invoice);
        await db.SaveChangesAsync();
        return invoice.Id;
    }

    [Fact]
    public async Task Statement_for_a_later_period_carries_the_balance_forward()
    {
        var (db, customer, reports) = await SeedAsync();

        // نوفمبر: فاتورة ٥٠٠ — قبل الفترة المطلوبة
        await AddInvoiceAsync(db, customer.Id, new DateOnly(2026, 11, 15), 500m, "INV-NOV-1");
        // ديسمبر: فاتورة ٣٠٠ + تحصيل ٢٠٠ + مرتجع ١٠٠
        var decemberInvoice = await AddInvoiceAsync(db, customer.Id, new DateOnly(2026, 12, 5), 300m, "INV-DEC-1");
        db.Vouchers.Add(new Voucher
        {
            VoucherNumber = "REC-DEC-1", VoucherType = "receipt", PartyType = "customer", PartyId = customer.Id,
            CashBoxId = db.CashBoxes.Select(c => c.Id).First(),
            Amount = 200m, BaseAmount = 200m, VoucherDate = new DateOnly(2026, 12, 10), Status = "posted",
            CreatedAt = DateTime.UtcNow
        });
        db.CreditNotes.Add(new CreditNote
        {
            NoteNumber = "CN-DEC-1", InvoiceId = decemberInvoice, CustomerId = customer.Id,
            IssueDate = new DateOnly(2026, 12, 12), Total = 100m, Status = "issued", CreatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();

        var statement = await reports.StatementAsync(customer.Id, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31));
        statement.Should().NotBeNull();

        _out.WriteLine("صفوف الكشف: " + string.Join(" | ",
            statement!.Rows.Select(r => $"{r.Date:yyyy-MM-dd} {r.Document} {r.Kind} مدين={r.Debit} دائن={r.Credit} رصيد={r.Balance}")));

        // الرصيد اللي داخل من نوفمبر = ١٠٠٠ افتتاحي + ٥٠٠ فاتورة نوفمبر = ١٥٠٠
        statement.Rows.First().Kind.Should().Be("افتتاحي");
        statement.Rows.First().Balance.Should().Be(1500m,
            "الرصيد الافتتاحي للفترة لازم يشمل حركة ما قبل الفترة مش الرصيد الافتتاحي الأصلي بس");

        // آخر رصيد بعد حركة ديسمبر = ١٥٠٠ + ٣٠٠ − ٢٠٠ − ١٠٠ = ١٥٠٠
        statement.Rows.Last().Balance.Should().Be(1500m);
        statement.TotalDebit.Should().Be(300m);
        statement.TotalCredit.Should().Be(300m);

        // رصيد الترويسة = رصيد آخر الفترة، مش رصيد العميل النهاردة
        _out.WriteLine($"رصيد الترويسة = {statement.Balance}");
        statement.Balance.Should().Be(1500m, "الكشف لازم يعبّر عن آخر الفترة المطلوبة");
    }

    [Fact]
    public async Task Statement_with_no_opening_balance_still_carries_earlier_activity_forward()
    {
        var (db, customer, reports) = await SeedAsync();
        var stored = await db.Customers.FirstAsync(c => c.Id == customer.Id);
        stored.OpeningBalance = 0m;
        stored.Balance = 0m;
        await db.SaveChangesAsync();

        await AddInvoiceAsync(db, customer.Id, new DateOnly(2026, 11, 20), 750m, "INV-NOV-2");

        var statement = await reports.StatementAsync(customer.Id, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31));
        _out.WriteLine($"صفوف = {statement!.Rows.Count}; إجمالي مدين = {statement.TotalDebit}");
        statement.Rows.Should().ContainSingle("حركة نوفمبر مش جزء من فترة ديسمبر بس لازم تبان كرصيد افتتاحي");
        statement.Rows[0].Balance.Should().Be(750m);
    }
}
