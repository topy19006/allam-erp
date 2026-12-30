using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// الحذف الناعم مفروض من الموديل: كل كيان فيه IsDeleted بيتستثنى من كل استعلام،
/// واللي محتاج يشوفه بيطلبه بـIgnoreQueryFilters صريح.
/// الاختبارات دي بتمنع رجوع الفجوة اللي كانت بتخلي سجلات محذوفة تدخل في الأرصدة والتقارير.
/// </summary>
public sealed class SoftDeleteFilterTests
{
    private sealed class AllowAllUser : ICurrentUser
    {
        public int? UserId => 1;
        public string? UserName => "tester";
        public string? FullName => "مستخدم اختبار";
        public string? RoleName => "مدير";
        public bool CanViewCost => true;
        public void SignIn(SessionUser user) { }
        public void SignOut() { }
        public bool HasPermission(string moduleKey, PermissionAction action) => true;
    }

    private static AppDbContext Context(string name) =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(name).Options,
            new PermissionEnforcer(new AllowAllUser()));

    [Fact]
    public void Every_entity_with_IsDeleted_has_a_query_filter()
    {
        using var db = Context(nameof(Every_entity_with_IsDeleted_has_a_query_filter));

        var missing = db.Model.GetEntityTypes()
            .Where(type => type.ClrType.GetProperty("IsDeleted")?.PropertyType == typeof(bool))
            .Where(type => type.GetQueryFilter() is null)
            .Select(type => type.ClrType.Name)
            .OrderBy(name => name)
            .ToList();

        missing.Should().BeEmpty("أي كيان فيه IsDeleted من غير فلتر بيرجّع سجلات محذوفة في الأرصدة والتقارير");
    }

    [Fact]
    public async Task Soft_deleted_customer_is_hidden_unless_asked_for()
    {
        await using var db = Context(nameof(Soft_deleted_customer_is_hidden_unless_asked_for));

        db.Customers.Add(new Customer { Code = "C-DEL", Name = "عميل محذوف", IsDeleted = true });
        db.Customers.Add(new Customer { Code = "C-OK", Name = "عميل شغال" });
        await db.SaveChangesAsync();

        (await db.Customers.CountAsync()).Should().Be(1, "المحذوف ناعم مبيظهرش في أي استعلام عادي");
        (await db.Customers.IgnoreQueryFilters().CountAsync()).Should().Be(2);
    }

    [Fact]
    public async Task Soft_deleted_expense_is_hidden_unless_asked_for()
    {
        await using var db = Context(nameof(Soft_deleted_expense_is_hidden_unless_asked_for));

        db.Expenses.Add(new Expense { Amount = 100m, Category = "تشغيل", Status = "posted", IsDeleted = true });
        db.Expenses.Add(new Expense { Amount = 250m, Category = "تشغيل", Status = "posted" });
        await db.SaveChangesAsync();

        (await db.Expenses.CountAsync()).Should().Be(1);
        (await db.Expenses.SumAsync(e => e.Amount)).Should().Be(250m, "المصروف المحذوف ميدخلش في أي إجمالي");
        (await db.Expenses.IgnoreQueryFilters().SumAsync(e => e.Amount)).Should().Be(350m);
    }
}
