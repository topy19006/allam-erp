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
/// مراجعة ٢٧ ديسمبر — تعديل فاتورة قائمة وعرض السعر → فاتورة.
/// </summary>
public sealed class ReviewInvoiceEditTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-edit-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public ReviewInvoiceEditTests(ITestOutputHelper output)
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
    private InvoiceEditService Editor() => _scope.ServiceProvider.GetRequiredService<InvoiceEditService>();

    private async Task SeedAsync()
    {
        var db = Db();
        await db.Database.EnsureCreatedAsync();
        await _scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync();
    }

    private async Task<Customer> CustomerAsync()
    {
        var db = Db();
        var customer = new Customer
        {
            Code = $"C-ED-{Guid.NewGuid():N}"[..16],
            Name = "عميل تعديل",
            PaymentTermsDays = 30,
            CreatedAt = DateTime.UtcNow
        };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        return customer;
    }

    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Today);

    [Fact]
    public async Task R17_فاتورة_عليها_تحصيل_مش_بتتعدل()
    {
        await SeedAsync();
        var customer = await CustomerAsync();
        var created = await Sales().CreateInvoiceAsync(new InvoiceRequest(customer.Id, Today, null,
            new[] { new SalesLineRequest(1, null, "طباعة", 1m, 1000m, 0m, 14m) },
            DiscountKind.None, 0m, 0m, null));
        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : "");
        var invoice = created.Value;

        var paid = await Sales().AddPaymentAsync(invoice.Id, 200m, Today);
        paid.IsSuccess.Should().BeTrue(paid.IsFailure ? paid.Error.Message : "");

        var edit = await Editor().UpdateAsync(invoice.Id, new InvoiceEditRequest(
            new[] { new SalesLineRequest(1, null, "طباعة", 2m, 1000m, 0m, 14m) },
            DiscountKind.None, 0m, null, null));

        _output.WriteLine($"R17 → {(edit.IsFailure ? edit.Error.Code + ": " + edit.Error.Message : "نجح — الفاتورة اتعدلت")}");
        edit.IsFailure.Should().BeTrue("الفاتورة اللي عليها تحصيل ممنوع تتعدل");
    }

    [Fact]
    public async Task R18_تعديل_فاتورة_مش_مدفوعة_بيغيّر_الرصيد_بالفرق()
    {
        await SeedAsync();
        var customer = await CustomerAsync();
        var created = await Sales().CreateInvoiceAsync(new InvoiceRequest(customer.Id, Today, null,
            new[] { new SalesLineRequest(1, null, "طباعة", 1m, 1000m, 0m, 14m) },
            DiscountKind.None, 0m, 0m, null));
        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : "");
        var invoice = created.Value;

        var before = (await Db().Customers.AsNoTracking().FirstAsync(c => c.Id == customer.Id)).Balance;
        var edit = await Editor().UpdateAsync(invoice.Id, new InvoiceEditRequest(
            new[] { new SalesLineRequest(1, null, "طباعة", 2m, 1000m, 0m, 14m) },
            DiscountKind.None, 0m, null, null));
        edit.IsSuccess.Should().BeTrue(edit.IsFailure ? edit.Error.Message : "");
        var after = (await Db().Customers.AsNoTracking().FirstAsync(c => c.Id == customer.Id)).Balance;

        _output.WriteLine($"R18 إجمالي قبل {invoice.Total} بعد {edit.Value.Total} | رصيد قبل {before} بعد {after}");
        edit.Value.Total.Should().Be(2280m);
        (after - before).Should().Be(1140m, "الرصيد بيتحرك بفرق التعديل بس");
    }

    [Fact]
    public async Task R19_عرض_سعر_بيتحول_فاتورة_مرة_واحدة_وبنفس_الأسعار()
    {
        await SeedAsync();
        var customer = await CustomerAsync();

        var quote = await Sales().CreateQuoteAsync(new QuoteRequest(customer.Id, Today, Today.AddDays(15),
            new[] { new SalesLineRequest(1, null, "طباعة", 3m, 250m, 0m, 14m) },
            DiscountKind.Percent, 10m, 50m, "شحن"));
        quote.IsSuccess.Should().BeTrue(quote.IsFailure ? quote.Error.Message : "");
        var quoteTotal = quote.Value.Total;

        var invoice = await Sales().CreateInvoiceAsync(new InvoiceRequest(customer.Id, Today, null,
            Array.Empty<SalesLineRequest>(), DiscountKind.None, 0m, 0m, null, SourceQuoteId: quote.Value.Id));
        invoice.IsSuccess.Should().BeTrue(invoice.IsFailure ? invoice.Error.Message : "");

        var again = await Sales().CreateInvoiceAsync(new InvoiceRequest(customer.Id, Today, null,
            Array.Empty<SalesLineRequest>(), DiscountKind.None, 0m, 0m, null, SourceQuoteId: quote.Value.Id));

        _output.WriteLine($"R19 عرض {quoteTotal} → فاتورة {invoice.Value.Total} | تاني: {(again.IsFailure ? again.Error.Code + ": " + again.Error.Message : "نجح (مش المفروض)")}");
        invoice.Value.Total.Should().Be(quoteTotal, "الفاتورة بتاخد أسعار العرض زي ما هي");
        again.IsFailure.Should().BeTrue("عرض السعر بيتحول مرة واحدة");
    }

    [Fact]
    public async Task R20_خصم_عشرة_بالمية_في_عرض_سعر_مش_بيتحسب_حداشر_فاصلة_حداشر()
    {
        await SeedAsync();
        var customer = await CustomerAsync();

        var quote = await Sales().CreateQuoteAsync(new QuoteRequest(customer.Id, Today, Today.AddDays(15),
            new[] { new SalesLineRequest(1, null, "طباعة", 3m, 250m, 0m, 14m) },
            DiscountKind.Percent, 10m, 0m, null));
        quote.IsSuccess.Should().BeTrue(quote.IsFailure ? quote.Error.Message : "");

        var invoice = await Sales().CreateInvoiceAsync(new InvoiceRequest(customer.Id, Today, null,
            Array.Empty<SalesLineRequest>(), DiscountKind.None, 0m, 0m, null, SourceQuoteId: quote.Value.Id));

        _output.WriteLine(invoice.IsFailure
            ? $"R20 رفض: {invoice.Error.Code}: {invoice.Error.Message}"
            : $"R20 نجح: خصم {invoice.Value.DiscountAmount} على {invoice.Value.Subtotal + invoice.Value.DiscountAmount}");
        invoice.IsSuccess.Should().BeTrue("خصم ١٠٪ على حد ١٠٪ لازم يعدي من غير موافقة");
    }

    [Fact]
    public async Task R21_مرتجع_بند_معفى_في_فاتورة_مخلوطة_ماياخدش_ضريبة()
    {
        await SeedAsync();
        var customer = await CustomerAsync();

        var created = await Sales().CreateInvoiceAsync(new InvoiceRequest(customer.Id, Today, null,
            new[]
            {
                new SalesLineRequest(1, null, "طباعة ضريبية", 1m, 100m, 0m, 14m),
                new SalesLineRequest(2, null, "طباعة معفاة", 1m, 100m, 0m, 0m)
            },
            DiscountKind.None, 0m, 0m, null));
        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : "");

        var note = await Sales().CreateCreditNoteWithStockAsync(created.Value.Id, Today, "مرتجع البند المعفى",
            new[] { new CreditNoteLineRequest(null, "طباعة معفاة", 1m, 100m) });

        _output.WriteLine(note.IsFailure
            ? $"R21 رفض: {note.Error.Code}: {note.Error.Message}"
            : $"R21 إشعار {note.Value.Total}: صافي {note.Value.Subtotal} ضريبة {note.Value.VatAmount}");
        note.IsSuccess.Should().BeTrue(note.IsFailure ? note.Error.Message : "");
        note.Value.VatAmount.Should().Be(0m, "البند الراجع معفى — مفيش ضريبة تترجع");
    }
}
