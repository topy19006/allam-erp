using System.Globalization;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace AllamErp.Infrastructure.Reporting.Paper;

/// <summary>شهر في رسمة الإيراد الشهري: الاسم والمبلغ.</summary>
public sealed record ReportMonth(string Label, decimal Revenue);

/// <summary>سطر أمر في جدول أوامر الشهر — الأرقام جاهزة من الخدمة كنصوص مطبوعة.</summary>
public sealed record ReportOrderRow(
    string Number,
    string Customer,
    string Qty,
    string Revenue,
    string Collected,
    string Margin);

/// <summary>سطر عميل في جدول أفضل العملاء.</summary>
public sealed record ReportCustomerRow(
    string Name,
    string Orders,
    string Qty,
    string Revenue,
    string Share);

/// <summary>
/// تقرير المبيعات والإنتاج بالتصميم المعتمد: أربعة أرقام رئيسية، الإيراد الشهري ١٢ شهرًا بأعمدة
/// مفرّغة (أقل حبر)، أوامر الشهر، المستحقات (جاري/متأخر/إجمالي)، أفضل العملاء، وتوقيعات.
/// صفحة A4 واحدة، أسود فقط، والحبر تحت ٢٪.
/// </summary>
public sealed record SalesReportPaperModel(
    PaperCompany Company,
    string Number,
    string PeriodLabel,
    string Currency,
    decimal Revenue,
    decimal Collected,
    decimal Cost,
    int OrderCount,
    int Pieces,
    decimal MarginPct,
    IReadOnlyList<ReportMonth> Months,
    bool ChartInThousands,
    string ChartHint,
    string OrdersHint,
    IReadOnlyList<ReportOrderRow> OrderRows,
    decimal DueCurrent,
    decimal DueOverdue,
    int DueCurrentCount,
    int DueOverdueCount,
    string ReceivablesHint,
    IReadOnlyList<ReportCustomerRow> Customers,
    string CustomersHint,
    string? Note,
    IReadOnlyList<PaperSignature> Signatures,
    string? PrintedBy = null)
{
    /// <summary>إجمالي المستحق = الجاري + المتأخر.</summary>
    public decimal DueTotal => DueCurrent + DueOverdue;
}

/// <summary>
/// مولّد تقرير المبيعات والإنتاج على نظام التصميم <see cref="AllamPaperV2"/>:
/// كل القياسات من المواصفة المعتمدة (هيدر 13.9مم، عنوان 19pt/700، جداول 6.6pt بخطوط 0.6/0.25pt،
/// أرقام لاتينية ثابتة العرض بمحاذاة شمال، توقيعات 21مم، تذييل باسم الورقة ورقم الصفحة).
/// </summary>
public static class PaperReports
{
    // ===== قياسات الصفحة =====
    private const float ContentWidthMm = AllamPaperV2.ContentWidthMm;   // 184مم
    private const float ChartAreaMm = 48f;                              // ارتفاع منطقة الأعمدة
    private const float ChartLabelMm = 5f;                              // مساحة الرقم فوق العمود
    private const float NotesHeightMm = 45f;                            // صندوق الملاحظات — بياخد الفراغ المتبقي

