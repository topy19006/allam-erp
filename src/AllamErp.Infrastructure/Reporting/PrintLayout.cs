using QuestPDF.Helpers;

namespace AllamErp.Infrastructure.Reporting;

/// <summary>
/// هندسة صفحة الطباعة: عدد الصفحات بيتحسب من مساحة الورق وارتفاع الصف الفعلي،
/// مش من رقم ثابت. لو الخط أو الهامش أو عدد الأعمدة أو حجم الورق اتغير، الرقم بيتغير معاهم.
/// الأرقام اللي هنا هي نفسها اللي الراسم بيستخدمها في <see cref="ReportExporter.Pdf"/>،
/// واختبار الطباعة بيقارن التقدير بعدد صفحات PDF حقيقي (±١ صفحة) — فأي فرق بيبان فورًا.
/// </summary>
public static class PrintLayout
{
    /// <summary>
    /// معامل ارتفاع السطر للخط العربي في QuestPDF. مقيس من PDF حقيقي:
    /// خلية بحجم ٨ نقطة طلعت مسافة ١٩.٦٢ نقطة بين الصفوف (١٣.٢٢ سطر + ٦ حشو + ٠.٤ خط).
    /// </summary>
    public const float LineHeight = 1.65f;

    // هوامش الصفحة: عرضي ١٨، طولي ٢٤ (نفس اللي في ReportExporter.Pdf).
    public const float LandscapeMargin = 18f;
    public const float PortraitMargin = 24f;
    public const float ContentPadding = 8f;
    public const float FooterHeight = 14f;

    // خلية الصف العادي.
    public const float CellPaddingVertical = 3f;
    public const float CellBorder = 0.4f;

    // خلية رأس الجدول (بتتكرر في أول كل صفحة).
    public const float HeaderCellPaddingVertical = 4f;
    public const float HeaderCellBorder = 1f;

    // صندوق التنبيه اللي فوق التقرير المختصر.
    public const float NoticeFontSize = 9f;
    public const float NoticePadding = 8f;
    public const float NoticeBorder = 0.8f;

    /// <summary>المسافة اللي الكولم بين الأقسام (وبين التنبيه وأول جدول).</summary>
    public const float SectionSpacing = 12f;

    // بلوك الترويسة: اسم الشركة ١٧، العنوان/الضريبي/التليفون ٨، عنوان التقرير ١٢، الفترة ٨.
    public const float HeaderNameSize = 17f;
    public const float HeaderMetaSize = 8f;
    public const float HeaderTitleSize = 12f;
    /// <summary>٥ قبل عنوان التقرير + ٦ قبل الخط الفاصل + ١ للخط نفسه.</summary>
    public const float HeaderPadding = 12f;

    /// <summary>الجداول العريضة (أكتر من ٦ أعمدة) تتطبع أفقي — نفس قاعدة الراسم.</summary>
    public static bool IsLandscape(int widestColumns) => widestColumns > 6;

    /// <summary>حجم خط التقرير: بيصغر كل ما الأعمدة تزيد عشان الجدول يدخل في الصفحة.</summary>
    public static float BodyFontSize(int widestColumns) =>
        widestColumns >= 11 ? 7.5f : widestColumns >= 9 ? 8f : 9f;

    public static float CellFontSize(float bodyFontSize) => Math.Max(6.5f, bodyFontSize - 1f);

    /// <summary>ارتفاع صف البيانات الواحد بالنقاط.</summary>
    public static float RowHeight(float cellFontSize) =>
        cellFontSize * LineHeight + 2 * CellPaddingVertical + CellBorder;

    /// <summary>ارتفاع صف رأس الجدول بالنقاط.</summary>
    public static float HeaderRowHeight(float cellFontSize) =>
        cellFontSize * LineHeight + 2 * HeaderCellPaddingVertical + HeaderCellBorder;

    /// <summary>
    /// ارتفاع بلوك الترويسة: اسم الشركة + سطور العنوان/الضريبي/التليفون اللي بتتطبع فعلاً
    /// (الضريبي والتليفون بيتخطوا لو فاضيين) + عنوان التقرير + الفترة.
    /// </summary>
    public static float HeaderHeight(ExportHeader? company = null)
    {
        var metaLines = 1; // العنوان بيتطبع دايماً
        if (!string.IsNullOrWhiteSpace(company?.TaxNumber)) metaLines++;
        if (!string.IsNullOrWhiteSpace(company?.Phone)) metaLines++;
        return (HeaderNameSize + metaLines * HeaderMetaSize + HeaderTitleSize + HeaderMetaSize) * LineHeight
               + HeaderPadding;
    }

    /// <summary>ارتفاع الورقة بالنقاط في الاتجاه المستخدم.</summary>
    public static float PageHeight(bool landscape) => landscape ? PageSizes.A4.Width : PageSizes.A4.Height;

    /// <summary>
    /// عدد صفوف البيانات اللي بتدخل في صفحة واحدة: المساحة المتاحة بعد الهوامش والترويسة
    /// والفوتر ورأس الجدول (والتنبيه في أول صفحة لو التقرير مختصر) ÷ ارتفاع الصف.
    /// </summary>
    public static int RowsPerPage(int widestColumns, bool landscape, bool firstPage, bool notice,
        ExportHeader? company = null)
    {
        var cell = CellFontSize(BodyFontSize(widestColumns));
        var available = PageHeight(landscape)
                        - 2 * (landscape ? LandscapeMargin : PortraitMargin)
                        - HeaderHeight(company)
                        - 2 * ContentPadding
                        - FooterHeight
                        - HeaderRowHeight(cell);

        // التنبيه بيتطبع مرة واحدة فوق التقرير، فبيوكل صفوف من الصفحة الأولى بس.
        if (firstPage && notice)
            available -= NoticeFontSize * LineHeight + 2 * NoticePadding + 2 * NoticeBorder + SectionSpacing;

        if (available <= 0) return 1;
        return Math.Max(1, (int)Math.Floor(available / RowHeight(cell)));
    }

    /// <summary>
    /// تقدير عدد صفحات التقرير لو اطبع كامل. <paramref name="summaryRows"/> هو صف الإجمالي
    /// اللي بيتطبع آخر كل جدول (بيفضل لوحده على صفحة لو مالقاش مكان).
    /// </summary>
    public static int EstimatePages(int rows, int widestColumns = 0, bool? landscape = null,
        int summaryRows = 1, bool notice = false, ExportHeader? company = null)
    {
        if (rows <= 0) return 0;

        var wide = landscape ?? IsLandscape(widestColumns);
        var first = RowsPerPage(widestColumns, wide, firstPage: true, notice: notice, company);
        var next = RowsPerPage(widestColumns, wide, firstPage: false, notice: false, company);

        var slots = rows + Math.Max(0, summaryRows);
        if (slots <= first) return 1;
        return 1 + (int)Math.Ceiling((slots - first) / (double)next);
    }
}
