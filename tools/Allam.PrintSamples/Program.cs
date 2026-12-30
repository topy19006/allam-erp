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

Console.WriteLine("done");
