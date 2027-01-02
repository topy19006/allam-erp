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
/// أي رقم بيجمع أكتر من مستند لازم يكون بالعملة الأساسية. فاتورة دولار + فاتورة جنيه
/// مجموعهم = (دولار × سعر الصرف) + جنيه — مش ١٠٠ + ١٠٠٠ = ١١٠٠.
/// </summary>
public sealed class MultiCurrencyAggregationTests : IDisposable
{
    private readonly string _databasePath =
        Path.Combine(Path.GetTempPath(), $"allam-fx-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;

    public MultiCurrencyAggregationTests()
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
    private static readonly DateOnly From = new(2026, 6, 1);

    [Fact]
    public async Task Sales_summary_sums_in_base_currency_not_document_currency()
    {
        using var scope = _provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Database.EnsureCreated();
        db.Database.OpenConnection();

        var customer = new Customer { Code = "C-FX", Name = "عميل عملات", CreatedAt = DateTime.UtcNow };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();

        // فاتورة جنيه: ١٠٠٠٫٠٠. وفاتورة دولار: ١٠٠٫٠٠ × ٥٠ = ٥٠٠٠٫٠٠ بالأساس.
        db.Invoices.AddRange(
            new Invoice
            {
                InvoiceNumber = "INV-EGP-1", CustomerId = customer.Id, InvoiceDate = Today,
                DueDate = Today.AddDays(15), Status = InvoiceStatus.Issued,
                Subtotal = 1000m, Total = 1000m, BaseTotal = 1000m, FxRate = 1m, CurrencyCode = CurrencyCodes.Base
            },
            new Invoice
            {
                InvoiceNumber = "INV-USD-1", CustomerId = customer.Id, InvoiceDate = Today,
                DueDate = Today.AddDays(15), Status = InvoiceStatus.Issued,
                Subtotal = 100m, Total = 100m, BaseTotal = 5000m, FxRate = 50m, CurrencyCode = "USD"
            });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var sales = scope.ServiceProvider.GetRequiredService<SalesService>();
        var page = await sales.SalesOverviewAsync(From, Today, null, null, 1, 10);

        page.Summary.Total.Should().Be(6000m,
            "١٠٠٠ جنيه + (١٠٠ دولار × ٥٠) = ٦٠٠٠ — الجمع بعملة المستند كان هيطلع ١١٠٠");
        page.Summary.Outstanding.Should().Be(6000m);
    }

    [Fact]
    public async Task Invoices_without_cost_report_in_base_currency()
    {
        using var scope = _provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Database.EnsureCreated();
        db.Database.OpenConnection();

        var customer = new Customer { Code = "C-FX2", Name = "عميل عملات ٢", CreatedAt = DateTime.UtcNow };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();

        db.Invoices.AddRange(
            new Invoice
            {
                InvoiceNumber = "INV-EGP-2", CustomerId = customer.Id, InvoiceDate = Today,
                DueDate = Today.AddDays(15), Status = InvoiceStatus.Issued, CogsPosted = false,
                Subtotal = 1000m, Total = 1000m, BaseTotal = 1000m, FxRate = 1m, CurrencyCode = CurrencyCodes.Base
            },
            new Invoice
            {
                InvoiceNumber = "INV-USD-2", CustomerId = customer.Id, InvoiceDate = Today,
                DueDate = Today.AddDays(15), Status = InvoiceStatus.Issued, CogsPosted = false,
                Subtotal = 100m, Total = 100m, BaseTotal = 5000m, FxRate = 50m, CurrencyCode = "USD"
            });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var sales = scope.ServiceProvider.GetRequiredService<SalesService>();
        var (count, revenue) = await sales.InvoicesWithoutCostAsync(From, Today);

        count.Should().Be(2);
        revenue.Should().Be(6000m, "الإيراد بالأساس: ١٠٠٠ + ٥٠٠٠");
    }
}
