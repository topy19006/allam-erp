using AllamErp.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// حارس ضد اللي وقّع الـCI: أي تعديل في الموديل من غير migration بيخلّي
/// MigrateAsync يرمي PendingModelChangesWarning على SQL Server.
/// الاختبار ده بيبني الموديل بس (مش بيفتح اتصال)، فبيعدي على أي جهاز.
/// </summary>
public sealed class MigrationDriftTests
{
    private static AppDbContext DesignTimeContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer("Server=(localdb)\\MSSQLLocalDB;Database=AllamErpDesign;Trusted_Connection=True;TrustServerCertificate=True")
            .Options;
        return new AppDbContext(options);
    }

    [Fact]
    public void الموديل_متطابق_مع_آخر_migration()
    {
        using var db = DesignTimeContext();

        db.Database.HasPendingModelChanges().Should().BeFalse(
            "لازم تشغّل: dotnet ef migrations add <Name> بعد أي تعديل في الموديل");
    }

    [Fact]
    public void الـmigration_بتضيف_أعمدة_البيانات_الأساسية()
    {
        var assembly = typeof(AppDbContext).Assembly;
        var migration = assembly.GetTypes()
            .FirstOrDefault(t => t.Name == "AddMasterDataColumns");

        migration.Should().NotBeNull("الـmigration اللي بتضيف الأعمدة الأربعة لازم تكون موجودة");

        var ids = typeof(AppDbContext).Assembly.GetTypes()
            .Where(t => typeof(Microsoft.EntityFrameworkCore.Migrations.Migration).IsAssignableFrom(t))
            .Select(t => t.GetCustomAttributes(typeof(Microsoft.EntityFrameworkCore.Migrations.MigrationAttribute), false)
                .Cast<Microsoft.EntityFrameworkCore.Migrations.MigrationAttribute>()
                .Select(a => a.Id).FirstOrDefault())
            .Where(id => id is not null)
            .ToList();

        ids.Should().Contain(id => id!.EndsWith("_AddMasterDataColumns", StringComparison.Ordinal));
    }
}