    public static IDocument Sales(SalesReportPaperModel model) => Document.Create(container =>
    {
        // ===== صفحة ١: الهوية والعنوان والأرقام الرئيسية والإيراد الشهري وأوامر الشهر =====
        container.Page(page =>
        {
            AllamPaper.Setup(page);

            page.Content().Column(column =>
            {
                column.Item().Element(c => AllamPaperV2.Identity(c, model.Company));

                column.Item().Element(c => AllamPaperV2.Title(c, "تقرير المبيعات والإنتاج",
                    "SALES & PRODUCTION REPORT",
                    ("الفترة", AllamPaper.Ltr(model.PeriodLabel)),
                    ("رقم التقرير", model.Number),
                    ("العملة", model.Currency)));

                column.Item().Element(c => AllamPaperV2.CellRow(c,
                    ("الإيراد", Money(model.Revenue)),
                    ("الأوامر", model.OrderCount.ToString(CultureInfo.InvariantCulture)),
                    ("القطع المنتجة", model.Pieces.ToString("N0", CultureInfo.InvariantCulture)),
                    ("هامش الربح", Pct(model.MarginPct))));

                column.Item().Element(c => AllamPaperV2.Section(c, "01", "الإيراد الشهري", model.ChartHint));
                column.Item().PaddingTop(1.2f, Unit.Millimetre).Element(c => RevenueChart(c, model));

                column.Item().Element(c => AllamPaperV2.Section(c, "02", "أوامر الشهر", model.OrdersHint));
                if (model.OrderRows.Count == 0)
                    column.Item().Element(c => AllamPaperV2.Caption(c, "مفيش أوامر مسجّلة في الفترة دي."));
                else
                    column.Item().Element(c => OrdersTable(c, model.OrderRows));
            });

            AllamPaperV2.Footer(page, "تقرير المبيعات والإنتاج", model.Number,
                DateTime.Now.ToString("dd/MM/yyyy · HH:mm", CultureInfo.InvariantCulture), model.PrintedBy);
        });

        // ===== صفحة ٢: المستحقات وأفضل العملاء والملاحظات والتوقيعات =====
        container.Page(page =>
        {
            AllamPaper.Setup(page);

            page.Content().Column(column =>
            {
                column.Item().Row(row =>
                {
                    row.RelativeItem().Element(c => AllamPaperV2.Strong(c, "تقرير المبيعات والإنتاج", 13f, rightAligned: true));
                    row.AutoItem().Element(c => AllamPaperV2.Caption(c,
                        $"الفترة {model.PeriodLabel} · {model.Number}"));
                });
                column.Item().PaddingTop(1.6f, Unit.Millimetre).LineHorizontal(0.35f).LineColor(Colors.Black);

                column.Item().Element(c => AllamPaperV2.Section(c, "03", "المستحقات", model.ReceivablesHint));
                column.Item().Element(c => AllamPaperV2.CellRow(c,
                    ("جاري — أقل من 30 يوم", Money(model.DueCurrent)),
                    ("متأخر — أكثر من 30 يوم", Money(model.DueOverdue)),
                    ("إجمالي المستحق", Money(model.DueTotal))));

                column.Item().Element(c => AllamPaperV2.Section(c, "04", "أفضل العملاء", model.CustomersHint));
                if (model.Customers.Count == 0)
                    column.Item().Element(c => AllamPaperV2.Caption(c, "مفيش فواتير في الفترة دي."));
                else
                    column.Item().Element(c => CustomersTable(c, model.Customers));

                // صندوق الملاحظات بارتفاع ثابت — الفراغ اللي فاضل بياخده قبل التوقيعات
                column.Item().PaddingTop(3f, Unit.Millimetre).Height(NotesHeightMm, Unit.Millimetre)
                    .Border(0.3f).BorderColor(Colors.Black).Padding(2f, Unit.Millimetre)
                    .Column(box =>
                    {
                        box.Item().Element(c => AllamPaperV2.Caption(c, "ملاحظات"));
                        box.Item().PaddingTop(1f, Unit.Millimetre).Element(c =>
                        {
                            if (string.IsNullOrWhiteSpace(model.Note))
                                AllamPaperV2.Caption(c, "مساحة مكتوبة باليد — أي ملاحظة على الفترة أو التحصيل تُكتب هنا ويُوقّع عليها.");
                            else
                                AllamPaperV2.Rtl(c, model.Note!, 6.6f);
                        });
                    });

                column.Item().PaddingTop(4f, Unit.Millimetre).Element(c => SignatureBoxes(c, model.Signatures));
            });

            AllamPaperV2.Footer(page, "تقرير المبيعات والإنتاج", model.Number,
                DateTime.Now.ToString("dd/MM/yyyy · HH:mm", CultureInfo.InvariantCulture), model.PrintedBy);
        });
    });

    /// <summary>الإيراد الشهري: ١٢ عمود مفرّغ، الرقم فوق العمود واسم الشهر تحته — أقل حبر وأوضح قراءة.</summary>
    private static void RevenueChart(IContainer container, SalesReportPaperModel model)
    {
        var months = model.Months;
        if (months.Count == 0) return;

        var peak = months.Max(m => m.Revenue);
        var unit = model.ChartInThousands ? 1000m : 1m;
        var usableMm = ChartAreaMm - ChartLabelMm;

        container.Column(col =>
        {
            col.Item().Row(row =>
            {
                foreach (var month in months)
                {
                    var height = peak <= 0 ? 0f : (float)((double)(month.Revenue / peak) * usableMm);
                    if (month.Revenue > 0 && height < 1.5f) height = 1.5f;
                    if (height > usableMm - ChartLabelMm) height = usableMm - ChartLabelMm;
                    var barMm = Math.Max(height, 0.9f);

                    row.RelativeItem().PaddingHorizontal(1.2f, Unit.Millimetre).Column(cell =>
                    {
                        // الرقم فوق العمود في المساحة الفاضية — والعمود نفسه إطار مفرّغ (أقل حبر).
                        cell.Item().Height(usableMm - barMm, Unit.Millimetre)
                            .AlignBottom().AlignCenter().PaddingBottom(0.5f, Unit.Millimetre)
                            .Element(c => AllamPaperV2.LtrText(c, BarLabel(month.Revenue / unit), 4.6f, bold: true));

                        cell.Item().Height(barMm, Unit.Millimetre)
                            .Border(0.4f).BorderColor(Colors.Black).Background(Colors.White);
                    });
                }
            });

            col.Item().PaddingTop(1f, Unit.Millimetre).Row(row =>
            {
                foreach (var month in months)
                    row.RelativeItem().PaddingHorizontal(1.2f, Unit.Millimetre)
                        .AlignCenter().Element(c => AllamPaperV2.Caption(c, month.Label));
            });
        });
    }

