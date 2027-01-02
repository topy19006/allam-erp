using System.Globalization;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Infrastructure.Reporting.Paper;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;

namespace Allam.PrintSamples;

/// <summary>
/// أربع مستندات ورقية للمراجعة البصرية بعين بني آدم — نفس البيانات في الأربعة:
/// فاتورة A4 فيها ١٢ بند (بتعدّي صفحة) بإجمالي ٩٬٩٩٩٬٩٩٩٫٩٩ مع خصم وضريبة وعميل برقم ضريبي،
/// نفس الفاتورة إيصال حراري ٨٠مم، أمر تشغيل، وأمر شراء.
/// </summary>
public static class PaperAudit
{
    private static readonly PaperCompany Company = new(
        "علام تكستايل",
        "TEXTILE ERP",
        "512345678900003",
        "12345",
        "المنطقة الصناعية — طنطا، الغربية",
        new[] { "0403331234", "01001234567" },
        null,
        new[] { new PaperBankAccount("بنك مصر", "1234567890123456", "EG380019000500000000263180002") });

    private static readonly CompanyHeader Header =
        new("علام تكستايل", "المنطقة الصناعية — طنطا، الغربية", "512345678900003", "01001234567");

    private static readonly PaperSignature[] Signatures =
    {
        new("المحاسب"),
        new("أمين المخزن"),
        new("المستلم", true)
    };

    private const string Footer = "علام تكستيل — نظام إدارة مصانع الملابس";
    private static readonly DateOnly Day = new(2027, 1, 1);

    // أرقام العيّنة بتتحسب من محرك الفواتير نفسه (InvoiceCalculator) مش مكتوبة بإيد.
    // قبل كده كانت ثوابت: صافي ٨٬٧٠٠٬٠٠٠ وضريبة ١٬٣٠٥٬٠٠٠ وإجمالي ٩٬٩٩٩٬٩٩٩٫٩٩ — أرقام
    // قاعدة البيانات بترفضها (CK_Invoices_Total) لأن الضريبة كانت محسوبة على الصافي
    // قبل الخصم، والإجمالي بعد الخصم. العيّنة كانت بتحمي عيب بدل ما تكشفه.
    private const decimal DiscountNet = 5_000.00m;   // خصم فاتورة صافي — شامل الضريبة ٥٬٧٥٠٫٠٠
    private const decimal Addition = 25_000.00m;     // إضافات بضريبتها
    private const decimal VatRate = 15m;

    private static readonly InvoiceResult Calculated = InvoiceCalculator.Calculate(
        Inputs(), DiscountKind.Amount, DiscountNet, Addition, VatRate, VatRate);

