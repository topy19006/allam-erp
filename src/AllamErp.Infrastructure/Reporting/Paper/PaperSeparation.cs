using System.Globalization;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace AllamErp.Infrastructure.Reporting.Paper;

/// <summary>شبلونة واحدة على ورقة المحضر: رقمها وترتيبها في البرس وبياناتها الفنية.</summary>
public sealed record SeparationSheetChannel(
    int PressOrder,
    string Name,
    string Kind,
    string InkHex,
    string TechLine,
    string ToneLine,
    bool Tonal,
    string? PreviewPath);

/// <summary>
/// ورقة المحضر: التصميم اللي اتفصل، مقاسه على القماش، مكان السقوط، وترتيب الألوان —
/// وصفحة لكل شبلونة فيها شكلها وبياناتها. كلها أسود فقط، ومن غير أي تعبئة:
/// الخطوط رفيعة والشكل بيتطبع خطوط حرف بس (مش مساحة مليانة) عشان الورقة توفّر الحبر.
/// </summary>
public sealed record SeparationSheetModel(
    string Number,
    string DesignName,
    string Placement,
    double PrintWidthMm,
    double PrintHeightMm,
    string FilmPaper,
    bool Underlap,
    double UnderlapMm,
    double UnderlapAppliedMm,
    string Status,
    IReadOnlyList<SeparationSheetChannel> Channels,
    double InkGramsPerPiece,
    DateOnly Date);

public static class PaperSeparation
{
    /// <summary>أقصى عرض لصورة الشكل على الورقة — صغيرة بالقصد، الورقة دي للمراجعة مش للحرق.</summary>
    private const float OutlineWidthMm = 82f;

    private static string Mm(double value) => value.ToString("0.#", CultureInfo.InvariantCulture);

