using AllamErp.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;
using Xunit.Abstractions;

namespace AllamErp.Application.Tests;

/// <summary>
/// الأشكال اللي بتترجم على SQLite بعد ما الأعمدة العشرية بقت عدد صحيح ×١٠^٤، والأشكال اللي لأ.
/// الهدف: أي حد يكتب استعلام على مبلغ يعرف من الاختبار ده الشكل الصح قبل ما يشوف
/// «could not be translated» في وقت التشغيل.
/// </summary>
public sealed class SqliteTranslationTests
{
    private readonly ITestOutputHelper _out;
    public SqliteTranslationTests(ITestOutputHelper output) => _out = output;

    private static AppDbContext NewDb() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseSqlite("Data Source=:memory:").Options);

    private void Translates(string name, Func<AppDbContext, string> build)
    {
        using var db = NewDb();
        var sql = build(db);
        _out.WriteLine($"{name}: {sql.Replace("\n", " ")}");
        sql.Should().NotBeNullOrWhiteSpace();
    }

    private void DoesNotTranslate(string name, Func<AppDbContext, string> build)
    {
        using var db = NewDb();
        var act = () => build(db);
        act.Should().Throw<InvalidOperationException>(
            "الشكل ده مش بيترجم على SQLite — لازم يتكتب بصيغة تانية ({0})", name);
    }

    [Fact]
    public void Money_shapes_that_translate()
    {
        Translates("طرح عمودين ثم مقارنة بصفر",
            db => db.Invoices.Where(i => i.Total - i.PaidAmount > 0).ToQueryString());
        Translates("مقارنة عمودين مباشرة",
            db => db.Invoices.Where(i => i.Total > i.PaidAmount).ToQueryString());
        Translates("مقارنة عمود بثابت",
            db => db.Invoices.Where(i => i.Total > 0m).ToQueryString());
        Translates("طرح جوه Join",
            db => db.Customers.Join(db.Invoices, c => c.Id, i => i.CustomerId,
                    (c, i) => new { c.Name, i.Total, i.PaidAmount })
                .Where(x => x.Total - x.PaidAmount > 0).ToQueryString());
        Translates("ضرب/جمع عمودين في Select",
            db => db.Invoices.Select(i => new { V = i.Total + i.VatAmount, P = i.Total * 2m }).ToQueryString());
        Translates("ترتيب على عمود مبلغ",
            db => db.Invoices.OrderByDescending(i => i.Total).ToQueryString());
        Translates("تاريخ + أيام ثم مقارنة",
            db => db.Invoices.Where(i => i.InvoiceDate.AddDays(30) < new DateOnly(2026, 1, 1)).ToQueryString());
    }

    [Fact]
    public void Constructor_inside_a_predicate_does_not_translate()
    {
        // ده الشكل اللي وقّع #426: كائن جديد جوه الشرط. الحل: احسب القيمة في Select وبعدين قارن.
        DoesNotTranslate("كائن جديد جوه الشرط",
            db => db.Invoices.Where(i => new DateTime(i.InvoiceDate.Year, 1, 1) < DateTime.Today).ToQueryString());
    }

    [Fact]
    public void Project_then_filter_is_the_replacement_for_the_constructor_shape()
    {
        Translates("احسب في Select ثم قارن",
            db => db.Invoices
                .Select(i => new { i.Id, Due = i.DueDate ?? i.InvoiceDate.AddDays(30) })
                .Where(x => x.Due < new DateOnly(2026, 1, 1))
                .ToQueryString());
    }
}
