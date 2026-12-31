using System;
using System.Threading.Tasks;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// كشف حساب المورد: الرصيد والأعمار لازم يقروا نفس الحقيقة. مورد عنده ١٢٬٦٥٠ جنيه
/// ورصيده جاي من غير فواتير (افتتاحي أو إدخال يدوي) كان الكشف بيعرض الرصيد ١٢٬٦٥٠
/// وكل خانة عمرها صفر على نفس السطر — رقمين متناقضين في سطر واحد.
/// </summary>
public sealed class SupplierStatementAgingTests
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

    private sealed class FixedClock : IClock
    {
        public DateTime UtcNow { get; } = new(2026, 6, 15, 9, 0, 0, DateTimeKind.Utc);
        public DateOnly Today { get; } = new(2026, 6, 15);
    }

    private static AppDbContext Context(string name) =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(name).Options,
            new PermissionEnforcer(new AllowAllUser()));

    private static PurchasesQueryService Service(AppDbContext db) => new(db, new FixedClock());

    [Fact]
    public async Task Balance_without_bills_shows_in_the_current_bucket_not_as_zero()
    {
        await using var db = Context(nameof(Balance_without_bills_shows_in_the_current_bucket_not_as_zero));
        var supplier = new Supplier { Code = "S-1", Name = "مورد برصيد افتتاحي", Balance = 12650m };
        db.Suppliers.Add(supplier);
        await db.SaveChangesAsync();

        var statement = await Service(db).SupplierStatementAsync(supplier.Id);

        statement.Balance.Should().Be(12650m);
        statement.Aging.Current.Should().Be(12650m,
            "الرصيد مالوش فواتير، فلازم يبان في الخانة الجارية — مش صفر");
        statement.Aging.Total.Should().Be(12650m, "مجموع الأعمار لازم يساوي الرصيد");
    }

    [Fact]
    public async Task An_open_bill_is_not_counted_twice()
    {
        await using var db = Context(nameof(An_open_bill_is_not_counted_twice));
        var supplier = new Supplier { Code = "S-2", Name = "مورد بفاتورة", Balance = 5000m };
        db.Suppliers.Add(supplier);
        await db.SaveChangesAsync();
        db.SupplierBills.Add(new SupplierBill
        {
            BillNumber = "SB-1", SupplierId = supplier.Id, BillDate = new DateOnly(2026, 6, 10),
            DueDate = new DateOnly(2026, 7, 10), Total = 5000m, PaidAmount = 0m, Status = "posted"
        });
        await db.SaveChangesAsync();

        var statement = await Service(db).SupplierStatementAsync(supplier.Id);

        statement.Aging.Current.Should().Be(5000m, "الفاتورة المفتوحة بتتحسب مرة واحدة بس");
        statement.Aging.Total.Should().Be(5000m);
    }

    [Fact]
    public async Task The_unbilled_part_of_the_balance_is_added_to_the_billed_part()
    {
        await using var db = Context(nameof(The_unbilled_part_of_the_balance_is_added_to_the_billed_part));
        var supplier = new Supplier { Code = "S-3", Name = "مورد مختلط", Balance = 8000m };
        db.Suppliers.Add(supplier);
        await db.SaveChangesAsync();
        db.SupplierBills.Add(new SupplierBill
        {
            BillNumber = "SB-2", SupplierId = supplier.Id, BillDate = new DateOnly(2026, 6, 1),
            DueDate = new DateOnly(2026, 7, 1), Total = 5000m, PaidAmount = 0m, Status = "posted"
        });
        await db.SaveChangesAsync();

        var statement = await Service(db).SupplierStatementAsync(supplier.Id);

        statement.Aging.Current.Should().Be(8000m, "٥٠٠٠ فاتورة + ٣٠٠٠ رصيد من غير فاتورة");
        statement.Aging.Total.Should().Be(8000m, "الأعمار لازم تطابق الرصيد المعروض على نفس السطر");
    }
}
