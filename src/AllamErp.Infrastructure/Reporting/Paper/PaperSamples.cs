using QuestPDF.Fluent;
using QuestPDF.Infrastructure;
using SkiaSharp;

namespace AllamErp.Infrastructure.Reporting.Paper;

/// <summary>
/// نماذج بيانات واقعية لكل مستند — بتستخدمها أداة اللقطات والبوابة عشان تتأكد إن كل مستند
/// بيطلع صفحة A4 واحدة والحبر تحت الحد. مفيش أي بيانات مستخدم حقيقية هنا.
/// </summary>
/// <summary>نموذج مستند للفحص: صفحاته المتوقعة، ومنها كام صفحة فيلم (الفيلم مش بيتقاس عليه الحبر).</summary>
public sealed record PaperSample(string Name, string Title, IDocument Document, int Pages, int FilmPages = 0);

public static class PaperSamples
{
    private static readonly PaperCompany Company = new(
        "علام تكستايل",
        "ALLAM TEXTILE",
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
        new("01-invoice", "فاتورة ضريبية", PaperDocuments.Invoice(Invoice()), 1),
        new("02-workorder", "أمر شغل", PaperCards.WorkOrder(WorkOrder()), 1),
        new("03a-silk", "كارت سلك سكرين", PaperCards.DepartmentCard(silk), 1 + silkFilm, silkFilm),
        new("03b-sewing", "كارت خياطة", PaperCards.DepartmentCard(SewingCard()), 1),
        new("04-costsheet", "ورقة تكلفة", PaperSheets.CostSheet(CostSheet()), 1),
        new("05-warehouse", "إذن صرف مخزن", PaperSheets.WarehouseIssue(Warehouse()), 1),
        new("06-voucher", "قسيمة قبض", PaperCards.Voucher(Voucher("قسيمة قبض")), 1),
        new("06b-voucher-pay", "قسيمة دفع", PaperCards.Voucher(Voucher("قسيمة دفع")), 1),
        new("07-report", "تقرير المبيعات والإنتاج", PaperSheets.Report(Report()), 2),
        new("08-delivery", "إذن تسليم", PaperSheets.Delivery(Delivery()), 1),
    };
    }

    private static InvoicePaperModel Invoice()
    {
        var lines = new List<PaperLine>
        {
            new("تيشيرت رجالي — قطن 180 جم", 200, 22.00m, 4400.00m, "أبيض", "S · M · L · XL"),
            new("تيشيرت رجالي — قطن 180 جم", 60, 22.00m, 1320.00m, "أسود", "M · L · XL"),
            new("تيشيرت رجالي — قطن 180 جم", 20, 22.00m, 440.00m, "رمادي", "L")
        };

        var subtotal = lines.Sum(l => l.Total);
        var vat = Math.Round(subtotal * 0.14m, 2);

        return new InvoicePaperModel(Company, "INV-2026-0841", new DateOnly(2026, 12, 24), new DateOnly(2027, 1, 7),
            "حمزة وير", "312-445-908", "01098765432", "شارع الجيش — طنطا",
            "SO-2026-1460", lines, subtotal, 14m, vat, subtotal + vat, 2000m,
            "سبعة آلاف واثنان وعشرون جنيهًا وأربعون قرشًا فقط",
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
            IssuedBy: "محمد علام");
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
        Strip(("تكلفة القطعة", "116.72"), ("سعر البيع", "145.00"), ("الربح", "28.28"), ("الهامش", "19.5%")),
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
            new[] { "الحالي", "145.00", "28.28", "19.5%" },
            new[] { "خصم ٥٪", "137.75", "21.03", "15.3%" },
            new[] { "خصم ١٠٪", "130.50", "13.78", "10.6%" }),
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

    private static VoucherPaperModel Voucher(string title) => new(
        Company, title, title == "قسيمة قبض" ? "RV-0912" : "PV-0744", new DateOnly(2026, 12, 24),
        "ورشة النور للملابس", title == "قسيمة قبض" ? 5000m : 1250m,
        title == "قسيمة قبض" ? "خمسة آلاف جنيهًا فقط" : "ألف ومائتان وخمسون جنيهًا فقط",
        "تحويل بنكي", "الخزينة الرئيسية", "دفعة مقدمة من أمر 1460.",
        Signatures, Footer);

    private static ReportPaperModel Report() => new(
        Company, "تقرير المبيعات والإنتاج — ديسمبر 2026", new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31),
        Strip(("الإيراد", "184,500"), ("أوامر", "24"), ("قطع", "8,450"), ("الهامش", "21.4%")),
        Table(new[]
        {
            new PaperColumn("الأمر", 80), new PaperColumn("العميل", 160), new PaperColumn("القطع", 70, true),
            new PaperColumn("القيمة", 90, true), new PaperColumn("الحالة", 90)
        },
            new[] { "1460", "ورشة النور", "100", "19,230", "جاري" },
            new[] { "1455", "مؤسسة الرياض", "240", "34,800", "تم" },
            new[] { "1448", "براند ستايل", "180", "26,100", "تم" },
            new[] { "1441", "محل النور", "60", "8,700", "تم" }),
        Table(new[]
        {
            new PaperColumn("القسم", 150), new PaperColumn("إيراد", 100, true),
            new PaperColumn("تكلفة", 100, true), new PaperColumn("هامش", 90, true)
        },
            new[] { "السلك سكرين", "72,400", "54,300", "25.0%" },
            new[] { "الخياطة", "96,100", "78,200", "18.6%" },
            new[] { "التشطيب", "16,000", "12,900", "19.4%" }),
        Table(new[]
        {
            new PaperColumn("الفترة", 150), new PaperColumn("المبلغ", 100, true), new PaperColumn("النسبة", 90, true)
        },
            new[] { "جاري", "48,200", "42.6%" },
            new[] { "1–30 يوم", "31,500", "27.8%" },
            new[] { "31–60 يوم", "20,400", "18.0%" },
            new[] { "+60 يوم", "13,100", "11.6%" }),
        "أرقام الشهر مقارنة بالشهر الماضي: +8.2٪ في الإيراد.",
        Footer);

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
}
