using System;
using System.Linq;
using System.Threading.Tasks;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Security;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// سجل التدقيق إضافة بس: مفيش تعديل على صف موجود، ومفيش حذف من التطبيق —
/// الحذف الوحيد من سياسة الاحتفاظ بعد أرشفة الصفوف.
/// </summary>
public sealed class AuditAppendOnlyTests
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

    private static AppDbContext Context(string name) =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(name).Options,
            new PermissionEnforcer(new Manager()));

    private static async Task<AuditLog> SeedRowAsync(AppDbContext db)
    {
        var writer = new AuditWriter(db, new Manager(), new FixedClock());
        await writer.WriteAsync("item.create", "Item", "1", newValueJson: "sku=A");
        return await db.AuditLogs.AsNoTracking().SingleAsync();
    }

    [Fact]
    public async Task Trim_does_not_delete_rows_without_a_successful_backup()
    {
        await using var db = Context(nameof(Trim_does_not_delete_rows_without_a_successful_backup));
        await SeedRowAsync(db);

        var clock = new FixedClock();
        var settings = new SettingsService(db);
        await settings.SetAsync(AuditRetentionService.EnabledKey, "true");
        await settings.SetAsync(AuditRetentionService.MonthsKey, "0");

        var service = new AuditRetentionService(db, settings, clock, new AuditWriter(db, new Manager(), clock));
        var result = await service.RunAfterBackupAsync();

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().BeEmpty("من غير نسخة احتياطية ناجحة مفيش تقليم");
        (await db.AuditLogs.CountAsync()).Should().Be(1, "الصفوف مااتمسحتش");
    }

    [Fact]
    public async Task An_existing_audit_row_cannot_be_edited()
    {
        await using var db = Context(nameof(An_existing_audit_row_cannot_be_edited));
        var row = await SeedRowAsync(db);

        var tracked = await db.AuditLogs.FirstAsync(a => a.Id == row.Id);
        tracked.Reason = "محاولة تعديل";

        var act = () => db.SaveChanges();

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*سجل التدقيق إضافة بس*");
    }

    [Fact]
    public async Task An_audit_row_cannot_be_deleted_from_the_app()
    {
        await using var db = Context(nameof(An_audit_row_cannot_be_deleted_from_the_app));
        var row = await SeedRowAsync(db);

        db.AuditLogs.Remove(await db.AuditLogs.FirstAsync(a => a.Id == row.Id));

        var act = () => db.SaveChanges();

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*سياسة الاحتفاظ*");
    }

    [Fact]
    public async Task Only_the_retention_policy_can_delete_after_archiving()
    {
        await using var db = Context(nameof(Only_the_retention_policy_can_delete_after_archiving));
        var row = await SeedRowAsync(db);

        db.AllowAuditTrim = true;
        db.AuditLogs.Remove(await db.AuditLogs.FirstAsync(a => a.Id == row.Id));
        await db.SaveChangesAsync();
        db.AllowAuditTrim = false;

        (await db.AuditLogs.CountAsync()).Should().Be(0, "سياسة الاحتفاظ ليها وحدها حق الحذف بعد الأرشفة");
    }
}
