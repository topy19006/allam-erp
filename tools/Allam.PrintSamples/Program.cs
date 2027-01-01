using AllamErp.Infrastructure.Reporting;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;

// عيّنات طباعة حقيقية للمراجعة البصرية: كل مولّد بيتنادي ببيانات تجريبية ثابتة
// (نفس بيانات الشاشة) وبيطلع PDF في مجلد samples/ — الـworkflow بيرفعهم كـartifact.
QuestPDF.Settings.License = LicenseType.Community;

var outDir = args.Length > 0 ? args[0] : "samples";
Directory.CreateDirectory(outDir);

var company = new CompanyHeader("علام تكستايل", "بلبيس - الشرقية", "512-345-678", "01001234567");
var today = new DateOnly(2026, 12, 30);

void Save(string fileName, IDocument document)
{
    var path = Path.Combine(outDir, fileName);
    document.GeneratePdf(path);
    Console.WriteLine(path);
}

// ١) إذن تسليم للعميل — فيه أكواد لاتينية وأرقام في نص عربي
Save("01-إذن-تسليم.pdf", ProductionPrints.DeliveryNote(new DeliveryNotePrintModel(
    company, "DN-1053", today, "OP-1053", "ورشة النور للملابس", "أحمد السيد",
    new[]
    {
        new DeliveryNotePrintLine("تيشيرت قطن رجالي - أسود - L", 120, "الشحنة الأولى"),
        new DeliveryNotePrintLine("هودي رجالي - رمادي - XL", 80, null),
        new DeliveryNotePrintLine("بنطلون جينز - أزرق - 32", 40, "ناقص ١٠ لحين التوريد")
    }, 400, 240)));

// ٢) كشف مستحقات عامل — مبالغ بكسور وسالب
Save("02-كشف-مستحقات.pdf", ProductionPrints.WorkerDues(new WorkerDuesPrintModel(
    company, "فيصل عبد الرحمن", new DateOnly(2026, 12, 1), today,
    new[]
    {
        new DuesPrintRow("01/12/2026", "OP-1053", "خياطة", 320, 2.35m, 752.00m),
        new DuesPrintRow("08/12/2026", "OP-1054", "تشطيب", 180, 3.10m, 558.00m),
        new DuesPrintRow("15/12/2026", "OP-1055", "قص", 90, 1.75m, 157.50m),
        new DuesPrintRow("22/12/2026", "OP-1056", "تعبئة", 240, 0.90m, 216.00m)
    }, 1683.50m, "ديسمبر 2026")));

// ٣) لوحة توزيع عمل على العمال — تتعلّق في الورشة
Save("03-توزيع-عمل.pdf", ProductionPrints.WorkDistribution(new DistributionPrintModel(
    company, today, "OP-1053",
    new[]
    {
        new DistributionPrintRow("قص", "محمد سعيد", "150", "250"),
        new DistributionPrintRow("خياطة", "فيصل عبد الرحمن", "320", "80"),
        new DistributionPrintRow("تشطيب", "هدى مصطفى", "180", "220"),
        new DistributionPrintRow("كي", "سمير فؤاد", "60", "340")
    })));

// ٤) ملصقات أصناف — كود + اسم + سعر بكسور
Save("04-ملصقات.pdf", ItemLabelDocument.Build(new[]
{
    new ItemLabelModel("TS-1001", "تيشيرت قطن رجالي", "قطعة", 240, 185.00m),
    new ItemLabelModel("HD-2001", "هودي رجالي", "قطعة", 95, 420.50m),
    new ItemLabelModel("PL-3001", "بنطلون جينز", "قطعة", 60, 550.00m)
}));


// ٥) فاتورة حرارية ٨٠ مم — خصم ومتبقي وعملة جوه نص عربي
Save("05-إيصال-حراري.pdf", SalesDocuments.ThermalReceipt(new ThermalReceiptPrintModel(
    company, "SO-2086", today, "ورشة النور للملابس",
    new[]
    {
        new InvoicePrintLine(1, "تيشيرت قطن رجالي - أسود - L", 120, 185.00m, 0m, 22200.00m, 0m),
        new InvoicePrintLine(2, "هودي رجالي - رمادي - XL", 40, 420.50m, 0m, 16820.00m, 0m)
    },
    // ٣٩٬٠٢٠ + ١٥٪ (٥٬٨٥٣) = ٤٤٬٨٧٣، وناقص الخصم شامل الضريبة (٥٠٠ × ١٫١٥ = ٥٧٥) = ٤٤٬٢٩٨
    Subtotal: 39020.00m, Discount: 575.00m, Total: 44298.00m, Paid: 30000.00m, Remaining: 14298.00m,
    Terms: "الباقي بعد أسبوع", VatAmount: 5853.00m, VatRatePct: 15m)));

