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
/// مراجعة ٢٧ ديسمبر: حالات حدّية على الفواتير والمحاسبة والتقارير على قاعدة SQLite جديدة.
/// الهدف: كل إدخال غلط لازم يرجّع رسالة، مش استثناء بيقفل البرنامج، ومفيش فاتورة أو تقرير بأرقام غلط.
/// </summary>
public sealed class ReviewAccountingEdgeTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-review-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public ReviewAccountingEdgeTests(ITestOutputHelper output)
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

    private async Task SeedAsync()
    {
        var db = Db();
        await db.Database.EnsureCreatedAsync();
        await _scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync();
    }

    private async Task<Customer> CustomerAsync(decimal creditLimit = 0m, decimal balance = 0m)
    {
        var db = Db();
        var customer = new Customer
        {
            Code = $"C-RV-{Guid.NewGuid():N}"[..16],
            Name = "عميل مراجعة",
            CreditLimit = creditLimit,
            Balance = balance,
            PaymentTermsDays = 30,
            CreatedAt = DateTime.UtcNow
        };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        return customer;
    }

    private static InvoiceRequest Request(Customer customer, params SalesLineRequest[] lines) =>
        new(customer.Id, DateOnly.FromDateTime(DateTime.Today), null, lines, DiscountKind.None, 0m, 0m, null);

    [Fact]
    public async Task R1_فاتورة_بصفر_بنود_بترجع_رسالة_مش_استثناء()
    {
        await SeedAsync();
        var customer = await CustomerAsync();

        var result = await Sales().CreateInvoiceAsync(Request(customer));

        result.IsFailure.Should().BeTrue();
        _output.WriteLine($"R1 → {result.Error.Code}: {result.Error.Message}");
        result.Error.Message.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task R2_خصم_أكبر_من_الصافي_بيترفض()
    {
        await SeedAsync();
        var customer = await CustomerAsync();

        var result = await Sales().CreateInvoiceAsync(new InvoiceRequest(customer.Id,
            DateOnly.FromDateTime(DateTime.Today), null,
            new[] { new SalesLineRequest(1, null, "طباعة", 1m, 100m, 0m, 14m) },
            DiscountKind.Amount, 500m, 0m, null));

        result.IsFailure.Should().BeTrue();
        _output.WriteLine($"R2 → {result.Error.Code}: {result.Error.Message}");
    }

    [Fact]
    public async Task R3_كمية_أو_سعر_سالب_بيترفض()
    {
        await SeedAsync();
        var customer = await CustomerAsync();

        var negativeQty = await Sales().CreateInvoiceAsync(Request(customer,
            new SalesLineRequest(1, null, "طباعة", -5m, 10m, 0m, 14m)));
        var negativePrice = await Sales().CreateInvoiceAsync(Request(customer,
            new SalesLineRequest(1, null, "طباعة", 5m, -10m, 0m, 14m)));

        _output.WriteLine($"R3 qty<0 → {negativeQty.Error.Code}: {negativeQty.Error.Message}");
        _output.WriteLine($"R3 price<0 → {negativePrice.Error.Code}: {negativePrice.Error.Message}");
        negativeQty.IsFailure.Should().BeTrue();
        negativePrice.IsFailure.Should().BeTrue();
    }

    [Fact]
    public async Task R4_ضريبة_صفر_على_فاتورة_ضريبية_بتخلي_الإجمالي_بلا_ضريبة()
    {
        await SeedAsync();
        var customer = await CustomerAsync();

        var result = await Sales().CreateInvoiceAsync(new InvoiceRequest(customer.Id,
            DateOnly.FromDateTime(DateTime.Today), null,
            new[] { new SalesLineRequest(1, null, "طباعة معفاة", 10m, 20m, 0m, 0m) },
            DiscountKind.None, 0m, 0m, null, Kind: InvoiceKinds.Tax));

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : "");
        _output.WriteLine($"R4 → net {result.Value.Subtotal} vat {result.Value.VatAmount} total {result.Value.Total}");
        result.Value.VatAmount.Should().Be(0m);
        result.Value.Total.Should().Be(result.Value.Subtotal + result.Value.AdditionAmount);
    }

    [Fact]
    public async Task R5_أرقام_ضخمة_لازم_ترجع_رسالة_مش_تكراش()
    {
        await SeedAsync();
        var customer = await CustomerAsync();

        Exception? crash = null;
        Result<Invoice>? result = null;
        try
        {
            result = await Sales().CreateInvoiceAsync(Request(customer,
                new SalesLineRequest(1, null, "كمية غلط", 1_000_000_000_000_000m, 1_000_000_000_000_000m, 0m, 14m)));
        }
        catch (Exception ex)
        {
            crash = ex;
        }

        _output.WriteLine(crash is null
            ? $"R5 → {(result!.IsFailure ? "رفض: " + result.Error.Code + ": " + result.Error.Message : "نجح بإجمالي " + result.Value.Total)}"
            : $"R5 → كراش {crash.GetType().Name}: {crash.Message}");
        crash.Should().BeNull("أي إدخال من الشاشة لازم يرجّع رسالة، مش استثناء يطيّر البرنامج");
    }

    [Fact]
    public async Task R6_تقارير_في_فترة_فاضية_من_غير_كراش()
    {
        await SeedAsync();
        var today = DateOnly.FromDateTime(DateTime.Today);
        var from = new DateOnly(2020, 1, 1);
        var to = new DateOnly(2020, 1, 31);

        var failures = new List<string>();
        async Task Probe(string name, Func<Task> action)
        {
            try
            {
                await action();
                _output.WriteLine($"R6 {name} → ok");
            }
            catch (Exception ex)
            {
                failures.Add($"{name}: {ex.GetType().Name}: {ex.Message}");
                _output.WriteLine($"R6 {name} → {ex.GetType().Name}: {ex.Message}");
            }
        }

        await Probe("ميزان المراجعة", () => Reports().TrialBalanceAsync(from, to));
        await Probe("الأستاذ", async () =>
        {
            var account = await Db().Accounts.Select(a => a.Id).FirstAsync();
            await Reports().LedgerAsync(account, from, to);
        });
        await Probe("قائمة الدخل", () => Reports().IncomeStatementAsync(from, to));
        await Probe("الميزانية", () => Reports().BalanceSheetAsync(to));
        await Probe("أعمار الديون", () => Reports().AgingAsync("customer", to));
        await Probe("إقرار الضريبة الشهري", () => Reports().MonthlyVatAsync(2020));
        await Probe("فترة مقلوبة", () => Reports().TrialBalanceAsync(to, from));

        failures.Should().BeEmpty();
    }

    [Fact]
    public async Task R7_تحصيل_أكبر_من_المتبقي_أو_بمبلغ_سالب_بيترفض()
    {
        await SeedAsync();
        var customer = await CustomerAsync();
        var created = await Sales().CreateInvoiceAsync(Request(customer,
            new SalesLineRequest(1, null, "طباعة", 1m, 100m, 0m, 14m)));
        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : "");
        var invoice = created.Value;

        var over = await Sales().AddPaymentAsync(invoice.Id, invoice.Total + 100m, DateOnly.FromDateTime(DateTime.Today));
        var negative = await Sales().AddPaymentAsync(invoice.Id, -50m, DateOnly.FromDateTime(DateTime.Today));

        _output.WriteLine($"R7 over → {over.Error.Code}: {over.Error.Message}");
        _output.WriteLine($"R7 negative → {negative.Error.Code}: {negative.Error.Message}");
        over.IsFailure.Should().BeTrue();
        negative.IsFailure.Should().BeTrue();
    }
}
