using AllamErp.Domain.Calculators;
using System.Reflection;
using AllamErp.Application.Abstractions;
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
/// حاسبة ربحية DTF على SQLite: تكلفة المتر من نفس محرك الأمر، جدول هامش ١٠٪→١٠٠٪،
/// الهامش الفعلي لو فيه سعر بيع، والتأكيد إن الحاسبة **ما بتكتبش** أي حاجة في القاعدة.
/// </summary>
public sealed class DtfCalculatorTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-erp-dtfcalc-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public DtfCalculatorTests()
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
            // pooled handle may outlive the context briefly
        }
    }

    private DtfCalculatorService Calculator() => _scope.ServiceProvider.GetRequiredService<DtfCalculatorService>();
    private AppDbContext Db() => _scope.ServiceProvider.GetRequiredService<AppDbContext>();

    private async Task SeedAsync()
    {
        var db = Db();
        await db.Database.EnsureCreatedAsync();
        await _scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync();
    }

    private static DtfCalculatorInput Input(decimal? sellingPerMetre = null) => new(
        DesignWidthCm: 10m,
        DesignHeightCm: 10m,
        Quantity: 100,
        WhiteCoveragePct: 80m,
        QualityMode: DtfQualityMode.Normal,
        WhiteInkMode: true,
        FilmConsumableId: null,
        MachineOwned: true,
        WastePercent: 3m,
        BlanksAreOurs: false,
        BlankUnitCost: 0m,
        SellingPricePerMetre: sellingPerMetre);

    [Fact]
    public async Task Calculator_prices_the_metre_and_builds_the_ten_to_hundred_ladder()
    {
        await SeedAsync();

        var result = await Calculator().CalculateAsync(Input());

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);
        var value = result.Value;

        value.Metres.Should().BeGreaterThan(0m);
        value.CostPerMetre.Should().BeGreaterThan(0m);
        value.CostPerPiece.Should().BeGreaterThan(0m);
        value.Ladder.Should().HaveCount(10);
        value.Ladder.Select(r => r.MarginPct).Should().Equal(10m, 20m, 30m, 40m, 50m, 60m, 70m, 80m, 90m,
            MarginLadderCalculator.MaxSafeMarginPct);

        var row30 = value.Ladder.Single(r => r.MarginPct == 30);
        row30.PricePerUnit.Should().BeApproximately(
            Math.Round(value.CostPerMetre / 0.7m, 2, MidpointRounding.AwayFromZero), 0.01m);
        row30.TotalRevenue.Should().BeApproximately(Math.Round(row30.PricePerUnit * value.Metres, 2,
            MidpointRounding.AwayFromZero), 0.05m);

        value.Ladder.Single(r => r.MarginPct == MarginLadderCalculator.MaxSafeMarginPct).IsTheoreticalLimit.Should().BeTrue();
        value.ActualMarginPct.Should().BeNull();
    }

    [Fact]
    public async Task Selling_price_per_metre_shows_the_actual_margin()
    {
        await SeedAsync();

        var withoutPrice = await Calculator().CalculateAsync(Input());
        var price = Math.Round(withoutPrice.Value.CostPerMetre / 0.8m, 2, MidpointRounding.AwayFromZero);

        var withPrice = await Calculator().CalculateAsync(Input(sellingPerMetre: price));

        withPrice.IsSuccess.Should().BeTrue();
        withPrice.Value.ActualMarginPct.Should().NotBeNull();
        withPrice.Value.ActualMarginPct!.Value.Should().BeApproximately(20m, 0.5m);
    }

    [Fact]
    public async Task Calculator_writes_nothing_to_the_database()
    {
        await SeedAsync();
        var db = Db();

        var ordersBefore = await db.DtfOrders.CountAsync();
        var costLinesBefore = await db.DtfOrderCostLines.CountAsync();
        var itemsBefore = await db.Items.CountAsync();
        var sheetsBefore = await db.DtfSheets.CountAsync();

        await Calculator().CalculateAsync(Input(sellingPerMetre: 200m));
        await Calculator().CalculateAsync(Input());

        (await db.DtfOrders.CountAsync()).Should().Be(ordersBefore);
        (await db.DtfOrderCostLines.CountAsync()).Should().Be(costLinesBefore);
        (await db.Items.CountAsync()).Should().Be(itemsBefore);
        (await db.DtfSheets.CountAsync()).Should().Be(sheetsBefore);
    }

    [Fact]
    public async Task Calculator_refuses_a_design_without_size()
    {
        await SeedAsync();

        var result = await Calculator().CalculateAsync(Input() with { DesignWidthCm = 0m });

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("dtf.calc.size");
    }
}
