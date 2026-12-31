using System;
using System.IO;
using System.Threading.Tasks;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Backup;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Security;
using AllamErp.Infrastructure.Services;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// تصدير البيانات: ملف Excel فيه كل الجداول + نسخة من القاعدة. البيانات بتطلع بره البرنامج،
/// فلازم العملية تتسجل باسم اللي عملها وعدد الشيتات والصفوف اللي خرجت.
/// </summary>
public sealed class ExportAuditTests
{
    private sealed class FixedClock : IClock
    {
        public DateTime UtcNow { get; set; } = new(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);
        public DateOnly Today => DateOnly.FromDateTime(UtcNow);
    }

    private sealed class Manager : ICurrentUser
    {
        public int? UserId => 3;
        public string? UserName => "manager";
        public string? FullName => "مدير";
        public string? RoleName => "مدير النظام";
        public bool CanViewCost => true;
        public void SignIn(SessionUser user) { }
        public void SignOut() { }
        public bool HasPermission(string moduleKey, PermissionAction action) => true;
    }

    private static async Task<(AppDbContext Db, SqliteConnection Connection)> NewDbAsync()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var db = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options,
            new PermissionEnforcer(new Manager()));
        await db.Database.EnsureCreatedAsync();
        return (db, connection);
    }

    private static AuditWriter Writer(AppDbContext db) => new(db, new Manager(), new FixedClock());

    [Fact]
    public async Task Exporting_all_data_is_audited_with_what_went_out()
    {
        var (db, connection) = await NewDbAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;
        var clock = new FixedClock();

        db.Customers.Add(new Domain.Entities.Customer { Code = "C-EX", Name = "عميل تصدير" });
        await db.SaveChangesAsync();

        var folder = Path.Combine(Path.GetTempPath(), $"allam-export-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        try
        {
            var service = new DataExportService(db, new BackupService(db, clock), clock, Writer(db));
            var result = await service.ExportAllAsync(folder);
            result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);
            File.Exists(result.Value.ExcelPath).Should().BeTrue("ملف التصدير لازم يكون اتكتب فعلاً");

            var row = await db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == "export.all");
            row.EntityName.Should().Be(nameof(DataExportService));
            row.UserId.Should().Be(3, "تصدير البيانات لازم يتسجل باسم اللي عمله");
            row.NewValueJson.Should().Contain("sheets");
            row.NewValueJson.Should().Contain("rows");
        }
        finally
        {
            try { Directory.Delete(folder, true); } catch (IOException) { /* مقفول: التنظيف مش جزء من الاختبار */ }
        }
    }
}
