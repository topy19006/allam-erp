using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Security;
using AllamErp.Infrastructure.Services;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AllamErp.Integration.Tests;

[Collection("sqlserver")]
[Trait("db", "sqlserver")]
public class AccountingTests
{
    private readonly SqlServerFixture _fixture;

    public AccountingTests(SqlServerFixture fixture) => _fixture = fixture;

    private static ICurrentUser Manager()
    {
        var user = new CurrentUser();
        user.SignIn(new SessionUser
        {
            UserId = 1,
            UserName = "admin",
            RoleName = "مدير النظام",
            CanViewCost = true,
            Permissions = new Dictionary<string, ModulePermission>
            {
                [Modules.Settings] = new(true, true, true, true)
            }
        });
        return user;
    }

    private static ICurrentUser Clerk()
    {
        var user = new CurrentUser();
        user.SignIn(new SessionUser
        {
            UserId = 2,
            UserName = "clerk",
            RoleName = "مبيعات",
            Permissions = new Dictionary<string, ModulePermission>
            {
                [Modules.Sales] = new(true, true, true, false)
            }
        });
        return user;
    }

    [SkippableFact]
    public async Task Trial_balance_stays_balanced_after_two_hundred_entries()
    {
        Skip.If(_fixture.UnavailableReason is not null, _fixture.UnavailableReason ?? "SQL Server مش متاح");

        await using var db = _fixture.CreateContext();
        var cash = await db.Accounts.SingleAsync(a => a.Code == "1110");
        var revenue = await db.Accounts.SingleAsync(a => a.Code == "4110");
        var posting = new JournalPostingService(db, new DocumentSequenceService(db), new SystemClock());

        for (var i = 0; i < 200; i++)
        {
            var amount = 10m + i * 3.25m;
            var result = await posting.PostAsync(new PostJournalRequest(
                new DateOnly(2026, 6, 1).AddDays(i % 28),
                new[]
                {
                    new JournalLineRequest(cash.Id, amount, 0m),
                    new JournalLineRequest(revenue.Id, 0m, amount)
                },
                "manual", $"entry {i}"));

            result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);
        }

        var accounting = new AccountingService(db, posting, new AuditWriter(db, Manager(), new SystemClock()),
            Manager(), new SystemClock());

