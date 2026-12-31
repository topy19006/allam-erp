using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// العيب اللي الملف ده بيحرسه: إعدادات الأعمدة بتتخزن JSON في <see cref="AppSetting.Value"/>،
/// والعمود كان بياخد الحد الافتراضي من <see cref="ModelConventions"/> (250 حرف). على قاعدة SQL
/// فاضية البذر بيرمي «String or binary data would be truncated» (خطأ 2628) وبيوقف أول تشغيل.
/// SQLite مابيفرضش الطول، فالعيب كان بيختفي على جهاز التطوير ويظهر على SQL بس.
/// </summary>
public sealed class AppSettingColumnWidthTests
{
    /// <summary>نفس شكل قيمة إعدادات الأعمدة، بس أطول من أي حد رقمي قديم.</summary>
    private static string LongSettingsJson()
    {
        var columns = string.Join(",",
            Enumerable.Range(1, 40).Select(i => $"{{\"key\":\"عمود-{i}\",\"index\":{i},\"width\":1.2,\"unit\":\"سم\"}}"));
        return "{\"version\":1,\"columns\":[" + columns + "]}";
    }

    [Fact]
    public void AppSetting_Value_بلا_حد_أقصى_في_موديل_SQL()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer("Server=(localdb)\\MSSQLLocalDB;Database=AllamErpDesign;Trusted_Connection=True;TrustServerCertificate=True")
            .Options;
        using var db = new AppDbContext(options);

        var property = db.Model.FindEntityType(typeof(AppSetting))!.FindProperty(nameof(AppSetting.Value))!;

        property.GetMaxLength().Should().BeNull(
            "إعدادات JSON طولها مش معروف مقدّمًا: أي حد رقمي بيتكسر على أول قيمة أطول منه");
        property.GetColumnType().Should().Be("nvarchar(max)");
    }

    [Fact]
    public async Task قيمة_إعدادات_طويلة_بتتكتب_وتتقري_كاملة_على_قاعدة_فاضية()
    {
        var value = LongSettingsJson();
        value.Length.Should().BeGreaterThan(250, "الاختبار لازم يغطي قيمة أطول من الحد القديم");

        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;

        await using (var db = new AppDbContext(options))
        {
            await db.Database.EnsureCreatedAsync();
            db.AppSettings.Add(new AppSetting { Key = "grid.columns.dashboard", Value = value, DataType = "json" });
            await db.SaveChangesAsync();
        }

        await using (var db = new AppDbContext(options))
        {
            var stored = await db.AppSettings.SingleAsync(x => x.Key == "grid.columns.dashboard");
            stored.Value.Should().Be(value, "القيمة لازم ترجع زي ما اتكتبت بالظبط");
        }
    }
}