// ٦) كشف حساب طرف — مدين/دائن ورصيد فيه سالب
Save("06-كشف-حساب.pdf", SalesDocuments.PartyStatement(new PartyStatementPrintModel(
    company, "كشف حساب عميل", "ورشة النور للملابس", "C-0001", new DateOnly(2026, 12, 1), today,
    OpeningBalance: 0m,
    new[]
    {
        new PartyStatementPrintRow(new DateOnly(2026, 12, 3), "SO-2081", "فاتورة مبيعات", 19180.00m, 0m, 19180.00m),
        new PartyStatementPrintRow(new DateOnly(2026, 12, 10), "REC-441", "تحصيل نقدي", 0m, 12000.00m, 7180.00m),
        new PartyStatementPrintRow(new DateOnly(2026, 12, 15), "SO-2085", "فاتورة مبيعات", 8840.00m, 0m, 16020.00m),
        new PartyStatementPrintRow(new DateOnly(2026, 12, 22), "REC-455", "تحصيل نقدي", 0m, 18000.00m, -1980.00m)
    },
    TotalDebit: 28020.00m, TotalCredit: 30000.00m, ClosingBalance: -1980.00m)));

// ٧) سند صرف — مبلغ بكسر وتوقيعات
Save("07-سند-صرف.pdf", AdminPdfDocuments.Voucher(new VoucherPrintModel(
    company, "سند صرف", "PV-2026-0148", today, "مؤسسة الشرق للخيوط", 8450.75m, "نقدي", "الخزينة الرئيسية",
    "دفعة تحت الحساب من أمر الشراء PO-3010", "المحاسب", "أمين الخزينة", "المدير")));

// ٨) شهادة خصم وإضافة — نسبة مئوية ومبلغ
Save("08-شهادة-خصم.pdf", AdminPdfDocuments.WhtCertificate(new WhtCertificatePrintModel(
    company, "WHT-2026-0021", today, "مؤسسة الشرق للخيوط", "512-345-678",
    GrossAmount: 12750.00m, RatePct: 1.00m, WhtAmount: 127.50m, VoucherNumber: "PV-2026-0148",
    Notes: "خصم وإضافة 1٪ طبقًا للقانون")));

// ٩) فاتورة ضريبية A4 فيها خصم فاتورة — سلّم قبل الضريبة + ضريبة = قبل الخصم ← ناقص الخصم = الإجمالي
Save("09-فاتورة-ضريبية-بخصم.pdf",
    AllamErp.Infrastructure.Reporting.Paper.PaperDocuments.Invoice(
        AllamErp.Infrastructure.Reporting.Paper.PaperSamples.Invoice(withDiscount: true)));

// ١٠) كل مستندات الورق الجديدة من PaperSamples.All — كل مستند في ملف لوحده.
foreach (var sample in AllamErp.Infrastructure.Reporting.Paper.PaperSamples.All())
{
    Save($"paper-{sample.Name}.pdf", sample.Document);
    Console.WriteLine($"   {sample.Name} · {sample.Title} · صفحات: {sample.Pages}");
}


// ١١) كشف راتب من مسير المرتبات — الورق الرسمي (PaperPayroll) بنفس تصميم باقي المستندات.
//     العيّنة نفسها بقت جوه PaperSamples.All (10-payslip) فبتطلع مع اللوب اللي فوق.

