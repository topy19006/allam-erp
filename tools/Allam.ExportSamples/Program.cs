using AllamErp.Infrastructure.Reporting;
using QuestPDF.Infrastructure;

namespace Allam.ExportSamples;

/// <summary>
/// بيطلّع عيّنات حقيقية (Excel · PDF · Word) من نفس محرك التصدير اللي الشاشات بتنادي عليه
/// — بنفس الأعمدة وصف الإجماليات اللي في الشاشات المعدّلة. الغرض: تتراجع بالعين من الملف
/// نفسه، مش من الكود.
/// </summary>
public static class Program
{
    public static int Main(string[] args)
    {
        QuestPDF.Settings.License = LicenseType.Community;

        var outDir = args.Length > 0 ? args[0] : "export-samples";
        Directory.CreateDirectory(outDir);

        var header = new ExportHeader("علام تكستايل", "بلبيس - الشرقية", "512-345-678", "01001234567");
        var problems = new List<string>();

        void Write(string name, ExportSection section)
        {
            // صف الإجماليات لازم يكون على قد الأعمدة، وإلا بيطلع سطر طاير تحت الجدول.
            if (section.Summary.Count != 0 && section.Summary.Count != section.Columns.Count)
                problems.Add($"{name}: الإجمالي {section.Summary.Count} خلية مقابل {section.Columns.Count} عمود");

            var subtitle = "عيّنة تصدير — للمراجعة البصرية";
            ReportExporter.Excel(section.Title, subtitle, new[] { section }, header, Path.Combine(outDir, name + ".xlsx"));
            ReportExporter.Pdf(section.Title, subtitle, new[] { section }, header, Path.Combine(outDir, name + ".pdf"));
            ReportExporter.Word(section.Title, subtitle, new[] { section }, header, Path.Combine(outDir, name + ".docx"));
            Console.WriteLine($"{name}: {section.Columns.Count} عمود · {section.Rows.Count} صف · إجمالي {section.Summary.Count} خلية");
        }

        Write("01-vat-return", VatReturn());
        Write("02-general-ledger", GeneralLedger());
        Write("03-debt-aging", DebtAging());
        Write("04-customer-statement", CustomerStatement());
        Write("05-trial-balance", TrialBalance());

        if (problems.Count > 0)
        {
            Console.Error.WriteLine("صفوف إجماليات مش متحاذية:");
            foreach (var problem in problems) Console.Error.WriteLine(" - " + problem);
            return 1;
        }

        Console.WriteLine("تم — " + Path.GetFullPath(outDir));
        return 0;
    }

    private static IReadOnlyList<IReadOnlyList<string>> Rows(params string[][] rows) =>
        rows.Select(row => (IReadOnlyList<string>)row).ToList();

    /// <summary>الإقرار الضريبي: ٧ أعمدة، ٤ منها مبالغ — لازم تطلع أرقام بتتجمع في إكسل.</summary>
    private static ExportSection VatReturn()
    {
        var columns = new[]
        {
            new ExportColumn("الشهر", 1f), new ExportColumn("قاعدة المبيعات", 1.4f, true),
            new ExportColumn("ضريبة المخرجات", 1.4f, true), new ExportColumn("قاعدة المشتريات", 1.4f, true),
            new ExportColumn("ضريبة المدخلات", 1.4f, true), new ExportColumn("الصافي", 1.4f),
            new ExportColumn("مستندات (بيع/شراء)", 1.2f)
        };

        var rows = Rows(
            new[] { "يناير", "1,000,000.00", "150,000.00", "700,000.00", "105,000.00", "45,000.00", "12 / 7" },
            new[] { "فبراير", "1,250,000.00", "187,500.00", "800,000.00", "120,000.00", "67,500.00", "15 / 9" },
            new[] { "مارس", "900,000.00", "135,000.00", "650,000.00", "97,500.00", "37,500.00", "10 / 6" });

        var summary = new[] { string.Empty, string.Empty, "472,500.00", string.Empty, "322,500.00", "150,000.00", string.Empty };
        return new ExportSection("إقرار ضريبة القيمة المضافة 2027", columns, rows, summary);
    }

