using AllamErp.Application.Services;
using AllamErp.Domain.Common;
using AllamErp.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// معامل قسمة أعمدة الفلوس جوه SQL: ثابت ÷١٠^٤ كان صح على SQLite (اللي بيخزّن decimal
/// كعدد صحيح مضروب) وغلط على SQL Server (اللي بيخزّنه عشري) — قيمة المخزون كانت بتطلع
/// صفر هناك. الاختبارات دي بتثبّت اختيار المعامل لكل provider، وبتثبّت إن مسار SQLite
/// (اللي البرنامج بيشغّل عليه) لسه بيطلع نفس الأرقام.
/// </summary>
public sealed class MoneySumScaleTests
{
    [Fact]
    public void Sqlite_divides_by_the_storage_scale()
    {
        MoneySumScale.For(MoneySumScale.SqliteProviderName).Should().Be(RoundingPolicy.SqlStorageScale);
    }

    [Fact]
    public void SqlServer_divides_by_one()
    {
        MoneySumScale.For("Microsoft.EntityFrameworkCore.SqlServer").Should().Be(1.0);
    }

    [Fact]
    public void Unknown_provider_keeps_the_sqlite_behaviour()
    {
        // fake أو DbContext مش حقيقي في اختبار: نفس السلوك القديم بالظبط.
        MoneySumScale.For((string?)null).Should().Be(RoundingPolicy.SqlStorageScale);
    }

    [Fact]
    public void The_scale_is_read_from_the_real_provider_of_the_context()
    {
        var path = Path.Combine(Path.GetTempPath(), $"allam-scale-{Guid.NewGuid():N}.db");
        try
        {
            using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={path}")
                .Options);

            db.Database.ProviderName.Should().Be(MoneySumScale.SqliteProviderName);
            MoneySumScale.For(db).Should().Be(RoundingPolicy.SqlStorageScale);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch (IOException)
            {
                // ملف مؤقت — لو اتقفل متأخر مش مشكلة الاختبار.
            }
        }
    }

    /// <summary>
    /// الفرق اللي العيب كان بيعمله: نفس الرقم على SQLite (÷١٠^٤) صح، وبمعامل ١
    /// (اللي SQL Server محتاجه) برضه صح — لكن المعامل الغلط بيصغّر الناتج ١٠^٨ مرات.
    /// </summary>
    [Fact]
    public void The_wrong_scale_would_shrink_the_value_by_a_hundred_million()
    {
        const double qty = 1240;
        const double cost = 68.5;
        const double expected = qty * cost; // 84,940

        // SQL Server: الأعمدة عشرية زي ما هي، فالمعامل ١ والناتج هو حاصل الضرب.
        var onSqlServer = (qty / MoneySumScale.For("Microsoft.EntityFrameworkCore.SqlServer")) *
                          (cost / MoneySumScale.For("Microsoft.EntityFrameworkCore.SqlServer"));

        // المعامل الثابت القديم (SQLite) على SQL Server:
        var withTheOldConstant = (qty / RoundingPolicy.SqlStorageScale) * (cost / RoundingPolicy.SqlStorageScale);

        onSqlServer.Should().Be(expected);
        withTheOldConstant.Should().BeLessThan(0.001); // ≈ 0.0000085 — اللي كان بيطلع «0.00»
    }
}
