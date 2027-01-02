using System.Reflection;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Eta;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;

namespace AllamErp.Integration.Tests;

/// <summary>
/// مراجعة ٢٧ ديسمبر — الفاتورة الإلكترونية: من غير شهادة eSeal، ومن غير بيانات ضريبية للعميل.
/// الشغل مايقفش، بس ممنوع يطلع مستند ناقص يترفض من الضريبة بعد كده.
/// </summary>
public sealed class ReviewEtaEdgeTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-eta-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public ReviewEtaEdgeTests(ITestOutputHelper output)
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
    private EtaInvoicingService Eta() => new(Db(),
        _scope.ServiceProvider.GetRequiredService<IClock>(),
        _scope.ServiceProvider.GetRequiredService<ICurrentUser>());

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
            Code = $"C-ETA-{Guid.NewGuid():N}"[..16],
            Name = "عميل فاتورة إلكترونية",
            PaymentTermsDays = 30,
            CreatedAt = DateTime.UtcNow
        };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        return customer;
    }

    private async Task<Invoice?> NewInvoiceAsync(string kind)
    {
        var customer = await CustomerAsync();
        var created = await Sales().CreateInvoiceAsync(new InvoiceRequest(customer.Id,
            DateOnly.FromDateTime(DateTime.Today), null,
            new[] { new SalesLineRequest(1, null, "طباعة", 10m, 100m, 0m, 14m) },
            DiscountKind.None, 0m, 0m, null, Kind: kind));
        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : "");
        return created.Value;
    }

    [Fact]
    public async Task R13_فاتورة_ضريبية_بإعداد_ناقص_بتوقف_بأسباب_عربية_واضحة()
    {
        await SeedAsync();
        var invoice = await NewInvoiceAsync(InvoiceKinds.Tax);

        var result = await Eta().PrepareAsync(invoice!.Id);

        _output.WriteLine($"R13 ok {result.Ok} status {result.Status}");
        _output.WriteLine($"R13 message: {result.Message}");
        foreach (var p in result.Problems.Take(6)) _output.WriteLine($"R13 problem: {p}");

        result.Ok.Should().BeFalse("الإعداد الناقص لازم يوقف المستند، مش يطلع مستند ناقص");
        result.Problems.Should().OnlyContain(x => x.Length > 5);
        result.Problems.Should().Contain(x => x.Contains("مش مسجل") || x.Contains("ناقص"));
    }

    [Fact]
    public async Task R14_فاتورة_عادية_مش_بتبعت_للفاتورة_الإلكترونية()
    {
        await SeedAsync();
        var invoice = await NewInvoiceAsync(InvoiceKinds.Normal);

        var result = await Eta().PrepareAsync(invoice!.Id);

        _output.WriteLine($"R14 ok {result.Ok} status {result.Status} message {result.Message}");
        result.Ok.Should().BeFalse("الفاتورة العادية مش ضريبية");
        result.Message.Should().Contain("عادية");
    }

    [Fact]
    public async Task R15_فاتورة_لعميل_من_غير_رقم_ضريبي_مش_بتطلع_مستند_ناقص()
    {
        await SeedAsync();
        var invoice = await NewInvoiceAsync(InvoiceKinds.Tax);

        var built = await Eta().BuildDocumentAsync(invoice!.Id);
        var result = await Eta().PrepareAsync(invoice.Id);

        _output.WriteLine($"R15 build outcome ok {built?.Outcome.Ok}");
        if (built is not null)
            foreach (var p in built.Outcome.Problems.Take(8)) _output.WriteLine($"R15 build problem: {p}");
            foreach (var w in built.Outcome.Warnings.Take(8)) _output.WriteLine($"R15 build warning: {w}");
        _output.WriteLine($"R15 prepare ok {result.Ok} status {result.Status} message {result.Message}");
        foreach (var p in result.Problems.Take(8)) _output.WriteLine($"R15 prepare problem: {p}");

        // المسجّل للمراجعة: لو المستند اتبني ببيانات ناقصة من غير ما يشتكي، ده خطر امتثال.
        // السبب بيتقال في بناء المستند نفسه — هناك بيانات العميل معروفة. التحضير بيقف
        // الأول على إعداد المُصدر (RIN مش مسجل في التست ده)، فمش مكان الرسالة دي.
        built.Should().NotBeNull("الفاتورة موجودة — لازم يبني مستند ويرجّع أسبابه");
        built!.Outcome.Ok.Should().BeFalse(
            "عميل من غير رقم تسجيل ضريبي لازم يوقف المستند بسبب واضح، مش يطلع مستند ناقص");
        built.Outcome.Problems.Concat(built.Outcome.Warnings).Should().Contain(x => x.Contains("رقم تسجيل ضريبي"),
            "السبب لازم يسمّي رقم التسجيل الضريبي للعميل، مش سبب عام");

        result.Ok.Should().BeFalse("التحضير بيقف كمان");
        result.Problems.Should().NotBeEmpty();
    }
}
