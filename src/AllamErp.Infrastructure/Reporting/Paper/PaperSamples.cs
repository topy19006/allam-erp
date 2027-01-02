using QuestPDF.Fluent;
using QuestPDF.Infrastructure;
using SkiaSharp;

namespace AllamErp.Infrastructure.Reporting.Paper;

/// <summary>
/// نماذج بيانات واقعية لكل مستند — بتستخدمها أداة اللقطات والبوابة عشان تتأكد إن كل مستند
/// بيطلع صفحة A4 واحدة والحبر تحت الحد. مفيش أي بيانات مستخدم حقيقية هنا.
/// </summary>
/// <summary>نموذج مستند للفحص: صفحاته المتوقعة، ومنها كام صفحة فيلم (الفيلم مش بيتقاس عليه الحبر).</summary>
public sealed record PaperSample(string Name, string Title, IDocument Document, int Pages, int FilmPages = 0,
    double InkCeiling = 2.0);

public static class PaperSamples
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

    private static readonly PaperSignature[] Signatures =
    {
        new("المسؤول", false),
        new("المشرف", false),
        new("الاستلام", true)
    };

    private const string Footer = "علام تكستيل — نظام إدارة مصانع الملابس";

    private static readonly PaperSignature[] ReportSignatures =
    {
        new("الحسابات", false),
        new("المبيعات", false),
        new("المدير العام", true)
    };

    private static PaperStrip Strip(params (string, string)[] items) => new(items);

    private static PaperTable Table(PaperColumn[] columns, params string[][] rows) =>
        new(columns, rows.Select(r => (IReadOnlyList<string>)r).ToList());

    /// <summary>
    /// اسم الملف، عنوانه، المستند، وعدد الصفحات المتوقع. صفحات الفيلم في كارت السلك
    /// مستثناة من قياس الحبر (الفيلم هو التصميم نفسه) لكن عددها وصفحاتها بتتحقق زي أي حاجة تانية.
    /// </summary>
    public static IReadOnlyList<PaperSample> All()
    {
        var silk = SilkCard();
        var silkFilm = PaperFilm.PageCount(silk);

        return new List<PaperSample>
    {
        new("01-invoice", "فاتورة ضريبية", PaperDocuments.Invoice(Invoice()), 1, 0, 4.0),
        new("02-workorder", "أمر شغل", PaperCards.WorkOrder(WorkOrder()), 1, 0, 4.0),
        new("03a-silk", "كارت سلك سكرين", PaperCards.DepartmentCard(silk), 1 + silkFilm, silkFilm, 4.0),
        new("03b-sewing", "كارت خياطة", PaperCards.DepartmentCard(SewingCard()), 1),
        new("04-costsheet", "ورقة تكلفة", PaperSheets.CostSheet(CostSheet()), 1, 0, 4.0),
        new("05-warehouse", "إذن صرف مخزن", PaperSheets.WarehouseIssue(Warehouse()), 1, 0, 4.0),
        new("06-voucher", "قسيمة قبض", PaperCards.Voucher(Voucher("قسيمة قبض")), 1),
        new("06b-voucher-pay", "قسيمة دفع", PaperCards.Voucher(Voucher("قسيمة دفع")), 1),
        new("07-report", "تقرير المبيعات والإنتاج", PaperReports.Sales(Report()), 1, 0, 4.0),
        new("08-delivery", "إذن تسليم", PaperSheets.Delivery(Delivery()), 1, 0, 4.0),
        // ورقة المحضر: صفحة ملخص + صفحة لكل شبلونة، من غير أي صورة في النموذج (الشكل خطوط حرف).
        new("09-separation-sheet", "ورقة شبلونات", PaperSeparation.TechnicianSheet(SeparationSheet()), 4, 0, 4.0),
        new("10-payslip", "كشف راتب", PaperPayroll.Payslip(Payslip()), 1, 0, 4.0),
    };
    }

    private static SeparationSheetModel SeparationSheet() => new(
        Number: "SS-2026-1460",
        DesignName: "STAY FOCUSED",
        Placement: "صدر",
        PrintWidthMm: 280,
        PrintHeightMm: 240,
        FilmPaper: "A3+",
        Underlap: true,
        UnderlapMm: 0.1,
        UnderlapAppliedMm: 0.38,
        Status: "معاينة",
        Channels: new[]
        {
            new SeparationSheetChannel(1, "Underbase", "أرضية", "#FFFFFF",
                "سادة · تغطية 12.4٪", string.Empty, false, null),
            new SeparationSheetChannel(2, "Red", "لون", "#D21E28",
                "زاوية 22.5° · LPI 45 · تغطية 6.7٪", "نقط 2–95٪ · أصغر نقطة 0.32 مم", true, null),
            new SeparationSheetChannel(3, "Black", "أسود", "#111111",
                "زاوية 45° · LPI 45 · تغطية 19.7٪", "نقط 2–95٪ · أصغر نقطة 0.32 مم", true, null),
        },
        InkGramsPerPiece: 1.84,
        Date: new DateOnly(2026, 12, 25));

    /// <summary>
    /// فاتورة ضريبية للعيّنة. <paramref name="withDiscount"/> = نسخة فيها خصم فاتورة
    /// (٢٨٥ ج.م شامل الضريبة) عشان سلّم «قبل الضريبة + الضريبة = الإجمالي قبل الخصم ← ناقص الخصم = الإجمالي»
    /// يبان على الورق ويتراجع بالعين.
    /// </summary>
    public static InvoicePaperModel Invoice(bool withDiscount = false)
    {
        var grossLines = new (decimal Gross, string Color, string Sizes)[]
        {
            (4400.00m, "أبيض", "S · M · L · XL"),
            (1320.00m, "أسود", "M · L · XL"),
            (440.00m, "رمادي", "L")
        };

        var gross = grossLines.Sum(l => l.Gross);
        // خصم ٢٨٥ شامل الضريبة = ٢٥٠ صافي + ٣٥ ضريبة (١٤٪)
        var subtotal = withDiscount ? gross - 250.00m : gross;
        var vat = Math.Round(subtotal * 0.14m, 2);
        var discountWithVat = withDiscount ? 285.00m : 0m;

        // خصم الفاتورة بيتوزّع على السطور (زي InvoiceCalculator)، فصافي السطر المطبوع أقل من
        // «الكمية × السعر» — والفرق بيبان في السلّم كسطر خصم. صافي السطور لازم يساوي الصافي
        // المطبوع في السلّم بالقرش، وإلا الورقة مجموعها مش مطابق.
        var share = withDiscount ? 250.00m : 0m;
        var allocated = 0m;
        var lines = new List<PaperLine>();
        for (var i = 0; i < grossLines.Length; i++)
        {
            var (lineGross, color, sizes) = grossLines[i];
            var lineShare = i == grossLines.Length - 1
                ? share - allocated
                : Math.Round(share * lineGross / gross, 2, MidpointRounding.AwayFromZero);
            allocated += lineShare;
            var net = lineGross - lineShare;
            var lineVat = Math.Round(net * 0.14m, 2);
            lines.Add(new PaperLine("تيشيرت رجالي — قطن 180 جم", lineGross / 22.00m, 22.00m, net + lineVat,
                color, sizes, Discount: 0m, Net: net, Vat: lineVat));
        }

        return new InvoicePaperModel(Company, withDiscount ? "INV-2026-0842" : "INV-2026-0841",
            new DateOnly(2026, 12, 24), new DateOnly(2027, 1, 7),
            "حمزة وير", "312-445-908", "01098765432", "شارع الجيش — طنطا",
            "SO-2026-1460", lines, subtotal, 14m, vat, subtotal + vat, 2000m,
            Tafqeet.Amount(subtotal + vat),
            "السداد خلال ١٤ يومًا من تاريخ الفاتورة. البضاعة المباعة لا ترد بعد القص أو الطباعة. الأسعار لا تشمل الشحن الخارجي.",
            Signatures, Footer,
            CustomerCode: "C1139",
            QtyTotal: 280,
            Note: "من تسجيل الفاتورة — معلم مكتملة وفي انتظار التحصيل",
            DeliveryPlace: "مخزن العميل — بلبيس",
            DeliveryDate: new DateOnly(2026, 12, 24),
            Cartons: 6,
            DeliveryRep: "محمود قايد",
            Payments: new[]
            {
                new InvoicePaymentRow(new DateOnly(2026, 12, 24), "دفعة — تحويل بنكي", "RV-2026-0884", 0m, 2000m, subtotal + vat - 2000m)
            },
            IssuedBy: "محمد علام", DiscountWithVat: discountWithVat);
    }

    private static WorkOrderPaperModel WorkOrder() => new(
        Company, "WO-1460", new DateOnly(2026, 12, 24), new DateOnly(2027, 1, 10),
        "ورشة النور للملابس", "PO-8842",
        Strip(("الكمية", "100 قطعة"), ("الخامة", "قطن 180"), ("اللون", "أوف وايت"), ("المرحلة", "خياطة")),
        Table(new[]
        {
            new PaperColumn("البند", 200), new PaperColumn("التفاصيل", 300)
        },
            new[] { "الموديل", "قميص كلاسيك — 320" },
            new[] { "عدد الألوان", "3" },
            new[] { "طريقة الطباعة", "سلك سكرين — 3 شبلونات" },
            new[] { "الغسيل", "غسيل صناعي 60°" }),
        Table(new[]
        {
            new PaperColumn("م", 30, true), new PaperColumn("العملية", 150),
            new PaperColumn("المسؤول", 120), new PaperColumn("الكمية", 70, true),
            new PaperColumn("سليم", 70, true), new PaperColumn("تالف", 60, true)
        },
            new[] { "1", "قص", "ورشة القص", "100", "100", "0" },
            new[] { "2", "طباعة", "قسم السلك", "100", "98", "2" },
            new[] { "3", "خياطة", "قسم الخياطة", "98", "96", "2" },
            new[] { "4", "تشطيب", "قسم التشطيب", "96", "96", "0" }),
        Table(new[]
        {
            new PaperColumn("الخامة", 180), new PaperColumn("المطلوب", 80, true),
            new PaperColumn("الوحدة", 70), new PaperColumn("ملاحظة", 170)
        },
            new[] { "قماش قطن 180", "105", "متر", "زيادة ٥٪ للهالك" },
            new[] { "خيط بوليستر", "12", "بكرة", string.Empty }),
        "يتم الصرف من مخزن الخامات بإذن صرف مرتبط بالأمر.",
        Signatures, Footer);

    private static DepartmentCardPaperModel SilkCard() => new(
        Company, "السلك سكرين", "SS", "0042", new DateOnly(2026, 12, 24),
        Strip(("المطلوب", "100 قطعة"), ("المطبوع", "98"), ("التالف", "2"), ("المشاوير", "3")),
        new CardDesignPaper(SilkArtwork(), "زهرة خط — حمزة وير", "DS-0007", 2, "2026-12-24", "24 × 32", 3,
            "صدر — وسط", false, 240f, 320f),
        new List<PaperTable>
        {
            Table(new[]
            {
                new PaperColumn("لون الخام", 110), new PaperColumn("الألوان المطبوعة", 200),
                new PaperColumn("الترتيب", 70, true), new PaperColumn("مطبوع", 70, true), new PaperColumn("تالف", 60, true)
            },
                new[] { "أوف وايت", "أخضر داكن", "1", "98", "1" },
                new[] { "أوف وايت", "ذهبي", "2", "98", "0" },
                new[] { "أوف وايت", "أسود", "3", "98", "1" }),
            Table(new[]
            {
                new PaperColumn("إعداد الماكينة", 130), new PaperColumn("القيمة", 130),
                new PaperColumn("إعداد الماكينة", 130), new PaperColumn("القيمة", 130)
            },
                new[] { "نوع الحبر", "بلاستيزول", "مسافة من الرقبة", "6 سم" },
                new[] { "الشبكة أمامي", "110", "مقاس الطباعة", "24 × 32" },
                new[] { "الشبكة خلفي", "80", "حرارة التثبيت", "160° / 60 ث" })
        },
        Table(new[]
        {
            new PaperColumn("الفحص", 150), new PaperColumn("النتيجة", 100),
            new PaperColumn("الفحص", 150), new PaperColumn("النتيجة", 100)
        },
            new[] { "السلك", "سليم", "اللون", "مطابق" },
            new[] { "التثبيت", "سليم", "العدد", "98" },
            new[] { "التالف", "2", "العينة المعتمدة", "موجودة" }),
        "الرسمة معتمدة من العميل — نسخة ٢ بتاريخ 2026-12-24.",
        Signatures, Footer,
        BlockTitles: new[] { "لون الخام والألوان المطبوعة", "إعداد الماكينة" },
        FilmColors: new[] { "أخضر داكن", "ذهبي", "أسود" },
        Film: FilmSettings.Default,
        FilmMesh: "43/34");

    /// <summary>
    /// رسمة نموذجية للاختبار: زهرة خط على مقاس ٢٤×٣٢سم بدقة ٣٠٠dpi — أسود على أبيض،
    /// زي تصميم طباعة حقيقي، عشان الفيلم يطلع فيه تصميم فعلاً مش صفحة فاضية.
    /// </summary>
    private static byte[] SilkArtwork()
    {
        const float widthMm = 240f, heightMm = 320f;
        const int dpi = 300;
        var width = (int)Math.Round(widthMm / 25.4f * dpi);
        var height = (int)Math.Round(heightMm / 25.4f * dpi);

        using var bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.White);

            var cx = width / 2f;
            var cy = height / 2f;
            var radius = Math.Min(width, height) * 0.42f;
            var stroke = 1.1f * dpi / 25.4f;

            using var line = new SKPaint
            {
                Color = SKColors.Black, IsStroke = true, StrokeWidth = stroke, IsAntialias = false
            };
            using var hair = new SKPaint
            {
                Color = SKColors.Black, IsStroke = true, StrokeWidth = stroke * 0.45f, IsAntialias = false
            };

            // إطار الطباعة
            canvas.DrawRect(stroke * 4, stroke * 4, width - (stroke * 8), height - (stroke * 8), hair);

            // دوائر الزهرة
            foreach (var scale in new[] { 0.34f, 0.62f, 0.88f, 1f })
                canvas.DrawCircle(cx, cy, radius * scale, scale > 0.9f ? hair : line);

            // وريقات مشعّة من المركز
            for (var i = 0; i < 16; i++)
            {
                var angle = (float)(i * Math.PI * 2 / 16);
                var inner = radius * 0.12f;
                var outer = radius * 0.94f;
                var bend = radius * 0.30f;
                var dx = (float)Math.Cos(angle);
                var dy = (float)Math.Sin(angle);
                var px = -dy;
                var py = dx;

                // SKPath.CubicTo بقى obsolete في SkiaSharp الجديد (بيقول استخدم SKPathBuilder)
                // والرسم زي ما هو — بنسكت التحذير بدل ما نغيّر شكل الورق.
#pragma warning disable CS0618
                using var petal = new SKPath();
                petal.MoveTo(cx + (dx * inner), cy + (dy * inner));
                petal.CubicTo(
                    cx + (dx * inner) + (px * bend), cy + (dy * inner) + (py * bend),
                    cx + (dx * outer) + (px * bend), cy + (dy * outer) + (py * bend),
                    cx + (dx * outer), cy + (dy * outer));
                petal.CubicTo(
                    cx + (dx * outer) - (px * bend), cy + (dy * outer) - (py * bend),
                    cx + (dx * inner) - (px * bend), cy + (dy * inner) - (py * bend),
                    cx + (dx * inner), cy + (dy * inner));
                canvas.DrawPath(petal, hair);
#pragma warning restore CS0618
            }

            // سطر اسم التصميم تحت الزهرة (خطوط فقط — النص العربي بيتطبع من الورق مش من الصورة)
            var baseline = cy + radius + (stroke * 14);
            canvas.DrawLine(cx - (radius * 0.55f), baseline, cx + (radius * 0.55f), baseline, line);
            canvas.DrawLine(cx - (radius * 0.30f), baseline + (stroke * 6), cx + (radius * 0.30f), baseline + (stroke * 6), hair);
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static DepartmentCardPaperModel SewingCard() => new(
        Company, "الخياطة", "SW", "0057", new DateOnly(2026, 12, 24),
        Strip(("الكمية", "98 قطعة"), ("الموديل", "320"), ("العمال", "6"), ("سعر القطعة", "17.50")),
        null,
        new List<PaperTable>
        {
            Table(new[]
            {
                new PaperColumn("لون الخام", 110), new PaperColumn("S", 50, true), new PaperColumn("M", 50, true),
                new PaperColumn("L", 50, true), new PaperColumn("XL", 50, true), new PaperColumn("الإجمالي", 70, true)
            },
                new[] { "أوف وايت", "20", "30", "30", "18", "98" }),
            Table(new[]
            {
                new PaperColumn("المقاس", 80, true), new PaperColumn("الطول", 70, true), new PaperColumn("العرض", 70, true),
                new PaperColumn("الكم", 70, true), new PaperColumn("ملاحظة", 160)
            },
                new[] { "M", "72", "54", "23", "المقاس المعتمد" },
                new[] { "L", "74", "56", "24", string.Empty })
        },
        Table(new[]
        {
            new PaperColumn("الفحص", 150), new PaperColumn("النتيجة", 100),
            new PaperColumn("الفحص", 150), new PaperColumn("النتيجة", 100)
        },
            new[] { "المقاس", "مطابق", "الحياكة", "سليمة" },
            new[] { "اللون", "مطابق", "النظافة", "سليم" },
            new[] { "الليبل", "موجود", "التالف", "2" }),
        "الأجر = Σ(الكمية × سعر القطعة) = 1715.00 ج.م",
        Signatures, Footer);

    private static CostSheetPaperModel CostSheet() => new(
        Company, "CS-1460", new DateOnly(2026, 12, 24), "ورشة النور للملابس", "قميص كلاسيك — 320",
        Strip(("تكلفة القطعة", "116.72"), ("سعر البيع", "145.00"), ("الربح", "28.28"), ("الهامش", "19.5٪")),
        Table(new[]
        {
            new PaperColumn("البند", 220), new PaperColumn("التكلفة للقطعة", 110, true), new PaperColumn("ملاحظة", 170)
        },
            new[] { "الخام", "62.00", "قطن 180" },
            new[] { "الطباعة", "22.50", "٣ ألوان" },
            new[] { "الخياطة", "17.50", "٦ عمال" },
            new[] { "التشطيب والتغليف", "8.00", string.Empty },
            new[] { "مصروفات غير مباشرة", "6.72", "٦٪" }),
        Table(new[]
        {
            new PaperColumn("السيناريو", 160), new PaperColumn("السعر", 90, true),
            new PaperColumn("الربح", 90, true), new PaperColumn("الهامش", 80, true)
        },
            new[] { "الحالي", "145.00", "28.28", "19.5٪" },
            new[] { "خصم 5٪", "137.75", "21.03", "15.3٪" },
            new[] { "خصم 10٪", "130.50", "13.78", "10.6٪" }),
        "نقطة التعادل = التكاليف الثابتة ÷ (السعر − التكلفة المتغيرة) = 118 قطعة.",
        Signatures, Footer, 116.72m);

    private static WarehouseIssuePaperModel Warehouse() => new(
        Company, "WI-0388", new DateOnly(2026, 12, 24), "قسم الخياطة", "WO-1460",
        "أحمد السيد", "محمود عبد الله",
        Strip(("أصناف", "3"), ("قيمة", "4,120.00"), ("أمر شغل", "1460")),
        Table(new[]
        {
            new PaperColumn("الصنف", 170), new PaperColumn("المطلوب", 75, true),
            new PaperColumn("المصروف", 75, true), new PaperColumn("الرصيد بعد", 85, true), new PaperColumn("ملاحظة", 95)
        },
            new[] { "قماش قطن 180", "105", "105", "240", "متر" },
            new[] { "خيط بوليستر أبيض", "12", "12", "38", "بكرة" },
            new[] { "أزرار 18L", "400", "400", "1,600", "قطعة" }),
        "الصرف بموجب أمر الشغل المذكور.",
        Signatures, Footer, 4120.00m);

    /// <summary>
    /// القسيمة بنفس مسار الشاشة: المبلغ بالحروف من Tafqeet نفسه (مش نص مكتوب في العيّنة)،
    /// عشان اللي بيتشاف على الورق هو اللي المستخدم بيشوفه فعلًا.
    /// </summary>
    private static VoucherPaperModel Voucher(string title)
    {
        var amount = title == "قسيمة قبض" ? 5000m : 1250m;
        return new(
            Company, title, title == "قسيمة قبض" ? "RV-0912" : "PV-0744", new DateOnly(2026, 12, 24),
            "ورشة النور للملابس", amount,
            Tafqeet.Amount(amount),
            "تحويل بنكي", "الخزينة الرئيسية", "دفعة مقدمة من أمر 1460.",
            Signatures, Footer);
    }

    private static SalesReportPaperModel Report()
    {
        var months = new (string Label, decimal Revenue)[]
        {
            ("يناير", 42_100m), ("فبراير", 55_400m), ("مارس", 48_900m), ("أبريل", 61_200m),
            ("مايو", 58_300m), ("يونيو", 66_800m), ("يوليو", 72_400m), ("أغسطس", 69_100m),
            ("سبتمبر", 74_600m), ("أكتوبر", 81_300m), ("نوفمبر", 78_900m), ("ديسمبر", 90_200m)
        };

        return new SalesReportPaperModel(
            Company,
            "RPT-2026-12",
            "01–31/12/2026",
            "EGP",
            Revenue: 135_802.40m,
            Collected: 97_372.40m,
            Cost: 86_380.00m,
            OrderCount: 12,
            Pieces: 7_660,
            MarginPct: 36.4m,
            Months: months.Select(m => new ReportMonth(m.Label, m.Revenue)).ToList(),
            ChartInThousands: true,
            ChartHint: "12 شهرًا — بالألف جنيه",
            OrdersHint: "8 من 12 أمر",
            OrderRows: new[]
            {
                new ReportOrderRow("1460", "حمزة وير", "280", "6,160.00", "3,587.34", "41.8٪"),
                new ReportOrderRow("1459", "النور للنجارة", "620", "13,640.00", "8,930.00", "34.5٪"),
                new ReportOrderRow("1458", "مصنع الدلتا", "1,200", "26,400.00", "17,160.00", "35.0٪"),
                new ReportOrderRow("1457", "شركة الأمل", "480", "10,560.00", "6,757.00", "36.0٪"),
                new ReportOrderRow("1456", "مؤسسة الرياض", "900", "19,800.00", "12,870.00", "35.0٪"),
                new ReportOrderRow("1455", "حمزة وير", "340", "7,480.00", "4,860.00", "35.0٪"),
                new ReportOrderRow("1454", "بيت الأناقة", "760", "16,720.00", "10,868.00", "35.0٪"),
                new ReportOrderRow("1453", "التوحيد", "1,100", "24,200.00", "15,730.00", "35.0٪")
            },
            DueCurrent: 27_630.00m,
            DueOverdue: 10_800.00m,
            DueCurrentCount: 4,
            DueOverdueCount: 2,
            ReceivablesHint: "أعمار الديون · 4 جارية و2 متأخرة",
            Customers: new[]
            {
                new ReportCustomerRow("مصنع الدلتا", "1", "1,200", "26,400.00", "19.4٪"),
                new ReportCustomerRow("التوحيد", "1", "1,100", "24,200.00", "17.8٪"),
                new ReportCustomerRow("مؤسسة الرياض", "1", "900", "19,800.00", "14.6٪"),
                new ReportCustomerRow("بيت الأناقة", "1", "760", "16,720.00", "12.3٪"),
                new ReportCustomerRow("شركة الأمل", "1", "480", "10,560.00", "7.8٪")
            },
            CustomersHint: "أعلى 5 عملاء بالإيراد",
            Note: "المتأخر 10,800.00 على 2 فاتورة — أقدم استحقاق 14/11/2026.",
            Signatures: ReportSignatures,
            PrintedBy: "محمد علام");
    }

    private static DeliveryPaperModel Delivery() => new(
        Company, "DN-0231", new DateOnly(2026, 12, 24), "ورشة النور للملابس",
        "شارع الجيش — طنطا", "01098765432", "WO-1460", "نقل علام",
        Strip(("القطع", "98"), ("الكراتين", "5"), ("الطريقة", "نقل خاص")),
        Table(new[]
        {
            new PaperColumn("المقاس", 90, true), new PaperColumn("الكمية", 80, true),
            new PaperColumn("الكراتين", 80, true), new PaperColumn("الوزن التقديري", 110, true)
        },
            new[] { "S", "20", "1", "4.2" },
            new[] { "M", "30", "2", "6.3" },
            new[] { "L", "30", "1", "6.3" },
            new[] { "XL", "18", "1", "3.8" }),
        new[] { "فاتورة ضريبية", "أمر شغل", "شهادة فحص" },
        "استلمت البضاعة المذكورة أعلاه بحالة سليمة وبالعدد المذكور.",
        "أي نقص يُبلَّغ عنه خلال ٤٨ ساعة من الاستلام.",
        Signatures, Footer);

    /// <summary>كشف راتب موظف واحد — من مسير المرتبات (أهم ورق في المطبعة بعد الفاتورة).</summary>
    private static PayslipPaperModel Payslip() => new(
        Company, "ديسمبر 2026", "معتمد", "EMP-014", "فيصل عبد الرحمن", "الخياطة", "خياط", "بالقطعة",
        "12/03/2024",
        new PayslipAttendanceSummary(31, 26, 0, 5, 0, 12m, 35),
        new PayslipAmounts(
            Base: 4500.00m, Piecework: 1683.50m, Overtime: 220.00m, Allowance: 300.00m, Bonus: 150.00m,
            Gross: 6853.50m, Absence: 0m, Penalty: 50.00m, Loan: 400.00m, IncomeTax: 0m,
            EmployeeInsurance: 385.00m, EmployerInsurance: 0m, Net: 6018.50m, Disbursed: 6018.50m),
        LoanRemaining: 1600.00m, LeaveAvailable: 12m, LeaveUsed: 5m,
        Signatures: new[]
        {
            new PaperSignature("الموظف", true), new PaperSignature("الحسابات"), new PaperSignature("المدير")
        },
        FooterNote: "كشف راتب — ديسمبر 2026 · يُصرف مع مسير المرتبات");
}
