using System;
using System.IO;
using System.Linq;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// إثبات تجريبي على محرّك SQLite نفسه: المحوّل اللي في ModelConventions (decimal → عدد صحيح ×١٠^٤)
/// بيخلّي المقارنة والترتيب على الأعمدة العشرية رقمي زي SQL Server، فالاستعلامات اللي بفلتر بـ
/// `Balance < 0` أو بترتب على مبلغ شغالة صح على قاعدة التشغيل الافتراضية.
/// </summary>
public sealed class SqliteDecimalStorageProof : IDisposable
{
    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), $"allam-dec-{Guid.NewGuid():N}.db");
    private readonly AppDbContext _db;

    public SqliteDecimalStorageProof()
    {
        _db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite($"Data Source={_databasePath}")
            .Options);
        _db.Database.EnsureCreated();
    }

    public void Dispose()
    {
        _db.Database.CloseConnection();
        _db.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            if (File.Exists(_databasePath)) File.Delete(_databasePath);
        }
        catch (IOException)
        {
        }
    }

    private void Seed()
    {
        _db.CashBoxes.AddRange(
            new CashBox { Code = "B-NEG", Name = "خزنة سالبة", Balance = -123.4567m },
            new CashBox { Code = "B-ZERO", Name = "خزنة صفر", Balance = 0m },
            new CashBox { Code = "B-SMALL", Name = "خزنة صغيرة", Balance = 900m },
            new CashBox { Code = "B-BIG", Name = "خزنة كبيرة", Balance = 1000m });
        _db.SaveChanges();
    }

    [Fact]
    public void Negative_balance_is_found_on_sqlite()
    {
        Seed();

        var negative = _db.CashBoxes.Where(b => b.Balance < 0).Select(b => b.Code).ToList();

        negative.Should().Equal(new[] { "B-NEG" }, "المقارنة على عمود decimal على SQLite لازم تكون رقمية مش نصية");
    }

    [Fact]
    public void Ordering_by_amount_is_numeric_not_lexicographic()
    {
        Seed();

        var ordered = _db.CashBoxes.OrderBy(b => b.Balance).Select(b => b.Balance).ToList();

        // لو التخزين نص، الترتيب بيطلع -123.4567, 0, 1000, 900 (نصي) — الرقمي لازم ٩٠٠ قبل ١٠٠٠.
        ordered.Should().BeInAscendingOrder("الترتيب على عمود مبلغ لازم يكون رقمي");
        ordered.Should().Equal(-123.4567m, 0m, 900m, 1000m);
    }

    [Fact]
    public void Stored_column_is_integer_and_scaled_by_ten_thousand()
    {
        Seed();

        var columnType = _db.Database
            .SqlQueryRaw<string>("SELECT type AS \"Value\" FROM pragma_table_info('CashBoxes') WHERE name = 'Balance'")
            .Single();
        columnType.Should().Be("INTEGER", "المحوّل بيخزّن decimal كعدد صحيح ×١٠^٤");

        var stored = _db.Database
            .SqlQueryRaw<long>("SELECT Balance AS \"Value\" FROM CashBoxes WHERE Code = 'B-SMALL'")
            .Single();
        stored.Should().Be(9000000L, "٩٠٠ × ١٠^٤ = ٩٠٠٠٠٠٠");

        var rounded = _db.Database
            .SqlQueryRaw<long>("SELECT Balance AS \"Value\" FROM CashBoxes WHERE Code = 'B-NEG'")
            .Single();
        rounded.Should().Be(-1234567L, "−١٢٣٫٤٥٦٧ × ١٠^٤");
    }
}
