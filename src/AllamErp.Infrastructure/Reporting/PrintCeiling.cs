using System.Globalization;

namespace AllamErp.Infrastructure.Reporting;

/// <summary>قسم جوه خطة الطباعة: القسم نفسه، وعدد صفوفه الأصلي، وعدد الصفوف اللي هتتطبع منه.</summary>
public sealed record PrintSection(ExportSection Section, int TotalRows, int KeptRows)
{
    public int OmittedRows => Math.Max(0, TotalRows - KeptRows);

    public bool IsTrimmed => OmittedRows > 0;
}

/// <summary>
/// خطة الطباعة: الأقسام اللي هتتطبع، وإجمالي الصفوف، والمطبوع منها، والمتروك للـExcel.
/// </summary>
public sealed record PrintPlan(IReadOnlyList<PrintSection> Sections, int TotalRows, int KeptRows)
{
    public int OmittedRows => Math.Max(0, TotalRows - KeptRows);

    public bool IsCapped => OmittedRows > 0;

    /// <summary>تقدير عدد الصفحات — بيتحسب من إجمالي الصفوف عشان التحذير يبقى رقم مفهوم.</summary>
    public int EstimatedPages => PrintCeiling.EstimatePages(TotalRows);

    /// <summary>الأقسام جاهزة للمصدّر: الصفوف الزيادة اتشالت والإجماليات فضلت في مكانها.</summary>
    public IReadOnlyList<ExportSection> PrintableSections =>
        Sections.Select(section => section.Section).ToList();

    /// <summary>سطر التنبيه اللي بيتطبع فوق التقرير — null لو التقرير جوه الحد.</summary>
    public string? Notice => IsCapped ? PrintCeiling.NoticeText(this) : null;
}

/// <summary>
/// سقف الطباعة: تقرير بآلاف الصفوف بيطلع مئات صفحات PDF — ورق وحبر على الفاضي، ومحدش بيقراه.
/// القاعدة: لو التقرير أكبر من <see cref="DefaultMaxRows"/> صف، الـPDF بيتطبع ملخص كل قسم
/// وأول صفوف منه، وتحته سطر واضح «الباقي كذا صف — استخدم التصدير إلى Excel».
/// التصدير إلى Excel مابيتلمسش: بيفضل بياخد كل الصفوف زي ما هو.
/// </summary>
public static class PrintCeiling
{
    /// <summary>أقصى عدد صفوف في ملف PDF واحد. فوقه التقرير بيتطبع ملخص + أول الصفوف.</summary>
    public const int DefaultMaxRows = 500;

    /// <summary>متوسط صفوف الصفحة في التقارير العريضة — تقدير للتحذير بس، مش حساب دقيق.</summary>
    public const int RowsPerPage = 30;

    public static int EstimatePages(int rows) =>
        rows <= 0 ? 0 : (int)Math.Ceiling(rows / (double)RowsPerPage);

    /// <summary>
    /// بيوزّع سقف الصفوف على أقسام التقرير بالتساوي: كل قسم بياخد نصيبه من أول صفوفه،
    /// وإجماليات القسم (Summary) بتفضل زي ما هي عشان الملخص يبقى كامل.
    /// </summary>
    public static PrintPlan Plan(IReadOnlyList<ExportSection> sections, int maxRows = DefaultMaxRows)
    {
        var totalRows = sections.Sum(section => section.Rows.Count);
        var keep = new int[sections.Count];

        if (maxRows <= 0 || totalRows <= maxRows)
        {
            for (var i = 0; i < sections.Count; i++) keep[i] = sections[i].Rows.Count;
            return Build(sections, keep, totalRows);
        }

        // توزيع عادل: بنلف على الأقسام اللي لسه فيها صفوف، كل لفة بتدي كل قسم نصيب متساوي
        // من اللي فاضل، والقسم اللي صفوفه أقل من نصيبه بيسيب الباقي للأقسام التانية.
        var budget = maxRows;
        var open = Enumerable.Range(0, sections.Count).Where(i => sections[i].Rows.Count > 0).ToList();
        while (budget > 0 && open.Count > 0)
        {
            var share = Math.Max(1, budget / open.Count);
            var progressed = false;
            foreach (var index in open.ToList())
            {
                if (budget == 0) break;

                var room = sections[index].Rows.Count - keep[index];
                var take = Math.Min(Math.Min(share, room), budget);
                keep[index] += take;
                budget -= take;
                if (take > 0) progressed = true;
                if (keep[index] >= sections[index].Rows.Count) open.Remove(index);
            }

            if (!progressed) break;
        }

        return Build(sections, keep, totalRows);
    }

    private static PrintPlan Build(IReadOnlyList<ExportSection> sections, IReadOnlyList<int> keep, int totalRows)
    {
        var plan = new List<PrintSection>(sections.Count);
        for (var i = 0; i < sections.Count; i++)
        {
            var section = sections[i];
            var kept = Math.Clamp(keep[i], 0, section.Rows.Count);
            if (kept >= section.Rows.Count)
            {
                plan.Add(new PrintSection(section, section.Rows.Count, section.Rows.Count));
                continue;
            }

            var trimmed = new ExportSection(section.Title, section.Columns,
                section.Rows.Take(kept).ToList(), section.Summary);
            plan.Add(new PrintSection(trimmed, section.Rows.Count, kept));
        }

        return new PrintPlan(plan, totalRows, plan.Sum(section => section.KeptRows));
    }

    /// <summary>سطر التنبيه اللي بيتطبع فوق التقرير المختصر.</summary>
    public static string NoticeText(PrintPlan plan)
    {
        var culture = CultureInfo.CurrentCulture;
        var total = plan.TotalRows.ToString("N0", culture);
        var pages = plan.EstimatedPages.ToString("N0", culture);
        var kept = plan.KeptRows.ToString("N0", culture);
        var rest = plan.OmittedRows.ToString("N0", culture);

        return $"التقرير كبير: {total} صف — حوالي {pages} صفحة لو اطبع كامل. " +
               $"اتطبع ملخص كل قسم وأول {kept} صف. " +
               $"الباقي {rest} صف — استخدم التصدير إلى Excel عشان تلاقي كل الصفوف.";
    }

    /// <summary>سطر صغير تحت كل جدول اتقصّ: كام صف اتطبع وكام فاضل.</summary>
    public static string SectionNoticeText(int keptRows, int totalRows)
    {
        var culture = CultureInfo.CurrentCulture;
        var kept = keptRows.ToString("N0", culture);
        var total = totalRows.ToString("N0", culture);
        var rest = Math.Max(0, totalRows - keptRows).ToString("N0", culture);
        return $"اتطبع أول {kept} صف من {total} — الباقي {rest} صف. استخدم التصدير إلى Excel للباقي.";
    }
}
