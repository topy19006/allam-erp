using System.Globalization;
using AllamErp.Infrastructure.Reporting;
using FluentAssertions;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// سقف الطباعة: تقرير كبير بيتطبع ملخص + أول صفوف، والباقي بيتكتب في سطر واضح
/// «الباقي كذا صف — استخدم التصدير إلى Excel». التقرير الصغير مابيتلمسش خالص.
/// </summary>
public sealed class PrintCeilingTests
{
    private static ExportSection Section(string title, int rows, int columns = 3)
    {
        var cols = Enumerable.Range(1, columns)
            .Select(i => new ExportColumn($"عمود {i}", 1f, i == columns))
            .ToList();
        var data = Enumerable.Range(1, rows)
            .Select(i => (IReadOnlyList<string>)Enumerable.Range(1, columns).Select(c => $"{c}-{i}").ToList())
            .ToList();
        var summary = Enumerable.Range(1, columns).Select(c => c == 1 ? "الإجمالي" : "0").ToList();
        return new ExportSection(title, cols, data, summary);
    }

    [Fact]
    public void صغير_جوه_الحد_مابيتقصّش_ومفيش_تنبيه()
    {
        var sections = new[] { Section("مبيعات", 400) };

        var plan = PrintCeiling.Plan(sections);

        plan.IsCapped.Should().BeFalse();
        plan.TotalRows.Should().Be(400);
        plan.KeptRows.Should().Be(400);
        plan.Notice.Should().BeNull();
        plan.PrintableSections.Single().Rows.Should().HaveCount(400);
    }

    [Fact]
    public void ثلاثين_ألف_صف_بيتطبع_أول_٥٠٠_والباقي_بيتكتب_في_سطر()
    {
        var sections = new[] { Section("حركة المخزن", 30_000) };

        var plan = PrintCeiling.Plan(sections);

        plan.IsCapped.Should().BeTrue();
        plan.TotalRows.Should().Be(30_000);
        plan.KeptRows.Should().Be(PrintCeiling.DefaultMaxRows);
        plan.OmittedRows.Should().Be(30_000 - PrintCeiling.DefaultMaxRows);
        plan.PrintableSections.Single().Rows.Should().HaveCount(PrintCeiling.DefaultMaxRows);

        var notice = plan.Notice;
        notice.Should().NotBeNull();
        notice.Should().Contain("Excel");
        notice.Should().Contain(plan.OmittedRows.ToString("N0", CultureInfo.CurrentCulture));
        notice.Should().Contain("الباقي");
    }

    [Fact]
    public void الإجماليات_بتفضل_مع_القسم_المقصوص()
    {
        var original = Section("مبيعات", 5_000);

        var plan = PrintCeiling.Plan(new[] { original });

        var printed = plan.PrintableSections.Single();
        printed.Summary.Should().BeEquivalentTo(original.Summary);
        printed.Columns.Should().BeEquivalentTo(original.Columns);
        printed.Rows.Should().HaveCount(PrintCeiling.DefaultMaxRows);
    }

    [Fact]
    public void السقف_بيتوزّع_بالتساوي_على_الأقسام()
    {
        var sections = new[]
        {
            Section("أ", 10_000),
            Section("ب", 10_000),
            Section("ج", 10_000)
        };

        var plan = PrintCeiling.Plan(sections);

        plan.KeptRows.Should().Be(PrintCeiling.DefaultMaxRows);
        plan.PrintableSections.Should().OnlyContain(section => section.Rows.Count <= PrintCeiling.DefaultMaxRows / 3 + 1);
        plan.PrintableSections.Should().OnlyContain(section => section.Rows.Count > 0);
    }

    [Fact]
    public void القسم_الصغير_بياخد_صفوفه_كلها_والفاضي_مابيتأثرش()
    {
        var sections = new[]
        {
            Section("صغير", 3),
            Section("كبير", 9_000),
            new ExportSection("فاضي", new[] { new ExportColumn("الحالة", 1f) }, Array.Empty<IReadOnlyList<string>>(), Array.Empty<string>())
        };

        var plan = PrintCeiling.Plan(sections);

        plan.PrintableSections[0].Rows.Should().HaveCount(3);
        plan.PrintableSections[2].Rows.Should().BeEmpty();
        plan.KeptRows.Should().Be(PrintCeiling.DefaultMaxRows);
    }

    [Fact]
    public void من_غير_سقف_الصفوف_كلها_بتتطبع()
    {
        var sections = new[] { Section("كبير", 2_000) };

        var plan = PrintCeiling.Plan(sections, int.MaxValue);

        plan.IsCapped.Should().BeFalse();
        plan.PrintableSections.Single().Rows.Should().HaveCount(2_000);
    }

    [Fact]
    public void سطر_القسم_المقصوص_بيقول_الباقي_وفين_الصفوف()
    {
        var text = PrintCeiling.SectionNoticeText(500, 30_000);

        text.Should().Contain("Excel");
        text.Should().Contain(29_500.ToString("N0", CultureInfo.CurrentCulture));
    }

    [Fact]
    public void تقدير_الصفحات_بيتحسب_من_هندسة_الورقة_مش_من_رقم_ثابت()
    {
        // تقرير ٢٠٠٠ صف و٣ أعمدة على ورق طولي: خلية ٨ نقط، ~٣٣ صف في الصفحة، يعني ~٦١ صفحة.
        // الرقم ده متأكد منه من PDF حقيقي في اختبار الطباعة (PrintCeilingPdfTests).
        var plan = PrintCeiling.Plan(new[] { Section("حركة المخزن", 2_000) }, int.MaxValue);
        plan.EstimatedPages.Should().BeInRange(60, 62);

        // نفس عدد الصفوف بتقرير عريض (١٢ عمود): الخط بيصغر والورق يقلب عرضي،
        // فعدد الصفوف في الصفحة بيتغير — وده اللي بيثبت إن الرقم محسوب مش ثابت.
        var wide = PrintCeiling.Plan(new[] { Section("حركة المخزن", 2_000, columns: 12) }, int.MaxValue);
        wide.EstimatedPages.Should().NotBe(plan.EstimatedPages);
    }

    [Fact]
    public void سطر_التنبيه_بيقول_رقم_الصفحات_المحسوب()
    {
        var plan = PrintCeiling.Plan(new[] { Section("حركة المخزن", 2_000) });

        plan.IsCapped.Should().BeTrue();
        plan.Notice.Should().Contain(plan.EstimatedPages.ToString("N0", CultureInfo.CurrentCulture));
    }
}
