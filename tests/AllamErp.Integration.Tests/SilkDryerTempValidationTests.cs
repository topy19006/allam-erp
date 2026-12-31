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
/// حرارة فرن السلك بتتكتب مرة على الأمر، والكارت بيتطبع ويروح الورشة ومحدش بيراجع الورقة تاني.
/// فغلطة رقم واحد (١٧٧ → ٧٧٧) كانت بتتطبع على كارت العامل زي ما هي — لازم تترفض قبل الحفظ.
///
/// المدى ٦٠–٣٠٠°م: فرن السلك بيشتغل ١٤٠–١٨٠، وفوق ٣٠٠ مفيش فرن، وتحت ٦٠ مش تجفيف.
/// </summary>
public sealed class SilkDryerTempValidationTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-dryer-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public SilkDryerTempValidationTests()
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

    private async Task<(SilkScreenService Silk, int CustomerId, AppDbContext Db)> SetupAsync()
    {
        var db = Svc<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        await Svc<DbSeeder>().SeedAsync();
        var customer = new Customer { Code = "DRY-1", Name = "ورشة", CreatedAt = DateTime.UtcNow };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        return (Svc<SilkScreenService>(), customer.Id, db);
    }

    private static SilkJobRequest Request(int customerId, string? dryerTemp) => new(
        ProductionOrderId: null, CustomerId: customerId, JobTitle: "شعار — لونين",
        QtyRequired: 200, ColorsCount: 2, ScreensCount: 2, InkType: "بلاستيزول", PrintLocation: "صدر",
        MeshCount: "77T", DryerTemp: dryerTemp, DesignImage: null, FilmReady: true, ScreensReady: true,
        Notes: null, SellingPricePerPiece: 120m,
        Costing: new SilkScreenCostingParams(InkCostPerKg: 350m, InkGramsPerPrint: 8m, FilmCostPerColor: 50m,
            EmulsionCostPerScreen: 70m, LaborCostPerPiece: 3.5m, ElectricityCostPerPiece: 0.5m,
            CleaningSolventsCostTotal: 150m));

    [Theory]
    [InlineData("777", "silk.dryerTempRange", 777)]
    [InlineData("9999", "silk.dryerTempRange", 9999)]
    [InlineData("59", "silk.dryerTempRange", 59)]
    [InlineData("301", "silk.dryerTempRange", 301)]
    public async Task Impossible_dryer_temperature_is_refused_before_the_card_prints(string input,
        string expectedCode, int expectedValue)
    {
        var (silk, customerId, db) = await SetupAsync();

        var created = await silk.CreateAsync(Request(customerId, input));

        created.IsFailure.Should().BeTrue($"{expectedValue}°م مش حرارة فرن سلك");
        created.Error.Code.Should().Be(expectedCode);
        created.Error.Message.Should().Contain(expectedValue.ToString());
        (await db.PrintingJobs.CountAsync()).Should().Be(0, "الأمر ما اتحفظش أصلًا");
    }

    [Theory]
    [InlineData("160°C", 160)]
    [InlineData("140", 140)]
    [InlineData("60", 60)]
    [InlineData("300", 300)]
    public async Task Real_dryer_temperature_is_saved_as_a_number(string input, int expected)
    {
        var (silk, customerId, db) = await SetupAsync();

        var created = await silk.CreateAsync(Request(customerId, input));

        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : string.Empty);
        var saved = await db.PrintingJobs.AsNoTracking().FirstAsync(j => j.Id == created.Value.Id);
        saved.DryerTemp.Should().Be(expected);
    }

    [Fact]
    public async Task Empty_temperature_is_allowed_and_written_by_hand()
    {
        var (silk, customerId, db) = await SetupAsync();

        var created = await silk.CreateAsync(Request(customerId, null));

        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : string.Empty);
        var saved = await db.PrintingJobs.AsNoTracking().FirstAsync(j => j.Id == created.Value.Id);
        saved.DryerTemp.Should().BeNull("الحقل فاضي يعني «تُكتب يدوي»");
    }

    [Fact]
    public async Task Editing_a_job_cannot_smuggle_an_impossible_temperature_in()
    {
        var (silk, customerId, db) = await SetupAsync();
        var created = await silk.CreateAsync(Request(customerId, "160°C"));
        created.IsSuccess.Should().BeTrue();

        var updated = await silk.UpdateAsync(created.Value.Id, Request(customerId, "777"));

        updated.IsFailure.Should().BeTrue("التعديل بيمر بنفس التحقق");
        updated.Error.Code.Should().Be("silk.dryerTempRange");
        var saved = await db.PrintingJobs.AsNoTracking().FirstAsync(j => j.Id == created.Value.Id);
        saved.DryerTemp.Should().Be(160, "الرقم القديم فضل زي ما هو");
    }
}
