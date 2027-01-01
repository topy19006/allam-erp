using System.Reflection;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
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
/// مراجعة ٢٧ ديسمبر — الدفعة التانية: من الفاتورة للقيد للتقرير.
/// الفاتورة اللي بتتعمل من الشاشة لازم تظهر في ميزان المراجعة وفي إقرار الضريبة بنفس أرقامها.
/// </summary>
public sealed class ReviewInvoiceToReportTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-chain-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public ReviewInvoiceToReportTests(ITestOutputHelper output)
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
        }
    }

    private AppDbContext Db() => _scope.ServiceProvider.GetRequiredService<AppDbContext>();
    private SalesService Sales() => _scope.ServiceProvider.GetRequiredService<SalesService>();
    private FinancialReportsService Reports() => _scope.ServiceProvider.GetRequiredService<FinancialReportsService>();
    private TaxReconciliationService Tax() => _scope.ServiceProvider.GetRequiredService<TaxReconciliationService>();

    private async Task SeedAsync()
    {
        var db = Db();
        await db.Database.EnsureCreatedAsync();
        await _scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync();
        // التيست بيبني تواريخ بالنسبة للنهاردة، فأول السنة بيدخل في السنة اللي فاتت.
        await FiscalYearTestSeed.EnsurePreviousAndCurrentYearAsync(db,
            _scope.ServiceProvider.GetRequiredService<IClock>());
    }

    private async Task<Customer> CustomerAsync(decimal creditLimit = 0m, decimal balance = 0m)
    {
        var db = Db();
        var customer = new Customer
        {
            Code = $"C-CH-{Guid.NewGuid():N}"[..16],
            Name = "عميل تسلسل",
            CreditLimit = creditLimit,
            Balance = balance,
            PaymentTermsDays = 30,
            CreatedAt = DateTime.UtcNow
        };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        return customer;
    }

    [Fact]
    public async Task R8_فاتورة_ضريبية_بتظهر_في_إقرار_الضريبة_وفي_ميزان_المراجعة_بنفس_الأرقام()
    {
        await SeedAsync();
        var customer = await CustomerAsync();
        var today = DateOnly.FromDateTime(DateTime.Today);

        var created = await Sales().CreateInvoiceAsync(new InvoiceRequest(customer.Id, today, null,
            new[] { new SalesLineRequest(1, null, "طباعة", 10m, 100m, 0m, 14m) },
            DiscountKind.None, 0m, 0m, null, Kind: InvoiceKinds.Tax));
        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : "");
        var invoice = created.Value;

        var recon = await Tax().ReconcileAsync(today, today);
        _output.WriteLine($"R8 فاتورة: net {invoice.Subtotal} vat {invoice.VatAmount} total {invoice.Total}");
        _output.WriteLine($"R8 إقرار: invoiceVat {recon.InvoiceVat} ledgerOutVat {recon.LedgerOutputVat} " +
                          $"diff {recon.OutputDifference} clean {recon.IsClean} problems {recon.Differences.Count}");
        foreach (var d in recon.Differences.Take(5)) _output.WriteLine($"R8 فرق: {d}");

        var tb = await Reports().TrialBalanceAsync(today, today);
        _output.WriteLine($"R8 ميزان: debit {tb.Totals.Debit} credit {tb.Totals.Credit} balanced {tb.Totals.IsBalanced}");

        recon.InvoiceVat.Should().Be(invoice.VatAmount, "الفاتورة والإقرار لازم يقرأوا نفس الرقم");
        recon.IsClean.Should().BeTrue("الفاتورة اللي لسه معمولة لازم تطابق القيد");
        tb.Totals.IsBalanced.Should().BeTrue("أي فاتورة لازم تطلع ميزان متوازن");
    }

    [Fact]
    public async Task R9_فاتورة_معفاة_مش_بتضيف_ضريبة_مخرجات()
    {
        await SeedAsync();
        var customer = await CustomerAsync();
        var today = DateOnly.FromDateTime(DateTime.Today);

        var created = await Sales().CreateInvoiceAsync(new InvoiceRequest(customer.Id, today, null,
            new[] { new SalesLineRequest(1, null, "طباعة معفاة", 1m, 1000m, 0m, 0m) },
            DiscountKind.None, 0m, 0m, null, Kind: InvoiceKinds.Exempt));
        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : "");

        var recon = await Tax().ReconcileAsync(today, today);
        _output.WriteLine($"R9 vat {created.Value.VatAmount} invoiceVat {recon.InvoiceVat} ledgerOutVat {recon.LedgerOutputVat} clean {recon.IsClean}");
        created.Value.VatAmount.Should().Be(0m);
        recon.IsClean.Should().BeTrue();
    }

    [Fact]
    public async Task R10_فاتورة_متأخرة_بتظهر_في_متابعة_الائتمان()
    {
        await SeedAsync();
        var customer = await CustomerAsync();
        var today = DateOnly.FromDateTime(DateTime.Today);

        var created = await Sales().CreateInvoiceAsync(new InvoiceRequest(customer.Id, today.AddDays(-60),
            today.AddDays(-45), new[] { new SalesLineRequest(1, null, "طباعة", 1m, 1000m, 0m, 14m) },
            DiscountKind.None, 0m, 0m, null));
        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : "");

        var standing = await Sales().CreditStandingAsync(customer.Id, today);
        _output.WriteLine($"R10 balance {standing?.Balance} overdue {standing?.Overdue} days {standing?.WorstOverdueDays} blocked {standing?.Blocked}");

        standing.Should().NotBeNull();
        standing!.Overdue.Should().Be(1140m, "المتأخر = إجمالي الفاتورة ١٠٠٠ + ١٤٪");
        standing.WorstOverdueDays.Should().BeGreaterThan(40);
    }

    [Fact]
    public async Task R11_خصم_مئة_بالمية_بينتج_فاتورة_بإجمالي_صفر()
    {
        await SeedAsync();
        var customer = await CustomerAsync();

        var created = await Sales().CreateInvoiceAsync(new InvoiceRequest(customer.Id,
            DateOnly.FromDateTime(DateTime.Today), null,
            new[] { new SalesLineRequest(1, null, "طباعة", 1m, 1000m, 0m, 14m) },
            DiscountKind.Percent, 100m, 0m, null));

        _output.WriteLine(created.IsFailure
            ? $"R11 رفض: {created.Error.Code}: {created.Error.Message}"
            : $"R11 نجح بإجمالي {created.Value.Total} — فاتورة صفر اتعملت بالرقم {created.Value.InvoiceNumber}");
        // سلوك مسجّل للمراجعة: مش شرط يكون باج، لكن لازم يبقى قرار واضح.
    }

    [Fact]
    public async Task R12_فاتورة_بعملة_أجنبية_بدون_سعر_صرف_بترفض()
    {
        await SeedAsync();
        var customer = await CustomerAsync();

        var result = await Sales().CreateInvoiceAsync(new InvoiceRequest(customer.Id,
            DateOnly.FromDateTime(DateTime.Today), null,
            new[] { new SalesLineRequest(1, null, "طباعة", 1m, 100m, 0m, 14m) },
            DiscountKind.None, 0m, 0m, null, CurrencyCode: "USD"));

        _output.WriteLine($"R12 → {(result.IsFailure ? result.Error.Code + ": " + result.Error.Message : "نجح بإجمالي " + result.Value.Total)}");
        result.IsFailure.Should().BeTrue("من غير سعر صرف مسجل مينفعش تعمل فاتورة دولار");
    }

    [Fact]
    public async Task R16_إشعار_دائن_مكرر_أكبر_من_المتاح_بيترفض()
    {
        await SeedAsync();
        var customer = await CustomerAsync();
        var today = DateOnly.FromDateTime(DateTime.Today);

        var created = await Sales().CreateInvoiceAsync(new InvoiceRequest(customer.Id, today, null,
            new[] { new SalesLineRequest(1, null, "طباعة", 1m, 1000m, 0m, 14m) },
            DiscountKind.None, 0m, 0m, null));
        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : "");
        var invoice = created.Value;

        var first = await Sales().CreateCreditNoteAsync(invoice.Id, invoice.Total, today, "مرتجع كامل");
        _output.WriteLine($"R16 أول إشعار: {(first.IsFailure ? first.Error.Code + ": " + first.Error.Message : "نجح " + first.Value.Total)}");
        first.IsSuccess.Should().BeTrue(first.IsFailure ? first.Error.Message : "");

        var second = await Sales().CreateCreditNoteAsync(invoice.Id, invoice.Total, today, "مرتجع تاني");
        _output.WriteLine($"R16 تاني إشعار: {(second.IsFailure ? second.Error.Code + ": " + second.Error.Message : "نجح بإجمالي " + second.Value.Total)}");
        second.IsFailure.Should().BeTrue("الفاتورة اترجعت بالكامل — مينفعش نرجّع نفس المبلغ تاني");
    }
}