    private static decimal Subtotal => Calculated.Subtotal;
    private static decimal Vat => Calculated.VatAmount;
    private static decimal Total => Calculated.Total;
    // نفس معادلة PaperDataService: الخصم المخزّن صافي، والورق بيطبع الشامل.
    private static decimal Discount => RoundingPolicy.Money(DiscountNet * (1m + VatRate / 100m));

    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);

    /// <summary>مدخلات المحرك لنفس الـ١٢ بند — هي اللي بتطلع الأرقام المطبوعة.</summary>
    private static InvoiceLineInput[] Inputs()
    {
        var inputs = new List<InvoiceLineInput>();
        for (var i = 1; i <= 11; i++)
            inputs.Add(new InvoiceLineInput(i, 100, 7_000.00m, 0m, VatRate, $"تيشيرت قطن رجالي — TS-{1000 + i}"));
        // البند ١٢ عليه خصم سطر — عشان عمود «خصم» على الورق يتجرّب على بند حقيقي،
        // والفرق بين «الكمية × السعر» والصافي يبقى مكتوب جنبه مش مخفي.
        inputs.Add(new InvoiceLineInput(12, 100, 10_000.00m, 500.00m, VatRate, "هودي رجالي مبطن — HD-2001"));
        return inputs.ToArray();
    }

    /// <summary>
    /// سطور الورقة من نتايج المحرك نفسها: الكمية والسعر زي ما اتطبعوا، والصافي بعد خصم
    /// السطر ونصيبه من خصم الفاتورة، والإجمالي = صافي + ضريبة (نفس <c>InvoiceLine.Total</c>).
    /// </summary>
    private static PaperLine[] Lines() => Calculated.Lines
        .Select(line => new PaperLine(
            Description(line.LineNo),
            line.Qty,
            line.UnitPrice,
            line.Total,
            line.LineNo == 12 ? "رمادي" : "أسود",
            line.LineNo == 12 ? "XL" : "L",
            Discount: line.LineDiscount,
            Net: line.Net,
            Vat: line.Vat))
        .ToArray();

    private static string Description(int lineNo) => lineNo == 12
        ? "هودي رجالي مبطن — HD-2001"
        : $"تيشيرت قطن رجالي — TS-{1000 + lineNo}";

    public static void Generate(string outDir)
    {
        Directory.CreateDirectory(outDir);

        void Save(string fileName, IDocument document)
        {
            var path = Path.Combine(outDir, fileName);
            document.GeneratePdf(path);
            Console.WriteLine(path);
        }

        // ١) فاتورة ضريبية A4 — ١٢ بند وخصم وضريبة وإجمالي سبع خانات
        Save("01-invoice-12-lines.pdf", PaperDocuments.Invoice(new InvoicePaperModel(
            Company,
            "SO-9999",
            Day,
            Day.AddDays(30),
            "شركة النور للملابس",
            "512345678900003",
            "01001234567",
            "شارع البحر — طنطا، الغربية",
            "OP-9999",
            Lines(),
            Subtotal,
            VatRate,
            Vat,
            Total,
            0m,
            Tafqeet.Amount(Total),
            "الباقي بعد ٣٠ يوم من تاريخ الفاتورة.",
            Signatures,
            Footer,
            QtyTotal: 1200,
            DiscountWithVat: Discount,
            AdditionAmount: Addition)));

        // ٢) نفس الفاتورة — إيصال حراري ٨٠مم
        var thermalLines = Lines()
            .Select((line, index) => new InvoicePrintLine(index + 1, line.Description, line.Qty, line.UnitPrice, 0m, line.Total, 0m))
            .ToArray();

        Save("02-thermal-80mm.pdf", SalesDocuments.ThermalReceipt(new ThermalReceiptPrintModel(
            Header,
            "SO-9999",
            Day,
            "شركة النور للملابس",
            thermalLines,
            Subtotal,
            Discount,
            Total,
            0m,
            Total,
            "الباقي بعد ٣٠ يوم",
            VatAmount: Vat,
            VatRatePct: VatRate,
            // الإضافة جزء من الإجمالي، ولازم تتطبع على الحراري زي ما بتتطبع على A4 —
            // العيّنة كانت بتبعت صفر هنا، فالسلّم كان بيقفز ٣٠٬٧٥٠ من غير سطر يفسّرها.
            AdditionAmount: Addition)));

        // ٣) أمر تشغيل
        Save("03-work-order.pdf", PaperCards.WorkOrder(new WorkOrderPaperModel(
            Company,
            "WO-1460",
            Day,
            Day.AddDays(10),
            "شركة النور للملابس",
            "SO-9999",
            new PaperStrip(new[]
            {
                ("الكمية", "1,200 قطعة"),
                ("الخامة", "قطن ١٨٠ جم/م²"),
                ("اللون", "أسود / رمادي"),
                ("المرحلة", "خياطة")
            }),
            new PaperTable(
                new[] { new PaperColumn("البند", 200), new PaperColumn("التفاصيل", 300) },
                new[]
                {
                    new[] { "الموديل", "تيشيرت كلاسيك — TS-1001" },
                    new[] { "عدد الألوان", "2" },
                    new[] { "طريقة الطباعة", "سلك سكرين — 3 شبلونات" },
                    new[] { "الغسيل", "غسيل صناعي 60°" }
                }),
            new PaperTable(
                new[]
                {
                    new PaperColumn("م", 30, true), new PaperColumn("العملية", 150),
                    new PaperColumn("المسؤول", 120), new PaperColumn("الكمية", 70, true),
                    new PaperColumn("سليم", 70, true), new PaperColumn("تالف", 60, true)
                },
                new[]
                {
                    new[] { "1", "قص", "ورشة القص", "1200", "1200", "0" },
                    new[] { "2", "طباعة", "قسم السلك", "1200", "1180", "20" },
                    new[] { "3", "خياطة", "قسم الخياطة", "1180", "1160", "20" },
                    new[] { "4", "تشطيب", "قسم التشطيب", "1160", "1160", "0" }
                }),
            // الخامات ٣ أعمدة — التصميم بيحجز ٢٨٠+١٢٠+١٢٠ نقطة لـ٣ أعمدة، والملاحظة مكانها
            // في نص القيمة. (٤ أعمدة كانت بتضرب حارس الجدول: خانة زيادة = بيانات هتضيع.)
            new PaperTable(
                new[]
                {
                    new PaperColumn("الخامة", 280), new PaperColumn("المطلوب", 120, true),
                    new PaperColumn("الوحدة", 120)
                },
                new[]
                {
                    new[] { "قماش قطن ١٨٠ جم/م² — زيادة ٥٪ للهالك", "1,260", "متر" },
                    new[] { "خيط بوليستر", "12", "بكرة" }
                }),
            "الصرف من مخزن الخامات بإذن صرف مرتبط بالأمر.",
            Signatures,
            Footer,
            Qty: 1200m,
            // سعر القطعة زي ما البرنامج بياخده من الأمر (order.SalePrice) — رقم واقعي،
            // الرقم القديم (٧٬٢٥٠) كان بيطلع إجمالي ٨٫٧ مليون لأمر ١٢٠٠ قطعة.
            UnitPrice: 250.00m)));

        // ٣ب) أمر شغل بسعر بكسر: الكسر لازم يبان في الإجمالي على الورق (١٢٠٠ × ٢٧٥٫٥٠ = ٣٣٠٬٦٠٠٫٠٠)
        Save("03b-work-order-fractional.pdf", PaperCards.WorkOrder(new WorkOrderPaperModel(
            Company,
            "WO-1461",
            Day,
            Day.AddDays(10),
            "شركة النور للملابس",
            "SO-9999",
            new PaperStrip(new[]
            {
                ("الكمية", "1,200 قطعة"),
                ("الخامة", "قطن ١٨٠ جم/م²"),
                ("اللون", "أبيض"),
                ("المرحلة", "خياطة")
            }),
            new PaperTable(
                new[] { new PaperColumn("البند", 200), new PaperColumn("التفاصيل", 300) },
                new[]
                {
                    new[] { "الموديل", "تيشيرت كلاسيك — TS-1001" },
                    new[] { "طريقة الطباعة", "سلك سكرين — شبلونة واحدة" }
                }),
            new PaperTable(
                new[]
                {
                    new PaperColumn("م", 30, true), new PaperColumn("العملية", 150),
                    new PaperColumn("المسؤول", 120), new PaperColumn("الكمية", 70, true),
                    new PaperColumn("سليم", 70, true), new PaperColumn("تالف", 60, true)
                },
                new[] { new[] { "1", "خياطة", "قسم الخياطة", "1200", "1200", "0" } }),
            new PaperTable(
                new[]
                {
                    new PaperColumn("الخامة", 280), new PaperColumn("المطلوب", 120, true),
                    new PaperColumn("الوحدة", 120)
                },
                new[] { new[] { "قماش قطن ١٨٠ جم/م² — زيادة ٥٪ للهالك", "1,260", "متر" } }),
            "الصرف من مخزن الخامات بإذن صرف مرتبط بالأمر.",
            Signatures,
            Footer,
            Qty: 1200m,
            UnitPrice: 275.50m)));

        // ٤) أمر شراء — ٣ بنود بضريبة ١٥٪
        const decimal poSubtotal = 72_350.00m;
        const decimal poVat = 10_852.50m;
        const decimal poTotal = 83_202.50m;

        // العيّنة جزء من المنتج: أي ورقة بتطلع منها لازم تحقق نفس قواعد النظام،
        // وإلا المراجعة البصرية بتقول «تمام» على صفحة مستحيل تتحفظ في الداتابيز.
        Guard(nameof(PaperDocuments.Invoice),
            ("Total", Total, Subtotal + Addition + Vat));

        // السلّم المطبوع لازم يقفل بالقرش: الإجمالي قبل الخصم − الخصم = الإجمالي،
        // وقبل الخصم = صافي البنود + الإضافات + ضريبتها. الحراري بيقرا من نفس المساعد.
        var breakdown = PaperMoney.Breakdown(Subtotal, Vat, Addition, Total, Discount, VatRate);
        Guard(nameof(PaperMoney.Breakdown) + " ladder",
            ("before discount - discount", breakdown.PreTotal - Discount, Total));
        Guard(nameof(PaperMoney.Breakdown) + " basis",
            ("pre-discount net", breakdown.PreNet, Calculated.LineNetTotal));
        Guard(nameof(PaperPurchase.PurchaseOrder),
            ("Total", poTotal, poSubtotal + poVat));

        Save("04-purchase-order.pdf", PaperPurchase.PurchaseOrder(new PurchaseOrderPaperModel(
            Company,
            "PO-3010",
            Day,
            Day.AddDays(7),
            "مؤسسة الشرق للخيوط",
            // السجل التجاري ≠ البطاقة الضريبية. العيّنة كانت بتحط نفس الرقم في الاتنين،
            // فالورقة كانت بتطبع رقم واحد تحت اسمين وتخلّي المراجع يدوّر على عيب مش موجود.
            "12345",
            "512345678900003",
            "المنطقة الصناعية — المحلة الكبرى، الغربية",
            "0403331234",
            new PaperTable(
                new[]
                {
                    new PaperColumn("م", 30, true), new PaperColumn("الصنف", 200),
                    new PaperColumn("الكمية", 60, true), new PaperColumn("سعر الوحدة", 80, true),
                    new PaperColumn("الإجمالي", 90, true)
                },
                new[]
                {
                    new[] { "1", "قماش قطن 180 — عرض 180 سم", "500", Money(120.00m), Money(60_000.00m) },
                    new[] { "2", "خيط بوليستر 120 — بكرة 5000 متر", "200", Money(45.50m), Money(9_100.00m) },
                    new[] { "3", "أزرار بلاستيك 18L", "1000", Money(3.25m), Money(3_250.00m) }
                }),
            poSubtotal,
            poVat,
            poTotal,
            "التوريد على مخزن الخامات الرئيسي، والدفع بعد الاستلام.",
            Signatures,
            Footer)));

        Console.WriteLine("paper-audit done");
    }

    /// <summary>
    /// بيتأكد إن أرقام العيّنة بتحقق معادلة النظام. العيّنة اللي بتكسرها بتطبع ورقة
    /// «كذّابة»: أرقام مش بتركّب، والمراجع البصري بيبلعها على إنها عيب في التصميم.
    /// </summary>
    private static void Guard(string document, params (string Label, decimal Actual, decimal Expected)[] identities)
    {
        foreach (var (label, actual, expected) in identities)
        {
            if (actual != expected)
            {
                throw new InvalidOperationException(
                    $"عيّنة {document}: {label} = {Money(actual)} بس المفروض {Money(expected)} — "
                    + "الورقة دي مستحيل تتحفظ في قاعدة البيانات، فمراجعتها مالهاش معنى.");
            }
        }
    }
}
