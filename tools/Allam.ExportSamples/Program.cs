using AllamErp.Infrastructure.Reporting;

var outDir = args.Length > 0 ? args[0] : "export-samples";
Directory.CreateDirectory(outDir);

var columns = new[]
{
    new ExportColumn("رقم الفاتورة", 18),
    new ExportColumn("التاريخ", 14),
    new ExportColumn("العميل", 34),
    new ExportColumn("الصافي", 16, Numeric: true),
    new ExportColumn("الضريبة", 14, Numeric: true),
    new ExportColumn("الإجمالي", 18, Numeric: true),
    new ExportColumn("الحالة", 14)
};

string[,] data =
{
    { "SO-2086", "27/12/2026", "ورشة النور للملابس", "12,500.00", "1,750.00", "14,250.00", "مسددة" },
    { "SO-2085", "27/12/2026", "مؤسسة الأمل للطباعة", "8,400.00", "1,176.00", "9,576.00", "آجلة" },
    { "SO-2084", "26/12/2026", "شركة دلتا للتجارة", "23,900.00", "3,346.00", "27,246.00", "مسددة" },
    { "SO-2083", "26/12/2026", "مصنع الحرية", "5,150.00", "721.00", "5,871.00", "آجلة" },
    { "SO-2082", "25/12/2026", "ورشة السلام", "17,300.00", "2,422.00", "19,722.00", "مسددة" },
    { "SO-2081", "25/12/2026", "مكتبة المعارف", "3,700.00", "518.00", "4,218.00", "مسددة" },
    { "SO-2080", "24/12/2026", "شركة النيل للأقمشة", "31,200.00", "4,368.00", "35,568.00", "آجلة" },
    { "SO-2079", "24/12/2026", "ورشة الفتح", "6,800.00", "952.00", "7,752.00", "مسددة" }
};

var rows = new List<IReadOnlyList<string>>();
for (var i = 0; i < data.GetLength(0); i++)
    rows.Add(new[] { data[i, 0], data[i, 1], data[i, 2], data[i, 3], data[i, 4], data[i, 5], data[i, 6] });

var sections = new[]
{
    new ExportSection("فواتير البيع", columns, rows,
        new[] { "الإجمالي", "", "", "108,950.00", "15,253.00", "124,203.00", "" })
};

ReportExporter.CurrentUser = "محمد";
var header = new ExportHeader("علام تكستايل", "بلبيس - الشرقية", "512-345-678", "01001234567");
const string title = "فواتير البيع";
const string subtitle = "كل العملاء · 8 فواتير · من 01/12/2026 إلى 27/12/2026";

// شكل تاني: تقرير بقسمين (ملخص + تفصيل) — عشان نتأكد إن تعدد الأقسام بيطلع صح في التلات صيغ.
var multiSections = new[]
{
    sections[0],
    new ExportSection("حركة الخزينة", new[]
    {
        new ExportColumn("التاريخ", 14),
        new ExportColumn("البيان", 40),
        new ExportColumn("وارد", 14, Numeric: true),
        new ExportColumn("صادر", 14, Numeric: true),
        new ExportColumn("الرصيد", 16, Numeric: true)
    }, new List<IReadOnlyList<string>>
    {
        new[] { "24/12/2026", "تحصيل من شركة النيل للأقمشة", "35,568.00", "", "35,568.00" },
        new[] { "25/12/2026", "سداد مورد الأقمشة", "", "21,400.00", "14,168.00" },
        new[] { "27/12/2026", "تحصيل من ورشة النور", "14,250.00", "", "28,418.00" }
    }, new[] { "الإجمالي", "", "49,818.00", "21,400.00", "28,418.00" })
};

// شكل تالت: قائمة من غير إجماليات (جدول بيانات بس).
var plainSections = new[]
{
    new ExportSection("أصناف المخزون", new[]
    {
        new ExportColumn("الكود", 12),
        new ExportColumn("الصنف", 34),
        new ExportColumn("اللون", 12),
        new ExportColumn("المقاس", 10),
        new ExportColumn("الرصيد", 10, Numeric: true),
        new ExportColumn("سعر البيع", 12, Numeric: true)
    }, new List<IReadOnlyList<string>>
    {
        new[] { "TS-1001", "تيشيرت قطن رجالي", "أسود", "L", "240", "185.00" },
        new[] { "TS-1002", "تيشيرت قطن رجالي", "أبيض", "M", "180", "185.00" },
        new[] { "HD-2001", "هودي رجالي", "رمادي", "XL", "95", "420.00" },
        new[] { "PL-3001", "بنطلون جينز", "أزرق", "32", "60", "550.00" }
    }, Array.Empty<string>())
};

foreach (var (suffix, secs, name) in new[]
{
    ("-تقرير-بقسمين", multiSections, "تقرير شهري"),
    ("-قائمة-أصناف", plainSections, "أصناف المخزون")
})
{
    var t = name;
    var sub = "كل الفروع · ديسمبر 2026";
    ReportExporter.Excel(t, sub, secs, header, Path.Combine(outDir, t + suffix + ".xlsx"));
    ReportExporter.Pdf(t, sub, secs, header, Path.Combine(outDir, t + suffix + ".pdf"));
    ReportExporter.Word(t, sub, secs, header, Path.Combine(outDir, t + suffix + ".docx"));
}

var xlsx = ReportExporter.Excel(title, subtitle, sections, header, Path.Combine(outDir, "فواتير البيع.xlsx"));
var pdf = ReportExporter.Pdf(title, subtitle, sections, header, Path.Combine(outDir, "فواتير البيع.pdf"));
var docx = ReportExporter.Word(title, subtitle, sections, header, Path.Combine(outDir, "فواتير البيع.docx"));
Console.WriteLine(xlsx);
Console.WriteLine(pdf);
Console.WriteLine(docx);