    /// <summary>أوامر الشهر: الأمر، العميل، القطع، الإيراد، المتحقق، الهامش — الأرقام بمحاذاة شمال.</summary>
    private static void OrdersTable(IContainer container, IReadOnlyList<ReportOrderRow> rows)
    {
        var widths = new[] { 26f, 57f, 20f, 30f, 30f, 20f };
        var titles = new[] { "الأمر", "العميل", "القطع", "الإيراد", "المتحقق", "الهامش" };
        var numeric = new[] { false, false, true, true, true, true };

        container.Table(table =>
        {
            table.ColumnsDefinition(columns =>
            {
                foreach (var width in widths) columns.ConstantColumn(width, Unit.Millimetre);
            });

            table.Header(header =>
            {
                for (var i = 0; i < titles.Length; i++)
                    header.Cell().BorderBottom(0.6f).BorderColor(Colors.Black)
                        .PaddingTop(1.6f).PaddingBottom(2.2f)
                        .Element(c => AllamPaperV2.Caption(c, titles[i]));
            });

            foreach (var row in rows)
            {
                var values = new[] { row.Number, row.Customer, row.Qty, row.Revenue, row.Collected, row.Margin };
                for (var i = 0; i < values.Length; i++)
                {
                    var cell = table.Cell().BorderBottom(0.25f).BorderColor(Colors.Black)
                        .PaddingTop(1.2f).PaddingBottom(1.4f).PaddingHorizontal(2f, Unit.Millimetre);

                    if (numeric[i])
                        cell.AlignLeft().Element(c => AllamPaperV2.LtrText(c, values[i], 6.6f));
                    else if (i == 1)
                        cell.Element(c => AllamPaperV2.Strong(c, values[i], 6.6f, rightAligned: true));
                    else
                        cell.Element(c => AllamPaperV2.LtrText(c, values[i], 6.6f, bold: true));
                }
            }
        });
    }

    /// <summary>أفضل العملاء: العميل، عدد الأوامر، القطع، الإيراد، ونسبته من إيراد الفترة.</summary>
    private static void CustomersTable(IContainer container, IReadOnlyList<ReportCustomerRow> rows)
    {
        var widths = new[] { 75f, 22f, 24f, 32f, 30f };
        var titles = new[] { "العميل", "أوامر", "قطع", "إيراد", "نسبة" };
        var numeric = new[] { false, true, true, true, true };

        container.Table(table =>
        {
            table.ColumnsDefinition(columns =>
            {
                foreach (var width in widths) columns.ConstantColumn(width, Unit.Millimetre);
            });

            table.Header(header =>
            {
                for (var i = 0; i < titles.Length; i++)
                    header.Cell().BorderBottom(0.6f).BorderColor(Colors.Black)
                        .PaddingTop(1.6f).PaddingBottom(2.2f)
                        .Element(c => AllamPaperV2.Caption(c, titles[i]));
            });

            foreach (var row in rows)
            {
                var values = new[] { row.Name, row.Orders, row.Qty, row.Revenue, row.Share };
                for (var i = 0; i < values.Length; i++)
                {
                    var cell = table.Cell().BorderBottom(0.25f).BorderColor(Colors.Black)
                        .PaddingTop(1.2f).PaddingBottom(1.4f).PaddingHorizontal(2f, Unit.Millimetre);

                    if (numeric[i])
                        cell.AlignLeft().Element(c => AllamPaperV2.LtrText(c, values[i], 6.6f));
                    else
                        cell.Element(c => AllamPaperV2.Strong(c, values[i], 6.6f, rightAligned: true));
                }
            }
        });
    }

    /// <summary>
    /// خانات التوقيع: 3 خانات متساوية ارتفاع 21مم ملتصقة بأسفل المحتوى، وخط التوقيع على 7.4مم من أسفل الخانة.
    /// الارتفاعات ثابتة (مفيش Extend) عشان الخانة ما تتقسمش على صفحتين.
    /// </summary>
    private static void SignatureBoxes(IContainer container, IReadOnlyList<PaperSignature> signatures)
    {
        if (signatures.Count == 0) return;

        container.Row(row =>
        {
            foreach (var signature in signatures)
            {
                row.RelativeItem().PaddingRight(4f, Unit.Millimetre)
                    .Height(21f, Unit.Millimetre)
                    .Border(0.3f).BorderColor(Colors.Black)
                    .Padding(2.4f, Unit.Millimetre)
                    .Column(box =>
                    {
                        box.Item().Text(text =>
                        {
                            text.DefaultTextStyle(s => s.FontFamily(ArabicFonts.Family).FontSize(4.9f)
                                .FontColor(Colors.Black).Bold());
                            text.Span(signature.Title);
                        });

                        box.Item().Height(7f, Unit.Millimetre);
                        box.Item().LineHorizontal(0.3f).LineColor(Colors.Black);
                        box.Item().PaddingTop(0.6f, Unit.Millimetre)
                            .Element(c => AllamPaperV2.Caption(c, "التوقيع والتاريخ"));
                    });
            }
        });
    }

    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);

    private static string Pct(decimal value) => value.ToString("0.0", CultureInfo.InvariantCulture) + "%";

    private static string BarLabel(decimal value) => value.ToString("N0", CultureInfo.InvariantCulture);
}