        var trial = await accounting.TrialBalanceAsync(new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31));

        trial.Sum(r => r.Debit).Should().Be(trial.Sum(r => r.Credit));
        trial.Sum(r => r.Balance).Should().Be(0m);
    }

    [SkippableFact]
    public async Task Reopening_a_period_needs_a_manager_and_a_reason()
    {
        Skip.If(_fixture.UnavailableReason is not null, _fixture.UnavailableReason ?? "SQL Server مش متاح");

        await using var db = _fixture.CreateContext();
        var posting = new JournalPostingService(db, new DocumentSequenceService(db), new SystemClock());
        // رقم الفترة مش فريد عبر السنين — لازم يتقيّد بالسنة.
        var year = await FiscalYearTestSeed.EnsureYearAsync(db, new SystemClock().Today.Year);
        var period = await db.FiscalPeriods.SingleAsync(p => p.FiscalYearId == year.Id && p.PeriodNo == 7);
        period.Status = FiscalStatus.Closed;
        await db.SaveChangesAsync();

        var clerkService = new AccountingService(db, posting, new AuditWriter(db, Clerk(), new SystemClock()),
            Clerk(), new SystemClock());
        var clerkResult = await clerkService.ReopenPeriodAsync(period.Id, "تصحيح");
        clerkResult.IsFailure.Should().BeTrue();
        clerkResult.Error.Code.Should().Be("period.permission");

        var managerService = new AccountingService(db, posting, new AuditWriter(db, Manager(), new SystemClock()),
            Manager(), new SystemClock());

        (await managerService.ReopenPeriodAsync(period.Id, "")).IsFailure.Should().BeTrue();
        (await managerService.ReopenPeriodAsync(period.Id, "تصحيح قيد مرتجل")).IsSuccess.Should().BeTrue();

        var audit = await db.AuditLogs.OrderByDescending(a => a.Id).FirstAsync();
        audit.Action.Should().Be("period.reopen");
        audit.Reason.Should().Be("تصحيح قيد مرتجل");
    }

    [SkippableFact]
    public async Task Receipt_cannot_collect_more_than_the_invoice_balance()
    {
        Skip.If(_fixture.UnavailableReason is not null, _fixture.UnavailableReason ?? "SQL Server مش متاح");

        await using var db = _fixture.CreateContext();
        var customer = new Customer { Code = $"C-{Guid.NewGuid():N}", Name = "عميل تجريبي", CreatedAt = DateTime.UtcNow };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();

        var invoice = new Invoice
        {
            InvoiceNumber = $"INV-2026-{Guid.NewGuid():N}"[..16],
            CustomerId = customer.Id,
            InvoiceDate = new DateOnly(2026, 6, 1),
            Status = InvoiceStatus.Issued,
            Subtotal = 1000m,
            VatAmount = 140m,
            Total = 1140m,
            PaidAmount = 0m,
            CreatedAt = DateTime.UtcNow
        };
        db.Invoices.Add(invoice);
        await db.SaveChangesAsync();

        var cashBox = await db.CashBoxes.FirstAsync();
        var service = new VoucherService(db, new JournalPostingService(db, new DocumentSequenceService(db), new SystemClock()),
            new DocumentSequenceService(db), new AuditWriter(db, Manager(), new SystemClock()), Manager(), new SystemClock());

        var tooMuch = await service.CreateReceiptAsync(customer.Id, cashBox.Id, 1200m, new DateOnly(2026, 6, 5),
            new[] { new VoucherAllocationRequest(invoice.Id, 1200m) });
        tooMuch.IsFailure.Should().BeTrue();
        tooMuch.Error.Code.Should().Be("voucher.overpaid");

        var partial = await service.CreateReceiptAsync(customer.Id, cashBox.Id, 500m, new DateOnly(2026, 6, 6),
            new[] { new VoucherAllocationRequest(invoice.Id, 500m) });
        partial.IsSuccess.Should().BeTrue();

        var refreshed = await db.Invoices.AsNoTracking().SingleAsync(i => i.Id == invoice.Id);
        refreshed.PaidAmount.Should().Be(500m);
        refreshed.Status.Should().Be(InvoiceStatus.PartiallyPaid);
    }

    [SkippableFact]
    public async Task Excess_receipt_becomes_an_unallocated_customer_credit()
    {
        Skip.If(_fixture.UnavailableReason is not null, _fixture.UnavailableReason ?? "SQL Server مش متاح");

        await using var db = _fixture.CreateContext();
        var customer = new Customer { Code = $"C-{Guid.NewGuid():N}", Name = "عميل ائتمان", CreatedAt = DateTime.UtcNow };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();

        var invoice = new Invoice
        {
            InvoiceNumber = $"INV-2026-{Guid.NewGuid():N}"[..16],
            CustomerId = customer.Id,
            InvoiceDate = new DateOnly(2026, 6, 1),
            Status = InvoiceStatus.Issued,
            Subtotal = 500m,
            VatAmount = 70m,
            Total = 570m,
            CreatedAt = DateTime.UtcNow
        };
        db.Invoices.Add(invoice);
        await db.SaveChangesAsync();

        var cashBox = await db.CashBoxes.FirstAsync();
        var service = new VoucherService(db, new JournalPostingService(db, new DocumentSequenceService(db), new SystemClock()),
            new DocumentSequenceService(db), new AuditWriter(db, Manager(), new SystemClock()), Manager(), new SystemClock());

        var result = await service.CreateReceiptAsync(customer.Id, cashBox.Id, 700m, new DateOnly(2026, 6, 7),
            new[] { new VoucherAllocationRequest(invoice.Id, 570m) });

        result.IsSuccess.Should().BeTrue();
        var refreshed = await db.Customers.AsNoTracking().SingleAsync(c => c.Id == customer.Id);
        refreshed.CreditBalance.Should().Be(130m);

        var invoiceAfter = await db.Invoices.AsNoTracking().SingleAsync(i => i.Id == invoice.Id);
        invoiceAfter.Status.Should().Be(InvoiceStatus.Paid);
    }
}
