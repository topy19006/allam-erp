using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Reporting.Paper;
using AllamErp.Infrastructure.Security;
using AllamErp.Infrastructure.Services;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// مسار الفاتورة من الأول للآخر على نفس القاعدة: إنشاء من الخدمة اللي الشاشة بتنادي،
/// ترقيم، دفعة جزئية، أرقام التفاصيل اللي الشاشة بتقراها، الورق المطبوع، وكشف الحساب.
/// الخمسة لازم يتفقوا — أي رقم مختلف بينهم معناه محمد بيشوف رقم ويسلّم ورقة برقم تاني.
/// </summary>
public sealed class InvoiceFlowEndToEndTests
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

    private static async Task SeedChartAndYearAsync(AppDbContext db)
    {
        var chart = new (string Key, string Code, string Name, string Type, string Side)[]
        {
            (AccountKeys.Cash, "1110", "خزينة", "asset", "debit"),
            (AccountKeys.AccountsReceivable, "1210", "عملاء", "asset", "debit"),
            (AccountKeys.Inventory, "1310", "مخزون", "asset", "debit"),
            (AccountKeys.SalesRevenue, "4110", "مبيعات", "revenue", "credit"),
            (AccountKeys.OtherRevenue, "4120", "إيراد آخر", "revenue", "credit"),
            (AccountKeys.OutputVat, "4130", "ضريبة مخرجات", "liability", "credit"),
            (AccountKeys.InputVat, "1410", "ضريبة مدخلات", "asset", "debit"),
            (AccountKeys.CostOfGoodsSold, "5100", "تكلفة النشاط", "expense", "debit")
        };

        foreach (var row in chart)
        {
            db.Accounts.Add(new Account
            {
                Code = row.Code, Name = row.Name, AccountType = row.Type, NormalSide = row.Side, IsActive = true
            });
            db.AccountMappings.Add(new AccountMapping { MappingKey = row.Key, AccountCode = row.Code });
        }

        var year = new FiscalYear
        {
            YearCode = 2026, StartDate = new DateOnly(2026, 1, 1), EndDate = new DateOnly(2026, 12, 31),
            Status = FiscalStatus.Open
        };
        for (var month = 1; month <= 12; month++)
        {
            var start = new DateOnly(2026, month, 1);
            year.Periods.Add(new FiscalPeriod
            {
                PeriodNo = month,
                NameAr = start.ToString("MMMM", System.Globalization.CultureInfo.InvariantCulture),
                StartDate = start,
                EndDate = start.AddMonths(1).AddDays(-1),
                Status = FiscalStatus.Open
            });
        }

        db.FiscalYears.Add(year);
        await db.SaveChangesAsync();
    }

    private static SalesService Sales(AppDbContext db, IClock clock) =>
        new(db, new JournalPostingService(db, new DocumentSequenceService(db), clock),
            new DocumentSequenceService(db), new SettingsService(db), Writer(db), new Manager(), clock);

    [Fact]
    public async Task Invoice_flow_screen_paper_and_statement_agree()
    {
        var (db, connection) = await NewDbAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;
        await SeedChartAndYearAsync(db);

        var clock = new FixedClock();
        var customer = new Customer { Code = "C-FLOW", Name = "ورشة النور للملابس", PaymentTermsDays = 30 };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();

        var sales = Sales(db, clock);

        // ١) إنشاء فاتورة من نفس الخدمة اللي الشاشة بتنادي (بترقيمها الحقيقي).
        var created = await sales.CreateInvoiceAsync(new InvoiceRequest(customer.Id, clock.Today, null,
            new[] { new SalesLineRequest(1, null, "بند 1000 × 2 بضريبة 14%", 2m, 1000m, 0m, 14m) },
            DiscountKind.None, 0m, 0m, null));
        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : string.Empty);
        var invoice = created.Value;

        invoice.InvoiceNumber.Should().MatchRegex(new Regex(@"^INV-\d{4}-\d+$").ToString(),
            $"ترقيم الفاتورة لازم يكون INV-YYYY-NNNN، واللي طلع: {invoice.InvoiceNumber}");

        invoice.Total.Should().Be(2_280m, "٢٠٠٠ صافي + ٢٨٠ ضريبة");

        // ٢) دفعة جزئية: نص الإجمالي.
        var half = 1_140m;
        var paid = await sales.AddPaymentAsync(invoice.Id, half, clock.Today, "cash");
        paid.IsSuccess.Should().BeTrue(paid.IsFailure ? paid.Error.Message : string.Empty);

        // ٣) أرقام التفاصيل — اللي شاشة الفاتورة بتقرا منها.
        var detail = await sales.InvoiceDetailAsync(invoice.Id);
        detail.Should().NotBeNull();
        detail!.Total.Should().Be(2_280m);
        detail.Paid.Should().Be(half, "المدفوع بعد الدفعة الجزئية");
        detail.Remaining.Should().Be(2_280m - half, "المتبقي = الإجمالي − المدفوع");

        // ٤) الورق المطبوع — نفس الأرقام ونفس الكلمة.
        // الساعة نفسها اللي باقي التيست بيستخدمها: الورق بيقسم «جاري/متأخر» على تاريخ اليوم،
        // ولو أخد ساعة الجهاز كان هيحسب على يوم مختلف عن يوم الفاتورة والدفعة.
        var paper = await new PaperDataService(db, new PaperSettings(new SettingsService(db)), clock)
            .InvoiceAsync(invoice.Id);
        paper.Should().NotBeNull();
        paper!.Number.Should().Be(invoice.InvoiceNumber);
        paper.Total.Should().Be(detail.Total, "الإجمالي المطبوع = الإجمالي على الشاشة");
        paper.Paid.Should().Be(detail.Paid, "المدفوع المطبوع = المدفوع على الشاشة");
        (paper.Total - paper.Paid - paper.Credited).Should().Be(detail.Remaining,
            "المتبقي المطبوع = المتبقي على الشاشة");
        paper.Note.Should().Be("معلم مكتملة ومحصلة جزئيًا", "دفعة جزئية مش مسددة ومش في انتظار التحصيل");

        // ٥) كشف حساب العميل — الرصيد لازم يساوي المتبقي.
        var statement = await sales.StatementAsync("customer", customer.Id,
            new DateOnly(clock.Today.Year, clock.Today.Month, 1), clock.Today);
        statement.Should().NotBeNull();
        statement!.ClosingBalance.Should().Be(detail.Remaining,
            "رصيد العميل في الكشف = المتبقي على الفاتورة");
    }
}
