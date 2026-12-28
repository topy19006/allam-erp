using System.Reflection;
using AllamErp.Application.Abstractions;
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
/// ترقية قاعدة قديمة: الأعمدة الجديدة (مفعّل للمورد، مسؤول المخزن، قسم/سعر المرحلة)
/// بتتضاف بـALTER TABLE ADD COLUMN من غير ما تلمس البيانات الموجودة.
/// </summary>
public sealed class SchemaUpgradeTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"upgrade-{Guid.NewGuid():N}");
    private readonly string _path;
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public SchemaUpgradeTests(ITestOutputHelper output)
    {
        _out = output;
        Directory.CreateDirectory(_folder);
        _path = Path.Combine(_folder, "old.db");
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
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private async Task<int> ColumnCountAsync(AppDbContext db, string table, string column)
    {
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.CommandText = $"PRAGMA table_info(\"{table}\")";
        if (command.Connection!.State != System.Data.ConnectionState.Open)
            await command.Connection.OpenAsync();
        await using var reader = await command.ExecuteReaderAsync();
        var found = 0;
        while (await reader.ReadAsync())
            if (string.Equals(reader.GetString(1), column, StringComparison.OrdinalIgnoreCase)) found++;
        return found;
    }

    [Fact]
    public async Task Old_database_gets_the_new_columns_and_keeps_its_data()
    {
        var db = _scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();

        db.Suppliers.Add(new Supplier { Code = "SUP-OLD", Name = "مورد قديم", Phone = "0100", CreatedAt = DateTime.UtcNow });
        db.Warehouses.Add(new Warehouse { Code = "W-OLD", NameAr = "مخزن قديم", Kind = WarehouseKinds.Central });
        db.ProductionStages.Add(new ProductionStage { Name = "قص قديم", SortOrder = 1 });
        await db.SaveChangesAsync();

        // قاعدة «قديمة»: الأعمدة الجديدة مش موجودة، والإصدار ٦
        foreach (var (table, column) in new[]
                 {
                     ("Suppliers", "IsActive"),
                     ("Warehouses", "ResponsibleName"),
                     ("ProductionStages", "DepartmentKey"),
                     ("ProductionStages", "DefaultPieceRate")
                 })
        {
            await db.Database.ExecuteSqlRawAsync($"ALTER TABLE \"{table}\" DROP COLUMN \"{column}\"");
        }
        await db.Database.ExecuteSqlRawAsync("PRAGMA user_version = 6");

        _out.WriteLine($"قبل الترقية: IsActive موجود؟ {await ColumnCountAsync(db, "Suppliers", "IsActive")}");

        var upgrade = new DatabaseUpgradeService(db,
            _scope.ServiceProvider.GetRequiredService<IClock>());
        var report = await upgrade.UpgradeAsync(Path.Combine(_folder, "backups"));
        _out.WriteLine($"ترقية: success={report.IsSuccess} خطأ={report.Error?.Message}");
        if (report.IsSuccess)
            foreach (var step in report.Value.Steps) _out.WriteLine("  · " + step);
        report.IsSuccess.Should().BeTrue(report.IsFailure ? report.Error.Message : string.Empty);

        (await ColumnCountAsync(db, "Suppliers", "IsActive")).Should().Be(1);
        (await ColumnCountAsync(db, "Warehouses", "ResponsibleName")).Should().Be(1);
        (await ColumnCountAsync(db, "ProductionStages", "DepartmentKey")).Should().Be(1);
        (await ColumnCountAsync(db, "ProductionStages", "DefaultPieceRate")).Should().Be(1);

        // البيانات القديمة زي ما هي، والأعمدة الجديدة بقيمها الافتراضية
        var supplier = await db.Suppliers.AsNoTracking().FirstAsync(s => s.Code == "SUP-OLD");
        supplier.Name.Should().Be("مورد قديم");
        supplier.IsActive.Should().BeTrue("الافتراضي مورد مفعّل");

        var warehouse = await db.Warehouses.AsNoTracking().FirstAsync(w => w.Code == "W-OLD");
        warehouse.NameAr.Should().Be("مخزن قديم");
        warehouse.ResponsibleName.Should().BeNull();

        var stage = await db.ProductionStages.AsNoTracking().FirstAsync(s => s.Name == "قص قديم");
        stage.SortOrder.Should().Be(1);
        stage.DefaultPieceRate.Should().Be(0m);
        stage.IsActive.Should().BeTrue();
    }

    [Fact]
    public async Task Old_warehouse_name_gets_fixed_in_existing_data()
    {
        var db = _scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();

        // قاعدة قديمة فيها الاسم القديم «السبلميشن» (ب دون ياء) ومخزن تاني مالوش علاقة.
        db.Warehouses.Add(new Warehouse { Code = "SUB", NameAr = "مخزن السبلميشن", Kind = WarehouseKinds.Sub });
        db.Warehouses.Add(new Warehouse { Code = "SEW", NameAr = "مخزن خياطة", Kind = WarehouseKinds.Central });
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlRawAsync("PRAGMA user_version = 6");

        var upgrade = new DatabaseUpgradeService(db,
            _scope.ServiceProvider.GetRequiredService<IClock>());
        var report = await upgrade.UpgradeAsync(Path.Combine(_folder, "backups2"));
        report.IsSuccess.Should().BeTrue(report.IsFailure ? report.Error.Message : string.Empty);
        foreach (var step in report.Value.Steps) _out.WriteLine("  · " + step);

        var sub = await db.Warehouses.AsNoTracking().FirstAsync(w => w.Code == "SUB");
        _out.WriteLine($"اسم المخزن بعد الترقية: «{sub.NameAr}»");
        sub.NameAr.Should().Be("مخزن السبليميشن");

        var sewing = await db.Warehouses.AsNoTracking().FirstAsync(w => w.Code == "SEW");
        sewing.NameAr.Should().Be("مخزن خياطة", "أي مخزن تاني ما يتغيّرش");

        report.Value.Steps.Should().Contain(step => step.Contains("السبليميشن"));
    }
}
