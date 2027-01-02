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
/// مراجعة ٢٧ ديسمبر: خصم ١٠٠٪ بيحذّر ومش بيمنع — الفاتورة بتتحفظ بإجمالي صفر،
/// والخصم الأكبر من صافي البنود بيفضل مرفوض برسالة عربية مفهومة.
/// </summary>
public sealed class ReviewZeroDiscountTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-zero-discount-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public ReviewZeroDiscountTests(ITestOutputHelper output)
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
            UserId = 1, UserName = "admin", FullName = "محمد علام", RoleName = "مدير النظام", CanViewCost = true,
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
        try { if (File.Exists(_path)) File.Delete(_path); } catch (IOException) { }
    }

    private T Service<T>() where T : notnull => _scope.ServiceProvider.GetRequiredService<T>();
    private AppDbContext Db => Service<AppDbContext>();
    private DateOnly Today => Service<IClock>().Today;

    private async Task<int> CustomerAsync()
    {
        await Db.Database.EnsureCreatedAsync();
        await Service<DbSeeder>().SeedAsync();
        var customer = new Customer { Code = "C-ZERO", Name = "عميل خصم كامل", CreatedAt = DateTime.UtcNow };
        Db.Customers.Add(customer);
        await Db.SaveChangesAsync();
        return customer.Id;
    }

    [Fact]
    public async Task Z1_خصم_مية_في_المية_الفاتورة_بتتحفظ_بإجمالي_صفر_والتحذير_بيظهر()
    {
        var customerId = await CustomerAsync();

        // التحذير اللي الشاشة بتعرضه قبل الحفظ (ونفس القيم اللي الفاتورة هتتحسب بيها).
        var warning = InvoiceDiscountWarning.Describe(DiscountKind.Percent, 100m, 1000m);
        warning.Should().Be("الخصم 100٪ هيخلّي قيمة الفاتورة صفر. متأكد؟");

        var sales = Service<SalesService>();
        var request = new InvoiceRequest(customerId, Today, null,
            new[] { new SalesLineRequest(1, null, "خدمة", 1m, 1000m, 0m, 14m) },
            DiscountKind.Percent, 100m, 0m, null);

        // الخصم فوق حد الدور: موافقة مسجّلة الأول (زي ما الشاشة بتعمل بالظبط).
        var first = await sales.CreateInvoiceAsync(request);
        first.IsFailure.Should().BeTrue();
        first.Error.Code.Should().Be("sales.discountLimit");

        var approval = await sales.ApproveAsync("sales", "discount", nameof(Invoice), 0, 1000m, null,
            "مدير النظام", first.Error.Message);
        approval.IsSuccess.Should().BeTrue(approval.IsFailure ? approval.Error.Message : string.Empty);

        var invoice = await sales.CreateInvoiceAsync(request with { DiscountApprovalId = approval.Value.Id });

        invoice.IsSuccess.Should().BeTrue(invoice.IsFailure ? invoice.Error.Message : string.Empty);
        invoice.Value.Subtotal.Should().Be(0m);
        invoice.Value.VatAmount.Should().Be(0m);
        invoice.Value.Total.Should().Be(0m, "خصم ١٠٠٪ بيخلّي الفاتورة صفر — تحذير مش منع");
        _output.WriteLine($"Z1 فاتورة {invoice.Value.InvoiceNumber}: صافي {invoice.Value.Subtotal} · ضريبة {invoice.Value.VatAmount} · إجمالي {invoice.Value.Total}");
    }

    [Fact]
    public async Task Z2_خصم_أكبر_من_صافي_البنود_بيترفض_برسالة_عربية()
    {
        var customerId = await CustomerAsync();

        var invoice = await Service<SalesService>().CreateInvoiceAsync(new InvoiceRequest(customerId, Today, null,
            new[] { new SalesLineRequest(1, null, "خدمة", 1m, 1000m, 0m, 14m) },
            DiscountKind.Amount, 1500m, 0m, null));

        invoice.IsFailure.Should().BeTrue("مفيش خصم أكبر من قيمة الفاتورة");
        _output.WriteLine($"Z2 الرفض: {invoice.Error.Code} — {invoice.Error.Message}");
        invoice.Error.Message.Should().NotMatchRegex("[A-Za-z]{3,}",
            "رسالة الرفض لازم تكون عربي بالكامل");
    }
}