    private static string Mm2(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>
    /// سطر التحبير: المطلوب والفعلي. أقل من بكسل واحد على دقة الطباعة مفيش تحبير بالمليمتر،
    /// فالمحرك بيطبّق بكسل واحد والورقة بتقول الرقم الفعلي — مش الرقم اللي اتطلب.
    /// </summary>
    private static string UnderlapLine(SeparationSheetModel model)
    {
        if (!model.Underlap) return "مقفول";
        var applied = model.UnderlapAppliedMm;
        if (applied <= 0) return $"مفعّل — {Mm2(model.UnderlapMm)} مم (مفيش قناة اتوسّعت)";
        if (Math.Abs(applied - model.UnderlapMm) < 0.005) return $"مفعّل — {Mm2(applied)} مم";
        return $"مفعّل — طُلب {Mm2(model.UnderlapMm)} مم واتطبّق {Mm2(applied)} مم (أقل من بكسل على الدقة دي)";
    }

    /// <summary>
    /// سطر ترتيب الألوان على البرس: «01 Underbase → 02 Red → 03 Black».
    /// الخانة اللي بيتطبع فيها بتتظبط LTR من `AllamPaperV2.Section(..., hintLtr: true)` —
    /// علامات التضمين المخفية (U+202A … U+202C) مش بتتحترم في محرك الـPDF، والرقم اللي في أول
    /// كل لون بيقفز لآخر السطر، فالمطبوع بيقول «Underbase → 02 Red → 03 Black 01»
    /// والبرس بيقرا الترتيب غلط. الاختبار بيقفل ده.
    /// </summary>
    public static string PressOrderLine(IEnumerable<SeparationSheetChannel> channels)
    {
        var ordered = channels.OrderBy(c => c.PressOrder).ToList();
        return string.Join("  →  ", ordered.Select(c => $"{c.PressOrder:00} {c.Name}"));
    }

    /// <summary>سهم بين لونين — عنصر لوحده عشان ميبقاش جزء من نص فيه أكتر من مقطع.</summary>
    private static void PressOrderArrow(RowDescriptor row) =>
        row.AutoItem().PaddingHorizontal(1.4f, Unit.Millimetre).AlignMiddle()
            .Text("→").FontFamily(ArabicFonts.Family).FontSize(6f).FontColor(Colors.Black);

    /// <summary>«01 Underbase» — عنصر واحد نصه لاتيني خالص، فبيتطبع LTR مهما كان اتجاه الصفحة.</summary>
    private static void PressOrderItem(RowDescriptor row, SeparationSheetChannel channel) =>
        row.AutoItem().AlignMiddle()
            .Text($"{channel.PressOrder:00} {channel.Name}")
            .FontFamily(ArabicFonts.Family).FontSize(6f).Bold().FontColor(Colors.Black);

    public static IDocument TechnicianSheet(SeparationSheetModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var channels = model.Channels.OrderBy(c => c.PressOrder).ToList();
        var order = PressOrderLine(channels);

        return Document.Create(container =>
        {
            // ===== صفحة الملخص: ترتيب الألوان والمقاسات والسقوط =====
            container.Page(page =>
            {
                AllamPaper.Setup(page);
                page.Content().Column(column =>
                {
                    AllamPaperV2.Title(column.Item(), "ورقة شبلونات", "SCREEN SEPARATION SHEET",
                        ("الأمر", model.Number),
                        ("التاريخ", model.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)),
                        ("الحالة", model.Status));

                    column.Item().Element(c => AllamPaperV2.CellRow(c,
                        ("التصميم", model.DesignName),
                        ("مكان السقوط", model.Placement),
                        ("مقاس الطباعة", $"{Mm(model.PrintWidthMm)} × {Mm(model.PrintHeightMm)} مم"),
                        ("عدد الشبلونات", channels.Count.ToString(CultureInfo.InvariantCulture))));

                    // السطر بيتطبع عنصر عنصر (رقم + اسم لكل لون، وبينهم سهم) مش كنص واحد:
                    // أي نص فيه أكتر من مقطع لاتيني جوه صفحة RTL بيرتّب المقاطع غلط،
                    // والرقم اللي في أول السطر بيقفز لآخره. العناصر المنفصلة مفيش بينها bidi.
                    column.Item().Element(c => AllamPaperV2.Section(c, "01", "ترتيب الألوان على البرس",
                        order.Length > 0 ? null : "مفيش شبلونات"));
                    if (order.Length > 0)
                        // الصفحة نفسها RTL (ContentFromRightToLeft في AllamPaper.Setup)، فالـRow
                        // بيتعكس والنص بيورّث الاتجاه. الفرع ده بيتفتح LTR عشان الترتيب يبقى 1 → 2 → 3.
                        column.Item().ContentFromLeftToRight().PaddingTop(0.6f, Unit.Millimetre).Row(row =>
                        {
                            for (var i = 0; i < channels.Count; i++)
                            {
                                if (i > 0) PressOrderArrow(row);
                                PressOrderItem(row, channels[i]);
                            }
                        });

                    column.Item().PaddingTop(2).Table(table =>
                    {
                        table.ColumnsDefinition(columns =>
                        {
                            columns.ConstantColumn(16);
                            columns.RelativeColumn(3);
                            columns.RelativeColumn(2);
                            columns.RelativeColumn(3);
                            columns.ConstantColumn(34);
                        });

                        table.Header(header =>
                        {
                            foreach (var title in new[] { "#", "اللون", "النوع", "الشبلونة", "تغطية ٪" })
                                header.Cell().BorderBottom(0.8f).BorderColor(Colors.Black)
                                    .PaddingBottom(2).PaddingTop(1)
                                    .Element(c => AllamPaperV2.Caption(c, title));
                        });

                        foreach (var channel in channels)
                        {
                            table.Cell().BorderBottom(0.3f).BorderColor(Colors.Black).PaddingVertical(1.4f)
                                .Element(c => AllamPaperV2.LtrText(c, channel.PressOrder.ToString("00", CultureInfo.InvariantCulture), 7f));
                            table.Cell().BorderBottom(0.3f).BorderColor(Colors.Black).PaddingVertical(1.4f)
                                .Element(c => AllamPaperV2.Rtl(c, channel.Name, 7f, bold: true));
                            table.Cell().BorderBottom(0.3f).BorderColor(Colors.Black).PaddingVertical(1.4f)
                                .Element(c => AllamPaperV2.Rtl(c, channel.Tonal ? "تونال" : "سادة", 6.4f));
                            table.Cell().BorderBottom(0.3f).BorderColor(Colors.Black).PaddingVertical(1.4f)
                                .Element(c => AllamPaperV2.Rtl(c, channel.TechLine, 6.2f));
                            table.Cell().BorderBottom(0.3f).BorderColor(Colors.Black).PaddingVertical(1.4f)
                                .Element(c => AllamPaperV2.Rtl(c, channel.ToneLine, 5.6f));
                        }
                    });

                    column.Item().Element(c => AllamPaperV2.Section(c, "02", "التجهيز والتحبير"));

                    column.Item().Element(c => AllamPaperV2.FactRows(c,
                        ("ورق الفيلم", model.FilmPaper),
                        ("تحبير تحت الحروف", UnderlapLine(model)),
                        ("حبر القطعة (تقدير)", $"{model.InkGramsPerPiece:0.00} جم")));

                    column.Item().Element(c => AllamPaperV2.Notes(c, "ملاحظات المشغّل", null));

                    column.Item().Element(c => AllamPaperV2.Footer(page, "ورقة شبلونات", "SEP-SHEET",
                        DateTime.Now.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture), null));
                });
            });

            // ===== صفحة لكل شبلونة: شكلها وبياناتها =====
            foreach (var channel in channels)
            {
                container.Page(page =>
                {
                    AllamPaper.Setup(page);
                    page.Content().Column(column =>
                    {
                        AllamPaperV2.Title(column.Item(), $"شبلونة {channel.PressOrder:00} — {channel.Name}",
                            "SCREEN",
                            ("الأمر", model.Number),
                            ("الترتيب", $"{channel.PressOrder} من {channels.Count}"),
                            ("الحالة", model.Status));

                        column.Item().Element(c => AllamPaperV2.CellRow(c,
                            ("النوع", channel.Tonal ? "تونال (هافتون)" : "سادة"),
                            ("مكان السقوط", model.Placement),
                            ("مقاس الطباعة", $"{Mm(model.PrintWidthMm)} × {Mm(model.PrintHeightMm)} مم"),
                            ("ورق الفيلم", model.FilmPaper)));

                        column.Item().Element(c => AllamPaperV2.Section(c, "01", "بيانات الشبلونة", channel.TechLine));

                        column.Item().Element(c => AllamPaperV2.FactRows(c,
                            ("البيانات الفنية", channel.TechLine),
                            ("النقط", string.IsNullOrWhiteSpace(channel.ToneLine) ? "سادة — مفيش نقط" : channel.ToneLine),
                            ("الحبر", channel.InkHex)));

                        // الشكل خطوط حرف بس — التعبئة الكاملة بتشرب حبر ومش محتاجة للمراجعة.
                        var outline = LoadOutline(channel.PreviewPath);
                        if (outline is not null)
                        {
                            column.Item().PaddingTop(3).AlignCenter()
                                .Width(OutlineWidthMm, Unit.Millimetre)
                                .Image(outline).FitWidth();
                        }
                        else
                        {
                            column.Item().PaddingTop(3).Element(c => AllamPaperV2.Rtl(c,
                                "مفيش صورة للشبلونة دي — الفصل اتحفظ من غير معاينة.", 7f));
                        }

                        column.Item().Element(c => AllamPaperV2.Section(c, "02", "ترتيب الألوان", order));

                        column.Item().Element(c => AllamPaperV2.Footer(page, "ورقة شبلونات", "SEP-SHEET",
                            DateTime.Now.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture), null));
                    });
                });
            }
        });
    }

    public static void SaveTechnicianSheet(SeparationSheetModel model, string path)
    {
        var document = TechnicianSheet(model);
        document.GeneratePdf(path);
    }

    private static byte[]? LoadOutline(string? previewPath)
    {
        if (string.IsNullOrWhiteSpace(previewPath) || !File.Exists(previewPath)) return null;
        try
        {
            return PaperArtwork.Outline(File.ReadAllBytes(previewPath));
        }
        catch (IOException)
        {
            return null;
        }
    }
}