    /// <summary>دفتر الأستاذ: ٦ أعمدة، والإجماليات تحت أعمدتها.</summary>
    private static ExportSection GeneralLedger()
    {
        var columns = new[]
        {
            new ExportColumn("التاريخ", 1f), new ExportColumn("رقم القيد", 1.2f),
            new ExportColumn("البيان", 3f), new ExportColumn("مدين", 1.1f, true),
            new ExportColumn("دائن", 1.1f, true), new ExportColumn("الرصيد", 1.2f, true)
        };

        var rows = Rows(
            new[] { "05/01/2027", "JV-1001", "تحصيل من شركة النور", "0.00", "25,000.00", "35,000.00" },
            new[] { "12/01/2027", "JV-1002", "مصروف كهرباء", "4,500.00", "0.00", "30,500.00" },
            new[] { "20/01/2027", "JV-1003", "أوراق طباعة", "2,300.00", "0.00", "28,200.00" });

        var summary = new[] { string.Empty, string.Empty, "رصيد افتتاحي: 60,000.00", "6,800.00", "25,000.00", "28,200.00" };
        return new ExportSection("دفتر أستاذ — 1101 العملاء", columns, rows, summary);
    }

    /// <summary>أعمار الديون: ١١ عمود، وكل خانة تحت عمودها في صف الإجماليات.</summary>
    private static ExportSection DebtAging()
    {
        var columns = new[]
        {
            new ExportColumn("الكود", 0.9f), new ExportColumn("الاسم", 2.2f), new ExportColumn("الهاتف", 1.2f),
            new ExportColumn("الرصيد", 1.1f, true), new ExportColumn("حالي", 1f, true), new ExportColumn("1-30", 1f, true),
            new ExportColumn("31-60", 1f, true), new ExportColumn("61-90", 1f, true), new ExportColumn("+90", 1f, true),
            new ExportColumn("الإجمالي", 1.2f, true), new ExportColumn("أقدم خانة", 1.2f)
        };

        var rows = Rows(
            new[] { "C-001", "شركة النور للملابس", "01001234567", "120,000.00", "70,000.00", "30,000.00", "20,000.00", "0.00", "0.00", "120,000.00", "45" },
            new[] { "C-002", "مؤسسة الشرق", "01109876543", "45,500.00", "0.00", "0.00", "15,500.00", "30,000.00", "0.00", "45,500.00", "80" },
            new[] { "C-003", "ورشة الأمل", "01223344556", "12,300.00", "0.00", "0.00", "0.00", "0.00", "12,300.00", "12,300.00", "140" });

        var summary = new[]
        {
            string.Empty, "الإجمالي", string.Empty, string.Empty,
            "70,000.00", "30,000.00", "35,500.00", "30,000.00", "12,300.00", "177,800.00", string.Empty
        };
        return new ExportSection("أعمار ديون العملاء — منه متأخر: 107,800.00", columns, rows, summary);
    }

    /// <summary>كشف حساب عميل: «التاريخ» مش عمود رقمي، والإجماليات تحت مدين/دائن/الرصيد.</summary>
    private static ExportSection CustomerStatement()
    {
        var columns = new[]
        {
            new ExportColumn("التاريخ", 1f), new ExportColumn("المستند", 1.4f), new ExportColumn("النوع", 1f),
            new ExportColumn("مدين", 1.2f, true), new ExportColumn("دائن", 1.2f, true), new ExportColumn("الرصيد", 1.2f, true)
        };

        var rows = Rows(
            new[] { "01/01/2027", "SO-9999", "فاتورة", "120,000.00", "0.00", "120,000.00" },
            new[] { "10/01/2027", "RC-2201", "تحصيل", "0.00", "50,000.00", "70,000.00" },
            new[] { "18/01/2027", "CN-3301", "إشعار دائن", "0.00", "4,500.00", "65,500.00" });

        var summary = new[] { string.Empty, "الإجمالي", string.Empty, "120,000.00", "54,500.00", "65,500.00" };
        return new ExportSection("كشف حساب — شركة النور للملابس — 01001234567", columns, rows, summary);
    }

    /// <summary>ميزان المراجعة: «الرصيد» نص «1,234.00 مدين»، والتحقق في عمود الاسم.</summary>
    private static ExportSection TrialBalance()
    {
        var columns = new[]
        {
            new ExportColumn("كود الحساب", 0.9f), new ExportColumn("اسم الحساب", 2.4f),
            new ExportColumn("مدين", 1.2f, true), new ExportColumn("دائن", 1.2f, true),
            new ExportColumn("الرصيد", 1.4f)
        };

        var rows = Rows(
            new[] { "1101", "العملاء", "120,000.00", "0.00", "120,000.00 مدين" },
            new[] { "2101", "الموردون", "0.00", "72,350.00", "72,350.00 دائن" },
            new[] { "3101", "رأس المال", "0.00", "47,650.00", "47,650.00 دائن" });

        var summary = new[] { string.Empty, "الميزان متوازن", "120,000.00", "120,000.00", string.Empty };
        return new ExportSection("ميزان المراجعة", columns, rows, summary);
    }
}
