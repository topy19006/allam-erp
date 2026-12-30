using System.Reflection;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// الأرقام العربية لازم توصل للقاعدة صح: «١٢٥٠٫٥٠» في الخانة = ١٢٥٠٫٥٠ في الصف،
/// مش صفر ولا رقم مقطوع. كل اختبار بيمسك مسار حفظ مالي كامل من النص للصف.
/// </summary>
public sealed class ArabicDigitsPersistenceTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-erp-arabic-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public ArabicDigitsPersistenceTests()
    {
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
            FullName = "محمد علام",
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

    private T Service<T>() where T : notnull => _scope.ServiceProvider.GetRequiredService<T>();
    private AppDbContext Db => Service<AppDbContext>();

    private async Task SeedAsync()
    {
        await Db.Database.EnsureCreatedAsync();
        await Service<DbSeeder>().SeedAsync();
    }

    private async Task<int> CustomerAsync()
    {
        var customer = new Customer { Code = $"C-{Guid.NewGuid():N}"[..10], Name = "عميل أرقام عربية", CreatedAt = DateTime.UtcNow };
        Db.Customers.Add(customer);
        await Db.SaveChangesAsync();
        return customer.Id;
    }

    private async Task<int> CashBoxAsync()
    {
        var box = new CashBox { Code = $"B-{Guid.NewGuid():N}"[..8], Name = "خزينة أرقام عربية", AccountCode = "1110" };
        Db.CashBoxes.Add(box);
        await Db.SaveChangesAsync();
        return box.Id;
    }

    [Theory]
    [InlineData("١٢٥٠٫٥٠", 1250.50)]
    [InlineData("١٢٥٠.٥٠", 1250.50)]
    [InlineData("1250.50", 1250.50)]
    [InlineData("١٢٥٠", 1250)]
    public async Task Receipt_voucher_typed_with_arabic_digits_is_saved_with_the_same_amount(string typed, decimal expected)
    {
        await SeedAsync();
        var customerId = await CustomerAsync();
        var cashBoxId = await CashBoxAsync();

        // نفس اللي بيحصل في الشاشة: النص بيتقري بـArabicInput وبعدين بيروح للخدمة.
        AllamErp.Shared.ArabicInput.TryNumber(typed, out var amount).Should().BeTrue();
        amount.Should().Be(expected);

        var vouchers = Service<VoucherService>();
        var created = await vouchers.CreateReceiptAsync(customerId, cashBoxId, amount,
            Service<IClock>().Today, Array.Empty<VoucherAllocationRequest>());

        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : string.Empty);

        var saved = await Db.Vouchers.AsNoTracking().FirstAsync(v => v.Id == created.Value.Id);
        saved.Amount.Should().Be(expected);
    }

    [Fact]
    public async Task Letters_never_reach_the_database_as_zero()
    {
        await SeedAsync();

        AllamErp.Shared.ArabicInput.TryNumber("abc", out _).Should().BeFalse();
        AllamErp.Shared.ArabicInput.TryNumber("١٢x", out _).Should().BeFalse();

        // ولا صف واحد بيتكتب لما التحقق يفشل.
        (await Db.Vouchers.CountAsync()).Should().Be(0);
    }
}
