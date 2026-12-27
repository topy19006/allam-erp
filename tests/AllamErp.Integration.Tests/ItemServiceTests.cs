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
using Xunit.Abstractions;

namespace AllamErp.Integration.Tests;

/// <summary>
/// شاشة الصنف (إضافة/تعديل) وربطها بسجل تغيير الأسعار — على قاعدة SQLite حقيقية.
/// </summary>
public sealed class ItemServiceTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"item-service-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public ItemServiceTests(ITestOutputHelper output)
    {
        _out = output;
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
        try { if (File.Exists(_path)) File.Delete(_path); } catch (IOException) { }
    }

    private async Task<(AppDbContext Db, ItemService Items)> SeedAsync()
    {
        var db = _scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        await _scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync();
        return (db, _scope.ServiceProvider.GetRequiredService<ItemService>());
    }

    private static ItemDraft Draft(string sku, string name, decimal sale = 90m, decimal cost = 40m,
        decimal min = 5m, bool active = true, string? reason = null) =>
        new(sku, name, null, "متر", null, sale, min, cost, active, reason);

    [Fact]
    public async Task Create_saves_the_item_and_logs_its_starting_prices()
    {
        var (db, items) = await SeedAsync();
        var created = await items.CreateAsync(Draft("FAB-900", "قماش قطن ١٨٠ جرام", 95m, 44m));
        _out.WriteLine($"create -> {created.IsFailure} / {created.Error?.Message}");
        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : string.Empty);

        var stored = await db.Items.AsNoTracking().FirstAsync(i => i.Sku == "FAB-900");
        stored.Name.Should().Be("قماش قطن ١٨٠ جرام");
        stored.SalePrice.Should().Be(95m);
        stored.BaseUnit.Should().Be("متر");

        var logs = await db.PriceChangeLogs.AsNoTracking().Where(l => l.ItemId == stored.Id).ToListAsync();
        _out.WriteLine($"price logs = {logs.Count} ({string.Join(",", logs.Select(l => l.Kind))})");
        logs.Should().HaveCount(2, "سعر البيع والتكلفة الابتدائية بيتسجلوا كأول تغيير");
    }

    [Fact]
    public async Task Duplicate_sku_is_rejected_even_with_different_letter_case()
    {
        var (db, items) = await SeedAsync();
        (await items.CreateAsync(Draft("FAB-901", "قماش أول"))).IsSuccess.Should().BeTrue();

        var duplicate = await items.CreateAsync(Draft("fab-901", "قماش تاني"));
        _out.WriteLine($"duplicate -> {duplicate.IsFailure} / {duplicate.Error?.Message}");
        duplicate.IsFailure.Should().BeTrue();
        duplicate.Error.Message.Should().Contain("مستخدم بالفعل");
        (await db.Items.AsNoTracking().CountAsync(i => i.Sku.ToLower() == "fab-901")).Should().Be(1);
    }

    [Fact]
    public async Task Name_is_required_and_numbers_cannot_be_negative()
    {
        var (_, items) = await SeedAsync();
        var noName = await items.CreateAsync(Draft("FAB-902", "   "));
        var negativeSale = await items.CreateAsync(Draft("FAB-903", "قماش", sale: -1m));
        var negativeCost = await items.CreateAsync(Draft("FAB-904", "قماش", cost: -1m));
        var negativeMin = await items.CreateAsync(Draft("FAB-905", "قماش", min: -1m));
        var noSku = await items.CreateAsync(Draft("  ", "قماش"));

        _out.WriteLine($"no name -> {noName.Error?.Message}");
        _out.WriteLine($"negative sale -> {negativeSale.Error?.Message}");
        _out.WriteLine($"negative cost -> {negativeCost.Error?.Message}");
        _out.WriteLine($"negative min -> {negativeMin.Error?.Message}");
        _out.WriteLine($"no sku -> {noSku.Error?.Message}");

        noName.IsFailure.Should().BeTrue();
        negativeSale.IsFailure.Should().BeTrue();
        negativeCost.IsFailure.Should().BeTrue();
        negativeMin.IsFailure.Should().BeTrue();
        noSku.IsFailure.Should().BeTrue();
    }

    [Fact]
    public async Task Update_records_price_changes_and_keeps_the_old_values_in_the_log()
    {
        var (db, items) = await SeedAsync();
        var created = await items.CreateAsync(Draft("FAB-906", "قماش", 90m, 40m));
        created.IsSuccess.Should().BeTrue();

        var updated = await items.UpdateAsync(created.Value.Id,
            Draft("FAB-906", "قماش قطن مطبوع", 120m, 40m, reason: "زيادة سعر القماش"));
        _out.WriteLine($"update -> {updated.IsFailure} / {updated.Error?.Message}");
        updated.IsSuccess.Should().BeTrue(updated.IsFailure ? updated.Error.Message : string.Empty);
        updated.Value.Name.Should().Be("قماش قطن مطبوع");
        updated.Value.SalePrice.Should().Be(120m);

        var saleLog = await db.PriceChangeLogs.AsNoTracking()
            .Where(l => l.ItemId == created.Value.Id && l.Kind == "sale").OrderBy(l => l.Id).ToListAsync();
        _out.WriteLine("sale log: " + string.Join(" | ", saleLog.Select(l => $"{l.OldValue}->{l.NewValue}")));
        saleLog.Select(l => (l.OldValue, l.NewValue)).Should().Contain((90m, 120m));

        // تعديل الاسم بس مايعملش سطر جديد في سجل الأسعار
        var before = await db.PriceChangeLogs.AsNoTracking().CountAsync(l => l.ItemId == created.Value.Id);
        (await items.UpdateAsync(created.Value.Id, Draft("FAB-906", "اسم تاني", 120m, 40m))).IsSuccess.Should().BeTrue();
        var after = await db.PriceChangeLogs.AsNoTracking().CountAsync(l => l.ItemId == created.Value.Id);
        _out.WriteLine($"log rows before/after rename = {before}/{after}");
        after.Should().Be(before);
    }

    [Fact]
    public async Task Update_does_not_accept_another_items_sku()
    {
        var (_, items) = await SeedAsync();
        var first = await items.CreateAsync(Draft("FAB-907", "قماش أول"));
        var second = await items.CreateAsync(Draft("FAB-908", "قماش تاني"));
        first.IsSuccess.Should().BeTrue();
        second.IsSuccess.Should().BeTrue();

        var clash = await items.UpdateAsync(second.Value.Id, Draft("FAB-907", "قماش تاني"));
        _out.WriteLine($"sku clash on update -> {clash.IsFailure} / {clash.Error?.Message}");
        clash.IsFailure.Should().BeTrue();
    }
}
