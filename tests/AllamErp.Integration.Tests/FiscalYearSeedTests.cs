using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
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

namespace AllamErp.Integration.Tests;

/// <summary>
/// أول يوم في السنة: محمد يثبّت البرنامج ويسجّل فاتورة عملها إمبارح (٣١/١٢). قبل الإصلاح القيد
/// كان بيترفض «لا توجد سنة مالية تغطي تاريخ القيد»، لأن السيدر كان بيعمل سنة النهاردة بس.
/// </summary>
public sealed class FiscalYearSeedTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-fy-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public FiscalYearSeedTests()
    {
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

    private T Svc<T>() where T : notnull => _scope.ServiceProvider.GetRequiredService<T>();

    [Fact]
    public async Task Fresh_install_has_the_current_year_and_the_one_before_it()
    {
        var db = Svc<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        await Svc<DbSeeder>().SeedAsync();

        var today = Svc<IClock>().Today;
        var years = await db.FiscalYears.AsNoTracking().OrderBy(y => y.YearCode)
            .Select(y => y.YearCode).ToListAsync();

        years.Should().Contain(today.Year, "سنة النهاردة");
        years.Should().Contain(today.Year - 1, "السنة اللي فاتت: شغل ٣١/١٢ بيتسجل أول السنة");
        var previous = await db.FiscalYears.AsNoTracking().Include(y => y.Periods)
            .FirstAsync(y => y.YearCode == today.Year - 1);
        previous.Periods.Should().HaveCount(12, "كل فترات السنة اللي فاتت مفتوحة");
    }

    [Fact]
    public async Task Invoice_dated_last_day_of_last_year_is_accepted_on_a_fresh_install()
    {
        var db = Svc<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        await Svc<DbSeeder>().SeedAsync();

        var today = Svc<IClock>().Today;
        var customer = new Customer { Code = "FY-1", Name = "عميل", CreatedAt = DateTime.UtcNow };
        var item = new Item { Sku = "FY-IT", Name = "تيشيرت", AvgCost = 50m, SalePrice = 100m, IsActive = true, CreatedAt = DateTime.UtcNow };
        db.Customers.Add(customer);
        db.Items.Add(item);
        await db.SaveChangesAsync();

        var lastYearEnd = new DateOnly(today.Year - 1, 12, 31);
        var sales = Svc<SalesService>();
        var invoice = await sales.CreateInvoiceAsync(new InvoiceRequest(customer.Id, lastYearEnd, null,
            new[] { new SalesLineRequest(1, item.Id, "تيشيرت", 10m, 100m, 0m, 14m) },
            DiscountKind.None, 0m, 0m, null));

        invoice.IsSuccess.Should().BeTrue(invoice.IsFailure ? invoice.Error.Message : string.Empty);
        invoice.Value.InvoiceNumber.Should().StartWith($"INV-{today.Year - 1}");
    }

    [Fact]
    public async Task Existing_years_are_left_alone()
    {
        var db = Svc<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        await Svc<DbSeeder>().SeedAsync();

        var today = Svc<IClock>().Today;
        var before = await db.FiscalYears.AsNoTracking().CountAsync();
        await Svc<DbSeeder>().SeedAsync();
        var after = await db.FiscalYears.AsNoTracking().CountAsync();

        after.Should().Be(before, "إعادة التشغيل مش بتعمل سنوات مكررة");
        (await db.FiscalYears.CountAsync(y => y.YearCode == today.Year - 1)).Should().Be(1);
    }
}
