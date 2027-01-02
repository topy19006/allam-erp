using System.Globalization;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace AllamErp.Infrastructure.Reporting.Paper;

/// <summary>
/// مستندات الورق المطبوع. كلها A4، أسود فقط، وكل نص ورقم جاي من البيانات أو محسوب —
/// مفيش حاجة مثبتة في التصميم.
/// </summary>
public static class PaperDocuments
{
    /// <summary>
    /// الفاتورة الضريبية بالتصميم المعتمد: هوية بعلامة المكعب، أقسام مرقّمة، إجمالي كبير،
    /// سجل الحركات، وخانات توقيع وختم. صفحة A4 واحدة، أسود فقط.
    /// </summary>
    public static IDocument Invoice(InvoicePaperModel model) => Document.Create(container =>
    {
        container.Page(page =>
        {
            AllamPaper.Setup(page);

            // ترويسة الصفحات اللي بعد الأولى: فاتورة ضريبية من صفحتين والتانية من غير رقمها
            // ولا اسمها مستند مش مقبول. الصفحة الأولى عندها الهوية والعنوان بالكامل.
            page.Header().SkipOnce().PaddingBottom(3).Row(row =>
            {
                row.RelativeItem().Text(text =>
                {
                    text.DefaultTextStyle(style => style.FontFamily(ArabicFonts.Family).FontSize(7).FontColor(Colors.Black));
                    text.Span(model.Company.Name + " · ");
                    text.Span($"{AllamErp.Domain.Entities.InvoiceKinds.TitleAr(model.Kind)} ").Bold();
                    text.Span(AllamPaper.Ltr(model.Number) + " · ");
                    text.Span(model.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture));
                });
                row.ConstantItem(60).AlignLeft().Text(text =>
                {
                    text.DefaultTextStyle(style => style.FontFamily(ArabicFonts.Family).FontSize(7).FontColor(Colors.Black));
                    text.Span("صفحة ");
                    text.CurrentPageNumber();
                    text.Span(" من ");
                    text.TotalPages();
                });
            });

            page.Content().Column(column =>
            {
                column.Item().Element(c => AllamPaperV2.Identity(c, model.Company));

                // العنوان بيتغير مع نوع الفاتورة: ضريبية · عادية · معفاة.
                column.Item().Element(c => AllamPaperV2.Title(c,
                    AllamErp.Domain.Entities.InvoiceKinds.TitleAr(model.Kind),
                    AllamErp.Domain.Entities.InvoiceKinds.TitleEn(model.Kind),
                    ("رقم الفاتورة", model.Number),
                    ("التاريخ", model.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)),
                    ("الاستحقاق", model.DueDate?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture))));

                column.Item().Element(c => AllamPaperV2.Section(c, "01", "بيانات العميل والأمر", model.Note));
                column.Item().Element(c => AllamPaperV2.CellRow(c,
                    ("العميل", model.CustomerName),
                    ("كود العميل", model.CustomerCode),
                    ("أمر الشغل", model.OrderNo),
                    ("الكمية", model.QtyTotal > 0 ? $"{model.QtyTotal:0.###} قطعة" : null)));

                // ===== ٠٢ البنود =====
                column.Item().Element(c => AllamPaperV2.Section(c, "02", "البنود",
                    $"{model.Lines.Count} بند · {model.Lines.Sum(l => l.Qty):0.###} قطعة"));

                column.Item().PaddingTop(2).Table(table =>
                {
                    // عمود «خصم» بيظهر بس لما يكون فيه خصم سطر فعلي — عمود فاضي على كل
                    // فاتورة بياخد عرض من الوصف من غير فايدة.
                    var hasLineDiscount = model.Lines.Any(l => l.Discount > 0m);

                    table.ColumnsDefinition(columns =>
                    {
                        columns.ConstantColumn(20);
                        columns.RelativeColumn(3);
                        columns.ConstantColumn(52);
                        columns.ConstantColumn(hasLineDiscount ? 62 : 72);
                        columns.ConstantColumn(42);
                        // 60 مش 52: «9,999,999.99» بعرض 48.8pt بخط Noto Naskh 8.5pt — الهامش
                        // كان 3.2pt بس، وأي خط أعرض أو حجم أكبر كان هيقص الرقم من أوله
                        // (والقص في الورق بيبان كرقم تاني، مش كخطأ). الـ8pt من عمود الوصف النسبي.
                        columns.ConstantColumn(60);
                        // عمود الخصم لازم يكون في تعريف الأعمدة كمان، مش في العناوين بس —
                        // عناوين أكتر من أعمدة بتكسر الجدول كله (الوصف بيتقص والأرقام تتلخبط).
                        if (hasLineDiscount) columns.ConstantColumn(52);
                        columns.ConstantColumn(64);
                    });

                    table.Header(header =>
                    {
                        var titles = new List<string> { "#", "الوصف", "اللون", "المقاسات", "الكمية", "السعر" };
                        if (hasLineDiscount) titles.Add("خصم");
                        // «الصافي قبل الضريبة» مش «الإجمالي»: العمود ده مش شامل الضريبة،
                        // و«إجمالي» جنبه ضريبة تحته بتتقري شامل وبتخلي العميل يجمع رقم أكبر من الصافي.
                        titles.Add("الصافي قبل الضريبة");

                        foreach (var title in titles)
                        {
                            header.Cell().BorderBottom(0.8f).BorderColor(Colors.Black)
                                .PaddingBottom(3).PaddingTop(2)
                                .Element(c => AllamPaperV2.Caption(c, title));
                        }
                    });

                    var index = 1;
                    foreach (var line in model.Lines)
                    {
                        table.Cell().BorderBottom(0.4f).BorderColor(Colors.Black).PaddingTop(2.4f).PaddingBottom(2.4f)
                            .Element(c => AllamPaperV2.LtrText(c, index.ToString(CultureInfo.InvariantCulture), 8.5f));
                        table.Cell().BorderBottom(0.4f).BorderColor(Colors.Black).PaddingTop(2.4f).PaddingBottom(2.4f)
                            .Element(c => AllamPaperV2.Strong(c, line.Description, 8.5f, rightAligned: true));
                        table.Cell().BorderBottom(0.4f).BorderColor(Colors.Black).PaddingTop(2.4f).PaddingBottom(2.4f)
                            .Element(c => AllamPaperV2.Rtl(c, line.Color ?? "—", 8.5f));
                        table.Cell().BorderBottom(0.4f).BorderColor(Colors.Black).PaddingTop(2.4f).PaddingBottom(2.4f)
                            .Element(c => AllamPaperV2.LtrText(c, line.Sizes ?? "—", 8.5f));
                        table.Cell().BorderBottom(0.4f).BorderColor(Colors.Black).PaddingTop(2.4f).PaddingBottom(2.4f)
                            .Element(c => AllamPaperV2.LtrText(c, line.Qty.ToString("0.###", CultureInfo.InvariantCulture), 8.5f));
                        table.Cell().BorderBottom(0.4f).BorderColor(Colors.Black).PaddingTop(2.4f).PaddingBottom(2.4f)
                            .Element(c => AllamPaperV2.LtrText(c, Money(line.UnitPrice), 8.5f));
                        if (hasLineDiscount)
                        {
                            table.Cell().BorderBottom(0.4f).BorderColor(Colors.Black).PaddingTop(2.4f).PaddingBottom(2.4f)
                                .Element(c => AllamPaperV2.LtrText(c, line.Discount > 0m ? Money(line.Discount) : "—", 8.5f));
                        }
                        // الصافي قبل الضريبة: مجموع العمود ده = الصافي المطبوع في السلّم بالقرش.
                        table.Cell().BorderBottom(0.4f).BorderColor(Colors.Black).PaddingTop(2.4f).PaddingBottom(2.4f)
                            .Element(c => AllamPaperV2.Strong(c, Money(line.Net ?? line.Total), 8.5f, rightAligned: false));
                        index++;
                    }
                });

                // ===== الإجمالي الكبير + المبلغ كتابةً =====
                column.Item().PaddingTop(4).Row(row =>
                {
                    row.RelativeItem().Column(col =>
                    {
                        AllamPaperV2.GrandTotal(col.Item(), "إجمالي الفاتورة", model.Total);
                        col.Item().PaddingTop(3).Element(c => AllamPaperV2.Caption(c, $"المبلغ كتابةً: {model.AmountInWords}"));
                    });

                    // السلّم جنب الإجمالي الكبير، عرضه ١٥٠ مش ٢٠٠: البلوك بيقرب من الإجمالي
                    // بدل ما يبقى ملزوق في حد الصفحة الشمال، من غير ما ياخد ارتفاع جديد
                    // (نقله تحت الإجمالي كان بيزوّد صفحة على الفاتورة الصغيرة).
                    row.ConstantItem(150).Column(col =>
                    {
                        // سلّم المجاميع من فوق لتحت على أساس واحد: صافي → ضريبة → الإجمالي.
                        foreach (var (label, value, bold) in TotalsRows(model))
                        {
                            TotalsLine(col, label, value, bold);
                        }
                        // تفصيل ما قبل الخصم: ٧pt مش ٤٫٦ — الحراري بيطبع نفس المعلومة ٩pt،
                        // والورق الأكبر مش المفروض يطبع أصغر.
                        foreach (var (label, value, bold) in DiscountRows(model))
                        {
                            TotalsLine(col, label, value, bold);
                        }
                        if (DiscountCaption(model) is { } caption)
                        {
                            col.Item().PaddingTop(1).Element(c => AllamPaperV2.Rtl(c, caption, 6.6f));
                        }
                    });
                });

                // ===== ٠٣ السداد =====
                var bank = model.Company.Bank.FirstOrDefault();
                column.Item().Element(c => AllamPaperV2.Section(c, "03", "السداد"));
                column.Item().Element(c => AllamPaperV2.FactRows(c,
                    ("البنك", bank?.Bank),
                    ("رقم الحساب", string.IsNullOrWhiteSpace(bank?.Account) ? null : AllamPaper.Ltr(bank!.Account!)),
                    ("IBAN", string.IsNullOrWhiteSpace(bank?.Iban) ? null : AllamPaper.Ltr(bank!.Iban!))));

                if (model.Terms is { Length: > 0 })
                    column.Item().PaddingTop(2).Element(c => AllamPaperV2.Caption(c, $"شروط: {model.Terms}"));

                // ===== ٠٤ الحركات على الفاتورة =====
                // العنوان والجدول كتلة واحدة: قسم مقسوم (عنوان في صفحة وجدوله في اللي بعدها) بيلبّس
                // الورقة، وعدد الصفحات مابيغيّرش عشان محدش ياخد باله. الارتفاع محسوب من عدد الصفوف
                // مش مخمّن: هيدر القسم ٢٢ + هيدر الجدول ١٦ + ١٥ لكل صف (حشو ٤٫٨ + سطر ٨pt) + ٨ هامش.
                var movementRows = 1 + (model.Payments?.Count ?? 0);
                column.Item().EnsureSpace(22f + 16f + movementRows * 15f + 8f).Column(movements =>
                {
                movements.Item().Element(c => AllamPaperV2.Section(c, "04", "الحركات على الفاتورة", "كل دفعة ومرجعها"));
                movements.Item().Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        columns.ConstantColumn(58);
                        columns.RelativeColumn(3);
                        columns.ConstantColumn(84);
                        columns.ConstantColumn(62);
                        columns.ConstantColumn(62);
                        columns.ConstantColumn(66);
                    });

                    table.Header(header =>
                    {
                        foreach (var title in new[] { "التاريخ", "البيان", "المرجع", "مدين", "دائن", "المتبقي" })
                            header.Cell().BorderBottom(0.8f).BorderColor(Colors.Black).PaddingBottom(3).PaddingTop(2)
                                .Element(c => AllamPaperV2.Caption(c, title));
                    });

                    table.Cell().BorderBottom(0.4f).BorderColor(Colors.Black).PaddingTop(2.4f).PaddingBottom(2.4f)
                        .Element(c => AllamPaperV2.LtrText(c, model.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture), 8f));
                    table.Cell().BorderBottom(0.4f).BorderColor(Colors.Black).PaddingTop(2.4f).PaddingBottom(2.4f)
                        .Element(c => AllamPaperV2.Rtl(c, $"فاتورة {model.Number}", 8f));
                    table.Cell().BorderBottom(0.4f).BorderColor(Colors.Black).PaddingTop(2.4f).PaddingBottom(2.4f)
                        .Element(c => AllamPaperV2.LtrText(c, model.OrderNo ?? "—", 8f));
                    table.Cell().BorderBottom(0.4f).BorderColor(Colors.Black).PaddingTop(2.4f).PaddingBottom(2.4f)
                        .Element(c => AllamPaperV2.LtrText(c, Money(model.Total), 8f));
                    table.Cell().BorderBottom(0.4f).BorderColor(Colors.Black).PaddingTop(2.4f).PaddingBottom(2.4f)
                        .Element(c => AllamPaperV2.LtrText(c, "—", 8f));
                    table.Cell().BorderBottom(0.4f).BorderColor(Colors.Black).PaddingTop(2.4f).PaddingBottom(2.4f)
                        .Element(c => AllamPaperV2.LtrText(c, Money(model.Total), 8f));

                    foreach (var payment in model.Payments ?? Array.Empty<InvoicePaymentRow>())
                    {
                        table.Cell().BorderBottom(0.4f).BorderColor(Colors.Black).PaddingTop(2.4f).PaddingBottom(2.4f)
                            .Element(c => AllamPaperV2.LtrText(c, payment.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture), 8f));
                        table.Cell().BorderBottom(0.4f).BorderColor(Colors.Black).PaddingTop(2.4f).PaddingBottom(2.4f)
                            .Element(c => AllamPaperV2.Rtl(c, payment.Statement, 8f));
                        table.Cell().BorderBottom(0.4f).BorderColor(Colors.Black).PaddingTop(2.4f).PaddingBottom(2.4f)
                            .Element(c => AllamPaperV2.LtrText(c, payment.Reference ?? "—", 8f));
                        table.Cell().BorderBottom(0.4f).BorderColor(Colors.Black).PaddingTop(2.4f).PaddingBottom(2.4f)
                            .Element(c => AllamPaperV2.LtrText(c, "—", 8f));
                        table.Cell().BorderBottom(0.4f).BorderColor(Colors.Black).PaddingTop(2.4f).PaddingBottom(2.4f)
                            .Element(c => AllamPaperV2.LtrText(c, Money(payment.Credit), 8f));
                        table.Cell().BorderBottom(0.4f).BorderColor(Colors.Black).PaddingTop(2.4f).PaddingBottom(2.4f)
                            .Element(c => AllamPaperV2.Strong(c, Money(payment.Balance), 8f, rightAligned: false));
                    }

                });
                });

                // ===== ٠٥ التسليم =====
                column.Item().Element(c => AllamPaperV2.Section(c, "05", "التسليم", "من أمر البيع"));
                column.Item().Element(c => AllamPaperV2.CellRow(c,
                    ("مكان التسليم", model.DeliveryPlace ?? model.CustomerAddress),
                    ("تاريخ التسليم", model.DeliveryDate?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)),
                    ("عدد الكراتين", model.Cartons?.ToString(CultureInfo.InvariantCulture)),
                    ("المندوب", model.DeliveryRep)));

                column.Item().Element(c => AllamPaperV2.Notes(c, "ملاحظات", null, 12f));

                column.Item().Element(c => AllamPaperV2.SignatureBoxes(c, model.Signatures));
            });

            AllamPaperV2.Footer(page,
                AllamErp.Domain.Entities.InvoiceKinds.TitleAr(model.Kind),
                AllamErp.Domain.Entities.InvoiceKinds.TitleEn(model.Kind),
                DateTime.Now.ToString("dd/MM/yyyy · HH:mm", CultureInfo.InvariantCulture), model.IssuedBy);
        });
    });

    /// <summary>
    /// سلّم المجاميع المطبوع على الفاتورة، بترتيب القراءة: الصافي → الضريبة → الإجمالي.
    /// مع خصم فاتورة الأساس هو الصافي **بعد** الخصم (نفس اللي InvoiceCalculator بيحسب عليه
    /// الضريبة)، عشان العمود كله يتقرا على أساس واحد.
    /// </summary>
    public static IReadOnlyList<(string Label, string Value, bool Bold)> TotalsRows(InvoicePaperModel model)
    {
        var rate = model.VatRate.ToString("0.##", CultureInfo.InvariantCulture);
        var discounted = model.DiscountWithVat > 0m;
        // اللافتة بتتبع أساس البيانات: لو الصافي المخزّن قبل الخصم، «بعد الخصم» بتكذب.
        var breakdown = PaperMoney.Breakdown(model);
        var rows = new List<(string Label, string Value, bool Bold)>
        {
            (discounted
                ? (breakdown.SubtotalIsPreDiscount ? "الصافي قبل الخصم" : "الصافي بعد الخصم")
                : "قبل الضريبة", Money(model.Subtotal), false)
        };
        // الإضافات سطر مستقل في السلّم. قاعدة النظام Total = Subtotal + Addition + Vat
        // (قيد CK_Invoices_Total)، فبدون السطر ده أي فاتورة فيها إضافة بتطبع
        // «صافي + ضريبة» مايساويش الإجمالي، والعميل مش لاقي فلوس الإضافة فين.
        if (model.AdditionAmount > 0m)
        {
            rows.Add(("إضافات", Money(model.AdditionAmount), false));
        }
        // التسمية قصيرة عن قصد: «ضريبة 15٪ على الصافي بعد الخصم» بتتكسّر على سطرين
        // وسطرها التاني ينزل تحت القيمة. السطر اللي فوقه بيقول «الصافي بعد الخصم» أصلاً.
        rows.Add(($"ضريبة {rate}٪", Money(model.Vat), false));
        rows.Add((discounted ? "الإجمالي بعد الخصم" : "الإجمالي", Money(model.Total), true));
        rows.Add(("المدفوع", Money(model.Paid), false));
        if (model.Credited > 0m)
        {
            rows.Add(("مرتجعات (إشعارات دائنة)", Money(model.Credited), false));
        }
        // المتبقي = الإجمالي − المدفوع − الإشعارات الدائنة، نفس قاعدة InvoiceDetail.Remaining.
        rows.Add(("المتبقي", Money(model.Total - model.Paid - model.Credited), true));
        return rows;
    }

    /// <summary>
    /// صفوف «ما قبل الخصم» على الفاتورة: الخصم شامل الضريبة، ثم الإجمالي قبل الخصم.
    /// كل تسمية في صفها مع رقمها (تسمية يمين، قيمة شمال) — قبل كده كانت جملة واحدة طويلة
    /// في سطر واحد، والعربي بيعيد ترتيب الأرقام جواها فتطلع التسمية جنب رقم مش بتاعها،
    /// وتظهر «الإجمالي بعد الخصم» مرتين بقيمتين.
    /// </summary>
    public static IReadOnlyList<(string Label, string Value, bool Bold)> DiscountRows(InvoicePaperModel model)
    {
        if (model.DiscountWithVat <= 0m) return Array.Empty<(string, string, bool)>();
        var breakdown = PaperMoney.Breakdown(model);
        return new[]
        {
            ("الخصم شامل الضريبة", Money(model.DiscountWithVat), false),
            ("الإجمالي قبل الخصم", Money(breakdown.PreTotal), true)
        };
    }

    /// <summary>
    /// تفصيل الإجمالي قبل الخصم: من إيه اتكوّن. الأرقام نفسها اللي بيطبعها الإيصال الحراري
    /// لنفس الفاتورة (صافي + إضافات + ضريبة) — الاتنين بيقروا من <see cref="PaperMoney.Breakdown"/>.
    /// </summary>
    public static string? DiscountCaption(InvoicePaperModel model)
    {
        if (model.DiscountWithVat <= 0m) return null;
        var breakdown = PaperMoney.Breakdown(model);
        var parts = model.AdditionAmount > 0m
            ? $"(صافي {Money(breakdown.PreNet)} + إضافات {Money(model.AdditionAmount)} + ضريبة {Money(breakdown.PreVat)})"
            : $"(صافي {Money(breakdown.PreNet)} + ضريبة {Money(breakdown.PreVat)})";
        return $"الإجمالي قبل الخصم = {parts}";
    }

    private static void TotalsLine(ColumnDescriptor column, string label, string value, bool bold = false)
    {
        column.Item().PaddingTop(2).Row(row =>
        {
            // ٨pt مش Caption (٤٫٦): تسمية السلّم بتتقري على ورق بيتسلّم لعميل.
            row.RelativeItem().AlignLeft().Element(c => AllamPaperV2.Rtl(c, label, 8f));
            // AlignRight: طرف القيمة اليمين ثابت مهما كان طول الرقم، فالمسافة بينها وبين
            // التسمية ثابتة. بـAlignLeft كان الطرف اليسار هو الثابت والفراغ يتغيّر مع الطول.
            row.ConstantItem(82).AlignRight().PaddingRight(6).Element(c => AllamPaperV2.LtrText(c, value, bold ? 9.5f : 8.5f, bold));
        });
    }

    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);
}
