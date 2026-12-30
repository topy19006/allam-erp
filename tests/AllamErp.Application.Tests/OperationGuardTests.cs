using System;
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
/// الخدمات اللي بتكتب قيود وحركات محاسبية (تسوية بنك، شيكات) لازم ترفض مستخدم مش عنده
/// صلاحية حسابات — حتى لو ناداها مباشرة، مش من الشاشة.
/// </summary>
public sealed class OperationGuardTests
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
    public async Task Sales_user_cannot_write_bank_reconciliation_entries()
    {
        var user = new SalesOnlyUser();
        await using var db = Context(nameof(Sales_user_cannot_write_bank_reconciliation_entries), user);

        // الـposting مش محتاجينه: الفحص لازم يمنع قبل أي شغل.
        var service = new BankReconciliationService(db, null!, new NoAudit(), user, new FixedClock());

        (await service.CreateAsync("1101", new DateOnly(2026, 12, 30), 1000m)).Error.Code
            .Should().Be("recon.permission");
        (await service.ImportLinesAsync(1, Array.Empty<StatementLineInput>())).Error.Code
            .Should().Be("recon.permission");
        (await service.AutoMatchAsync(1)).Error.Code.Should().Be("recon.permission");
        (await service.ToggleMatchAsync(1, null)).Error.Code.Should().Be("recon.permission");
        (await service.PostDifferenceAsync(1, new DateOnly(2026, 12, 30))).Error.Code.Should().Be("recon.permission");
        (await service.CloseAsync(1)).Error.Code.Should().Be("recon.permission");

        (await db.BankReconciliations.CountAsync()).Should().Be(0, "مفيش تسوية اتكتبت");
        (await db.BankStatementLines.CountAsync()).Should().Be(0, "مفيش حركة بنك اتكتبت");
    }

    [Fact]
    public async Task Sales_user_cannot_register_or_change_a_cheque()
    {
        var user = new SalesOnlyUser();
        await using var db = Context(nameof(Sales_user_cannot_register_or_change_a_cheque), user);

        var service = new ChequeService(db, null!, new NoAudit(), user, new FixedClock());

        (await service.RegisterAsync("123456", "in", "بنك مصر",
            new DateOnly(2027, 1, 15), 5000m, null, null, null, null)).Error.Code.Should().Be("cheque.permission");

        (await service.ChangeStatusAsync(1, ChequeStatus.Collected, new DateOnly(2026, 12, 30))).Error.Code
            .Should().Be("cheque.permission");

        (await db.Cheques.CountAsync()).Should().Be(0, "مفيش شيك اتسجل");
    }
}