// ١٢) ميزان المراجعة — نفس مسار التصدير اللي شاشة الحسابات بتستخدمه
//     (ExportSection → ReportExporter.Pdf) وبنفس أعمدة ReportBuilder.TrialAsync،
//     والأرقام محسوبة بـ LedgerStatements.BuildTrialBalance نفسه (نفس منطق المنتج)
//     بدل استعلام القاعدة اللي الهارنس مش بيوصله.
var trialRaw = new (string Code, string Name, string Type, decimal Opening, decimal Debit, decimal Credit)[]
{
    ("1010", "النقدية بالخزينة", "Asset", 45000.00m, 128400.00m, 96750.00m),
    ("1020", "البنك الأهلي المصري", "Asset", 312500.00m, 210000.00m, 185300.00m),
    ("1110", "العملاء", "Asset", 184300.00m, 402150.00m, 351900.00m),
    ("1120", "أوراق قبض", "Asset", 0m, 60000.00m, 45000.00m),
    ("1210", "المخزون", "Asset", 268400.00m, 315600.00m, 289100.00m),
    ("1310", "مصروفات مقدمة", "Asset", 18750.00m, 9000.00m, 0m),
    ("1410", "ضريبة القيمة المضافة — مدخلات", "Asset", 0m, 84220.00m, 78900.00m),
    ("1510", "أصول ثابتة", "Asset", 1450000.00m, 220000.00m, 0m),
    ("1520", "مجمع إهلاك الأصول الثابتة", "Asset", 0m, 0m, 186500.00m),
    ("2010", "الموردون", "Liability", -96400.00m, 341000.00m, 372800.00m),
    ("2020", "أوراق دفع", "Liability", 0m, 55000.00m, 85000.00m),
    ("2110", "ضريبة القيمة المضافة — مخرجات", "Liability", 0m, 96300.00m, 118450.00m),
    ("2120", "ضريبة كسب العمل", "Liability", 0m, 24600.00m, 26100.00m),
    ("2130", "التأمينات الاجتماعية", "Liability", 0m, 88400.00m, 91200.00m),
    ("2210", "سلف العاملين", "Asset", 12400.00m, 18000.00m, 12400.00m),
    ("2310", "قروض بنكية", "Liability", -240000.00m, 60000.00m, 0m),
    ("3010", "رأس المال", "Equity", -1200000.00m, 0m, 0m),
    ("3020", "الأرباح المحتجزة", "Equity", -754950.00m, 0m, 0m),
    ("4010", "المبيعات", "Revenue", 0m, 0m, 1824320.00m),
    ("4020", "مردودات مبيعات", "Revenue", 0m, 34500.00m, 0m),
    ("5010", "تكلفة المبيعات", "Expense", 0m, 1062400.00m, 0m),
    ("5110", "أجور مباشرة", "Expense", 0m, 386700.00m, 0m),
    ("5210", "إيجارات", "Expense", 0m, 96000.00m, 0m),
    ("5220", "كهرباء ومياه", "Expense", 0m, 42850.00m, 0m),
    ("5230", "مصروفات نقل وشحن", "Expense", 0m, 28600.00m, 0m)
};

static string Money(decimal value) =>
    value.ToString("N2", System.Globalization.CultureInfo.InvariantCulture);

var trial = AllamErp.Domain.Calculators.LedgerStatements.BuildTrialBalance(
    trialRaw.Select(r => new AllamErp.Domain.Calculators.TrialAccountBalance(
        r.Code, r.Name, r.Type, r.Opening, r.Debit, r.Credit)));

var trialRows = trial.Lines.Select(l => (IReadOnlyList<string>)new[]
{
    l.Code, l.Name, Money(l.Opening), Money(l.Debit), Money(l.Credit),
    l.Closing >= 0m ? Money(l.Closing) : "—", l.Closing < 0m ? Money(-l.Closing) : "—"
}).ToList();

var trialSection = new ExportSection("ميزان المراجعة",
    new[]
    {
        new ExportColumn("الكود", 0.9f), new ExportColumn("الحساب", 2.4f),
        new ExportColumn("رصيد سابق", 1.1f, true), new ExportColumn("مدين", 1.1f, true),
        new ExportColumn("دائن", 1.1f, true), new ExportColumn("رصيد مدين", 1.1f, true),
        new ExportColumn("رصيد دائن", 1.1f, true)
    },
    trialRows,
    new[]
    {
        $"مدين {Money(trial.Totals.Debit)} — دائن {Money(trial.Totals.Credit)}",
        trial.Totals.IsBalanced ? "الميزان متوازن" : $"فرق {Money(trial.Totals.Difference)}"
    });

var trialPath = Path.Combine(outDir, "12-ميزان-المراجعة.pdf");
ReportExporter.Pdf("ميزان المراجعة", "كل الحسابات · من 01/12/2026 إلى 31/12/2026 · ديسمبر 2026",
    new[] { trialSection },
    new ExportHeader("علام تكستايل", "بلبيس - الشرقية", "512-345-678", "01001234567"),
    trialPath);
Console.WriteLine(trialPath);
Console.WriteLine($"   ميزان: {trial.Lines.Count} حساب · مدين {Money(trial.Totals.Debit)} · دائن {Money(trial.Totals.Credit)} · متوازن: {trial.Totals.IsBalanced}");

Console.WriteLine("done");
