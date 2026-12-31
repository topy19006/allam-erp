using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Application.Services.Insights;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Security;
using AllamErp.Infrastructure.Services;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// الفاتورة الملغية مش مبيعات. شاشة المبيعات كانت بتعدّها (ما كانتش بتستثني «cancelled»)
/// والتقرير الشهري ما كانش — مسارين لنفس الرقم، والفرق بيبان أول ما فاتورة تتلغي.
/// التيست ده بيثبّت إن الاتنين بيستثنوها وبيطلعوا نفس الرقم.
/// </summary>
[Collection("sqlserver")]
public class CancelledInvoiceScopeTests
{
    private readonly SqlServerFixture _fixture;

    public CancelledInvoiceScopeTests(SqlServerFixture fixture) => _fixture = fixture;

    private static readonly DateOnly From = new(2026, 5, 1);
    private static readonly DateOnly To = new(2026, 5, 31);

    private static ICurrentUser SalesUser()
    {
        var user = new CurrentUser();
        user.SignIn(new SessionUser
        {
            UserId = 3,
            UserName = "sales",
            RoleName = "مبيعات",
            Permissions = new Dictionary<string, ModulePermission> { [Modules.Sales] = new(true, true, true, false) }
        });
        return user;
    }

    private static SalesService CreateSales(AppDbContext db, ICurrentUser user)
    {
        var posting = new JournalPostingService(db, new DocumentSequenceService(db), new SystemClock());
        return new SalesService(db, posting, new DocumentSequenceService(db), new SettingsService(db),
            new AuditWriter(db, user, new SystemClock()), user, new SystemClock());
    }

    [SkippableFact]
    public async Task Cancelled_invoice_is_out_of_the_sales_screen_and_out_of_the_monthly_report()
    {
        Skip.If(_fixture.UnavailableReason is not null, _fixture.UnavailableReason ?? "SQL Server مش متاح");

        await using var db = _fixture.CreateContext();
        var customer = new Customer
        {
            Code = $"C-{Guid.NewGuid():N}"[..20],
            Name = "عميل إلغاء",
            PaymentTermsDays = 30,
            CreatedAt = DateTime.UtcNow
        };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();

        var user = SalesUser();
        var sales = CreateSales(db, user);

        async Task<Invoice> NewInvoiceAsync(decimal qty)
        {
            var result = await sales.CreateInvoiceAsync(new InvoiceRequest(
                customer.Id, new DateOnly(2026, 5, 12), null,
                new[] { new SalesLineRequest(1, null, "طباعة", qty, 10m, 0m, 14m) },
                DiscountKind.None, 0m, 0m, null));
            result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);
            return result.Value;
        }

        var kept = await NewInvoiceAsync(100m);   // ١٠٠٠ + ١٤٪ = ١١٤٠
        var cancelled = await NewInvoiceAsync(500m); // ٥٠٠٠ + ١٤٪ — لازم تطلع من الأرقام

        cancelled.Status = "cancelled";
        await db.SaveChangesAsync();

        var screen = (await sales.SalesOverviewAsync(From, To, null, null, 1, 10)).Summary;
        var report = (await new ReportsInsightsService(db, new SystemClock()).ManagementKpisAsync(From, To)).Sales;

        screen.Total.Should().Be(kept.Total, "الفاتورة الملغية مش مبيعات — الشاشة كانت بتعدّها");
        report.Should().Be(kept.Total, "التقرير الشهري بيستثني الملغي بالفعل");
        screen.Total.Should().Be(report,
            $"الشاشة = {screen.Total:N2} والتقرير = {report:N2} — الفرق {screen.Total - report:N2} ج.م");
        screen.InvoiceCount.Should().Be(1, "الفاتورة الملغية مش من ضمن صفوف الشهر");
    }

    [SkippableFact]
    public async Task Cancelled_invoice_is_out_of_the_invoice_list_rows_too()
    {
        Skip.If(_fixture.UnavailableReason is not null, _fixture.UnavailableReason ?? "SQL Server مش متاح");

        await using var db = _fixture.CreateContext();
        var customer = new Customer
        {
            Code = $"C-{Guid.NewGuid():N}"[..20],
            Name = "عميل إلغاء ٢",
            PaymentTermsDays = 30,
            CreatedAt = DateTime.UtcNow
        };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();

        var sales = CreateSales(db, SalesUser());

        var ok = await sales.CreateInvoiceAsync(new InvoiceRequest(
            customer.Id, new DateOnly(2026, 5, 14), null,
            new[] { new SalesLineRequest(1, null, "طباعة", 10m, 10m, 0m, 14m) },
            DiscountKind.None, 0m, 0m, null));
        var gone = await sales.CreateInvoiceAsync(new InvoiceRequest(
            customer.Id, new DateOnly(2026, 5, 15), null,
            new[] { new SalesLineRequest(1, null, "طباعة", 10m, 10m, 0m, 14m) },
            DiscountKind.None, 0m, 0m, null));
        ok.IsSuccess.Should().BeTrue();
        gone.IsSuccess.Should().BeTrue();

        gone.Value.Status = "cancelled";
        await db.SaveChangesAsync();

        var rows = await sales.ListInvoicesAsync(From, To);

        rows.Should().HaveCount(1, "الصفوف على الشاشة لازم تستثني الملغي زي الإجمالي");
        rows.Single().Id.Should().Be(ok.Value.Id);
    }
}
