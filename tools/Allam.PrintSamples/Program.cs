using Allam.PrintSamples;
using AllamErp.Infrastructure.Reporting;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;

// عيّنات طباعة حقيقية للمراجعة البصرية: كل مولّد بيتنادي ببيانات تجريبية ثابتة
// (نفس بيانات الشاشة) وبيطلع PDF في مجلد samples/ — الـworkflow بيرفعهم كـartifact.
QuestPDF.Settings.License = LicenseType.Community;

var outDir = args.Length > 0 ? args[0] : "samples";
Directory.CreateDirectory(outDir);

// paper-audit: أربع مستندات ورقية بنفس البيانات للمراجعة البصرية — فاتورة ١٢ بند،
// إيصال حراري ٨٠مم، أمر تشغيل، وأمر شراء. الـworkflow بيرفعهم كـartifact.
if (args.Contains("audit"))
{
    PaperAudit.Generate(outDir);
    return;
}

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
    new ItemLabelModel("TS-1001", "تيشيرت قطن رجالي", "قطعة", 240),
    new ItemLabelModel("HD-2001", "هودي رجالي", "قطعة", 95),
    new ItemLabelModel("PL-3001", "بنطلون جينز", "قطعة", 60)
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

// ١٠) كشف راتب — الصافي = الاستحقاقات − الاستقطاعات، والخصومات كل واحدة باسمها.
// مفيش عيّنة رواتب كانت موجودة قبل كده، يعني الورقة دي عمرها ما اتراجعت بصريًا.
var payrollCompany = new AllamErp.Infrastructure.Reporting.Paper.PaperCompany(
    "علام تكستايل", "ALLAM TEXTILE", "512345678900003", "12345",
    "المنطقة الصناعية — طنطا، الغربية", new[] { "01001234567", "0403331234" }, null,
    new[] { new AllamErp.Infrastructure.Reporting.Paper.PaperBankAccount("بنك مصر", "1234567890123456", "EG380019000500000000263180002") });

var payrollAmounts = new AllamErp.Infrastructure.Reporting.Paper.PayslipAmounts(
    Base: 6000m, Piecework: 1850.50m, Overtime: 320m, Allowance: 400m, Bonus: 250m, Gross: 8820.50m,
    Absence: 200m, Penalty: 50m, Loan: 500m, IncomeTax: 145.25m, EmployeeInsurance: 484m,
    EmployerInsurance: 726m, Net: 7441.25m, Disbursed: 7441.25m);

Save("10-كشف-راتب.pdf", AllamErp.Infrastructure.Reporting.Paper.PaperPayroll.Payslip(
    new AllamErp.Infrastructure.Reporting.Paper.PayslipPaperModel(
        payrollCompany, "ديسمبر 2026", "معتمد", "EMP-014", "فيصل عبد الرحمن", "قسم الخياطة",
        "خياط أول", "شهري + بالقطعة", "12/03/2024",
        new AllamErp.Infrastructure.Reporting.Paper.PayslipAttendanceSummary(30, 26, 2, 1, 1, 12.5m, 35),
        payrollAmounts, LoanRemaining: 1500m, LeaveAvailable: 14m, LeaveUsed: 3m,
        new[]
        {
            new AllamErp.Infrastructure.Reporting.Paper.PaperSignature("الموظف"),
            new AllamErp.Infrastructure.Reporting.Paper.PaperSignature("المحاسب"),
            new AllamErp.Infrastructure.Reporting.Paper.PaperSignature("المدير", true)
        },
        "كشف راتب — يُحفظ مع مسير الشهر.", PrintedBy: "محمد")));

// ١١) مسير الرواتب المجمّع — سطر لكل موظف، وفحص على مستوى الصف مش على المجموع بس:
// المجموع الكلي ممكن يظبط وصف غلط جواه (خصم في العمود الغلط، أو نوع خصم مش معروض).
var registerRows = new[]
{
    new AllamErp.Infrastructure.Reporting.Paper.PayrollSheetRow("EMP-001", "فيصل عبد الرحمن", "الخياطة",
        6000m, 1850.50m, 400m, 250m, 8500.50m, 250m, 500m, 484m, 145.25m, 7121.25m),
    new AllamErp.Infrastructure.Reporting.Paper.PayrollSheetRow("EMP-002", "هدى مصطفى", "التشطيب",
        5200m, 640m, 300m, 0m, 6140m, 0m, 0m, 420m, 84.50m, 5635.50m),
    new AllamErp.Infrastructure.Reporting.Paper.PayrollSheetRow("EMP-003", "سمير فؤاد", "الطباعة",
        7500m, 2100.75m, 500m, 500m, 10600.75m, 400m, 1000m, 604m, 220.75m, 8376.00m),
    new AllamErp.Infrastructure.Reporting.Paper.PayrollSheetRow("EMP-004", "محمد سعيد", "القص",
        4800m, 0m, 250m, 0m, 5050m, 168m, 0m, 388m, 45.00m, 4449.00m),
    new AllamErp.Infrastructure.Reporting.Paper.PayrollSheetRow("EMP-005", "عبد الله رمضان", "المخازن",
        5600m, 320m, 300m, 0m, 6220m, 0m, 300m, 452m, 92.00m, 5376.00m)
};

foreach (var row in registerRows)
{
    var earned = row.Base + row.Piecework + row.Allowance + row.Bonus;
    if (earned != row.Gross)
        throw new InvalidOperationException(
            $"مسير الرواتب {row.EmployeeCode}: إجمالي الاستحقاق {Money(row.Gross)} ≠ مجموع أعمدة الاستحقاق {Money(earned)}");
    var taken = row.AbsenceAndPenalty + row.Loan + row.EmployeeInsurance + row.IncomeTax;
    if (taken != row.Deductions)
        throw new InvalidOperationException(
            $"مسير الرواتب {row.EmployeeCode}: إجمالي الخصم {Money(row.Deductions)} ≠ مجموع أعمدة الخصم {Money(taken)}");
    if (row.Gross - row.Deductions != row.Net)
        throw new InvalidOperationException(
            $"مسير الرواتب {row.EmployeeCode}: الصافي {Money(row.Net)} ≠ الاستحقاق − الخصم {Money(row.Gross - row.Deductions)}");
}

Save("11-مسير-رواتب.pdf", AllamErp.Infrastructure.Reporting.Paper.PaperPayrollSheet.Sheet(
    new AllamErp.Infrastructure.Reporting.Paper.PayrollSheetPaperModel(
        payrollCompany, "ديسمبر 2026", "PR-2026-012", "31/12/2026", registerRows,
        EmployerInsurance: 2898m,
        new[]
        {
            new AllamErp.Infrastructure.Reporting.Paper.PaperSignature("المحاسب"),
            new AllamErp.Infrastructure.Reporting.Paper.PaperSignature("المدير"),
            new AllamErp.Infrastructure.Reporting.Paper.PaperSignature("أمين الصندوق")
        },
        "مسير معتمد — يُحفظ مع قيود الشهر.", PrintedBy: "محمد")));

Console.WriteLine("done");

// نفس تنسيق المبالغ في المستندات: من غير كسور ثقافة الجهاز.
static string Money(decimal value) => value.ToString("N2", System.Globalization.CultureInfo.InvariantCulture);
