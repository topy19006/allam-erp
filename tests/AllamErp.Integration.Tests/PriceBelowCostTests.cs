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

namespace AllamErp.Integration.Tests;

/// <summary>
/// سعر بيع تحت التكلفة: شاشة التسعير بترفضه برسالة فيها الفرق بالجنيه والنسبة،
/// وتصحيح التكلفة (لأعلى) لازم يفضل ممكن عشان المستخدم يقدر يصلّح الرقم الغلط.
/// الدليل الأصلي: FG-125 بنطلون جينز أزرق — سعر ٢٣١ وتكلفة ٤١٠، والنظام كان بيحفظها بصمت.
/// </summary>
public sealed class PriceBelowCostTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-erp-price-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public PriceBelowCostTests()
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

    [Fact]
    public void Message_carries_the_gap_in_money_and_percent()
    {
        var message = PriceFloor.BelowCostMessage(231m, 410m);
        message.Should().NotBeNull();
        message.Should().Contain("179.00");
        message.Should().Contain("-43.7");

        PriceFloor.BelowCostMessage(231m, 0m).Should().BeNull("الصنف اللي لسه ما اتكلفش مش «تحت التكلفة»");
        PriceFloor.BelowCostMessage(410m, 410m).Should().BeNull();
        PriceFloor.BelowCostMessage(500m, 410m).Should().BeNull();
    }

    [Fact]
    public async Task Setting_a_sale_price_below_cost_is_refused_and_the_price_stays()
    {
        var sp = _scope.ServiceProvider;
        var db = sp.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        await sp.GetRequiredService<DbSeeder>().SeedAsync();
        var prices = sp.GetRequiredService<PriceChangeService>();

        var item = new Item { Sku = "FG-125", Name = "بنطلون جينز أزرق", AvgCost = 410m, SalePrice = 410m, BaseUnit = "قطعة" };
        db.Items.Add(item);
        await db.SaveChangesAsync();

        var refused = await prices.UpdatePricesAsync(item.Id, salePrice: 231m, avgCost: null, reason: "تسعير");
        refused.IsFailure.Should().BeTrue();
        refused.Error.Code.Should().Be("price.belowCost");
        refused.Error.Message.Should().Contain("179.00");

        var afterRefusal = await db.Items.AsNoTracking().FirstAsync(i => i.Id == item.Id);
        afterRefusal.SalePrice.Should().Be(410m, "السعر ما اتحفظش");

        // تصحيح التكلفة لازم يفضل ممكن: نرفع التكلفة فوق سعر قائم.
        var costFix = await prices.UpdatePricesAsync(item.Id, salePrice: null, avgCost: 500m, reason: "تصحيح تكلفة");
        costFix.IsSuccess.Should().BeTrue(costFix.IsSuccess ? "تم" : costFix.Error.Code + ": " + costFix.Error.Message);

        // وسعر فوق التكلفة بيعدي عادي.
        var ok = await prices.UpdatePricesAsync(item.Id, salePrice: 600m, avgCost: null, reason: "تسعير سليم");
        ok.IsSuccess.Should().BeTrue(ok.IsSuccess ? "تم" : ok.Error.Code + ": " + ok.Error.Message);
        (await db.Items.AsNoTracking().FirstAsync(i => i.Id == item.Id)).SalePrice.Should().Be(600m);

        // التجاوز الصريح: المستخدم شاف الفرق وأكد (تصفية بضاعة/عرض لعميل) — السعر بيتحفظ.
        var allowed = await prices.UpdatePricesAsync(item.Id, salePrice: 231m, avgCost: null,
            reason: "تصفية بضاعة", allowBelowCost: true);
        allowed.IsSuccess.Should().BeTrue(allowed.IsSuccess ? "تم" : allowed.Error.Code + ": " + allowed.Error.Message);
        (await db.Items.AsNoTracking().FirstAsync(i => i.Id == item.Id)).SalePrice.Should().Be(231m);
    }
}
