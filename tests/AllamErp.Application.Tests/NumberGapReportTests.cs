using System;
using System.Linq;
using System.Threading.Tasks;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Application.Services;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// تقرير فجوات الترقيم ما يطمّنش على حاجة مش فحصها. أي مستند برقم مش على شكل
/// «بادئة-سنة-رقم» بيتحسب في خانة «أرقام مش على النظام» ويظهر — مش يتشال في صمت.
/// </summary>
public sealed class NumberGapReportTests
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
        public DateTime UtcNow { get; } = new(2026, 12, 31, 9, 0, 0, DateTimeKind.Utc);
        public DateOnly Today { get; } = new(2026, 12, 31);
    }

    private static AppDbContext Context(string name) =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(name).Options,
            new PermissionEnforcer(new AllowAllUser()));

    private static NumberGapService Service(AppDbContext db) => new(db, new AllowAllUser(), new FixedClock());

    private static Invoice Invoice(string number) => new()
    {
        InvoiceNumber = number, CustomerId = 1, InvoiceDate = new DateOnly(2026, 5, 10),
        Status = InvoiceStatus.Issued, Subtotal = 100m, Total = 114m, VatAmount = 14m,
        Kind = "sale", FxRate = 1m, CurrencyCode = "EGP", DiscountKind = "none",
        CreatedAt = new DateTime(2026, 5, 10)
    };

    [Fact]
    public async Task Numbers_outside_the_system_are_counted_not_skipped()
    {
        await using var db = Context(nameof(Numbers_outside_the_system_are_counted_not_skipped));
        db.Invoices.AddRange(Invoice("INV-2026-0001"), Invoice("INV-2026-0003"), Invoice("SO-2087"),
            Invoice("SO-2086"), Invoice("INV-2025-0009"));
        await db.SaveChangesAsync();

        var report = await Service(db).ReportAsync(DocumentNumber.Invoice, 2026);

        report.Expected.Should().Be(3, "أعلى رقم على النظام في ٢٠٢٦ هو ٣");
        report.Found.Should().Be(2, "الموجود على النظام في ٢٠٢٦: ١ و٣");
        report.Gaps.Should().HaveCount(1, "الرقم ٢ ناقص");
        report.Gaps.Single().MissingNumber.Should().Be(2);

        report.OffSystemCount.Should().Be(2, "SO-2087 وSO-2086 مش على النظام — ما يتشالش في صمت");
        report.OffSystemSamples.Should().BeEquivalentTo(new[] { "SO-2086", "SO-2087" });
        report.HasOffSystem.Should().BeTrue();
        report.IsClean.Should().BeFalse("التقرير فيه أرقام مش فحصها، فمش نضيف");
    }

    [Fact]
    public async Task A_clean_sequence_with_no_off_system_numbers_is_clean()
    {
        await using var db = Context(nameof(A_clean_sequence_with_no_off_system_numbers_is_clean));
        db.Invoices.AddRange(Invoice("INV-2026-0001"), Invoice("INV-2026-0002"));
        await db.SaveChangesAsync();

        var report = await Service(db).ReportAsync(DocumentNumber.Invoice, 2026);

        report.IsClean.Should().BeTrue();
        report.OffSystemCount.Should().Be(0);
        report.Gaps.Should().BeEmpty();
    }

    [Fact]
    public async Task Documents_of_another_year_are_not_counted_as_off_system()
    {
        await using var db = Context(nameof(Documents_of_another_year_are_not_counted_as_off_system));
        db.Invoices.AddRange(Invoice("INV-2026-0001"), Invoice("INV-2025-0007"));
        await db.SaveChangesAsync();

        var report = await Service(db).ReportAsync(DocumentNumber.Invoice, 2026);

        report.OffSystemCount.Should().Be(0, "INV-2025-0007 على النظام — بس في سنة تانية");
        report.Found.Should().Be(1);
        report.IsClean.Should().BeTrue();
    }

    [Fact]
    public async Task A_type_that_cannot_be_checked_says_so_instead_of_looking_clean()
    {
        await using var db = Context(nameof(A_type_that_cannot_be_checked_says_so_instead_of_looking_clean));

        var report = await Service(db).ReportAsync(DocumentNumber.Expense, 2026);

        report.NotMeasured.Should().BeTrue();
        report.NotMeasuredReason.Should().NotBeNullOrWhiteSpace();
        report.IsClean.Should().BeFalse("النوع ده مش بيتفحص، فمش نضيف — التقرير بيقول الحقيقة");
    }

    [Theory]
    [InlineData("INV-2026-0001", true)]
    [InlineData("SO-2087", false)]
    [InlineData("JV-0001", false)]
    [InlineData("MI-OP-1042", false)]
    [InlineData("RV-DEMO-SO-2087", false)]
    [InlineData("INV-26-0001", false)]
    [InlineData("INV-2026-", false)]
    [InlineData("", false)]
    public void Parser_only_accepts_prefix_year_sequence(string number, bool expected)
    {
        NumberGapService.TryParseOnSystem(number, out _, out _).Should().Be(expected);
    }
}
