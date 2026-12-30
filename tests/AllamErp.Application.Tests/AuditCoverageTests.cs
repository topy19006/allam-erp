using System;
using System.IO;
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
/// سجل التدقيق للعمليات الحساسة: تغيير السعر، اعتماد المسير، إغلاق الفترة.
/// الاختبار بيتأكد إن الكتابة في السجل بتحمل المستخدم والوقت، وإن مفاتيح التدقيق
/// نفسها لسه موجودة في الخدمات (حارس على السورس ضد حذفها بالغلط في أي refactor).
/// </summary>
public sealed class AuditCoverageTests
{
    private sealed class FixedUser : ICurrentUser
    {
        public int? UserId => 7;
        public string? UserName => "auditor";
        public string? FullName => "مراجع";
        public string? RoleName => "مدير";
        public bool CanViewCost => true;
        public void SignIn(SessionUser user) { }
        public void SignOut() { }
        public bool HasPermission(string moduleKey, PermissionAction action) => true;
    }

    private static AppDbContext Context(string name) =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(name).Options,
            new PermissionEnforcer(new FixedUser()));

    [Fact]
    public async Task Audit_row_records_who_did_it_and_when()
    {
        await using var db = Context(nameof(Audit_row_records_who_did_it_and_when));
        var writer = new AuditWriter(db, new FixedUser(), new SystemClock());

        await writer.WriteAsync("price.update", "Item", "5",
            oldValueJson: "sale=100", newValueJson: "sale=120", reason: "زيادة خامات");

        var row = await db.AuditLogs.SingleAsync();
        row.UserId.Should().Be(7, "السجل لازم يقول مين عمل التغيير");
        row.Action.Should().Be("price.update");
        row.EntityName.Should().Be("Item");
        row.EntityId.Should().Be("5");
        row.OldValueJson.Should().Be("sale=100");
        row.NewValueJson.Should().Be("sale=120");
        row.Reason.Should().Be("زيادة خامات");
        row.At.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(2), "السجل لازم يقول امتى");
    }

    [Theory]
    [InlineData("PriceChangeService.cs", "price.update", "تغيير سعر بيع أو تكلفة صنف")]
    [InlineData("PayrollService.Draft.cs", "payroll.approve", "اعتماد مسير رواتب")]
    [InlineData("PeriodCloseService.cs", "period.close", "إغلاق فترة مالية")]
    public void Sensitive_actions_still_write_to_the_audit_log(string file, string auditKey, string what)
    {
        var path = Path.Combine(FindRepositoryRoot(), "src", "AllamErp.Application", "Services", file);
        File.Exists(path).Should().BeTrue($"{file} لازم يكون موجود");

        var text = File.ReadAllText(path);
        text.Should().Contain($"\"{auditKey}\"", $"«{what}» لازم تتسجل بمفتاح {auditKey}");
        text.Should().Contain("_audit.WriteAsync", $"{file} لازم يكتب في سجل التدقيق");
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "src", "AllamErp.Application")))
                return directory.FullName;
            directory = directory.Parent;
        }

        throw new InvalidOperationException("مش لاقي جذر الريبو من " + AppContext.BaseDirectory);
    }
}
