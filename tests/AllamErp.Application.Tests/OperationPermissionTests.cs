using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// الصلاحية على مستوى العملية مش الشاشة: موظف مبيعات (من غير صلاحية حسابات)
/// مايقدرش ينادي خدمة الحسابات ويرحّل قيد من ورا الشاشة.
/// </summary>
public sealed class OperationPermissionTests
{
    private sealed class SalesOnlyUser : ICurrentUser
    {
        public int? UserId => 2;
        public string? UserName => "sales";
        public string? FullName => "مندوب مبيعات";
        public string? RoleName => "مبيعات";
        public bool CanViewCost => false;
        public void SignIn(SessionUser user) { }
        public void SignOut() { }

        public bool HasPermission(string moduleKey, PermissionAction action) =>
            moduleKey == Modules.Sales && action is PermissionAction.View or PermissionAction.Create;
    }

    private sealed class FixedClock : IClock
    {
        public DateTime UtcNow => new(2026, 12, 30, 9, 0, 0, DateTimeKind.Utc);
        public DateOnly Today => DateOnly.FromDateTime(UtcNow);
    }

    private sealed class NoAudit : IAuditWriter
    {
        public Task WriteAsync(string action, string entityName, string? entityId, string? oldValueJson = null,
            string? newValueJson = null, string? reason = null, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public void Stage(string action, string entityName, string? entityId, string? oldValueJson = null,
            string? newValueJson = null, string? reason = null) { }
    }

    private static AppDbContext Context(string name, ICurrentUser user) =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(name).Options,
            new PermissionEnforcer(user));

    [Fact]
    public async Task Sales_user_cannot_post_opening_balances_through_the_service()
    {
        var user = new SalesOnlyUser();
        await using var db = Context(nameof(Sales_user_cannot_post_opening_balances_through_the_service), user);

        // الـposting مش بيتبني أصلاً: الفحص لازم يمنع قبل أي شغل.
        var service = new AccountingService(db, null!, new NoAudit(), user, new FixedClock());

        var result = await service.PostOpeningBalancesAsync(new DateOnly(2026, 12, 31), new List<JournalLineRequest>
        {
            new(1, 1000m, 0m),
            new(2, 0m, 1000m)
        });

        result.IsFailure.Should().BeTrue("مندوب المبيعات مش من حقه يرحّل أرصدة افتتاحية");
        result.Error.Code.Should().Be("opening.permission");
        (await db.JournalEntries.CountAsync()).Should().Be(0, "مفيش قيد اتكتب");
    }

    [Fact]
    public async Task Sales_user_cannot_close_a_fiscal_period()
    {
        var user = new SalesOnlyUser();
        await using var db = Context(nameof(Sales_user_cannot_close_a_fiscal_period), user);

        var service = new AccountingService(db, null!, new NoAudit(), user, new FixedClock());
        var result = await service.ClosePeriodAsync(1);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("period.permission");
    }
}
