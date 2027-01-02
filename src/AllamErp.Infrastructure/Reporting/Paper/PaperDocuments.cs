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
                    table.ColumnsDefinition(columns =>
                    {
                        columns.ConstantColumn(20);
                        columns.RelativeColumn(3);
                        columns.ConstantColumn(58);
                        columns.ConstantColumn(74);
                        columns.ConstantColumn(42);
                        // 60 مش 52: «9,999,999.99» بعرض 48.8pt بخط Noto Naskh 8.5pt — الهامش
                        // كان 3.2pt بس، وأي خط أعرض أو حجم أكبر كان هيقص الرقم من أوله
                        // (والقص في الورق بيبان كرقم تاني، مش كخطأ). الـ8pt من عمود الوصف النسبي.
                        columns.ConstantColumn(60);
                        columns.ConstantColumn(64);
                    });

                    table.Header(header =>
                    {
                        foreach (var (title, numeric) in new[]
                                 {
                                     ("#", true), ("الوصف", false), ("اللون", false), ("المقاسات", false),
                                     ("الكمية", true), ("السعر", true), ("الإجمالي", true)
                                 })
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
                        table.Cell().BorderBottom(0.4f).BorderColor(Colors.Black).PaddingTop(2.4f).PaddingBottom(2.4f)
                            .Element(c => AllamPaperV2.Strong(c, Money(line.Total), 8.5f, rightAligned: false));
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
                        if (DiscountCaption(model) is { } caption)
                        {
                            col.Item().PaddingTop(2).Element(c => AllamPaperV2.Rtl(c, caption, 7f));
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
        var rows = new List<(string Label, string Value, bool Bold)>
        {
            (discounted ? "الصافي بعد الخصم" : "قبل الضريبة", Money(model.Subtotal), false)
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
    /// سطر تفصيل الخصم: بيبني «الإجمالي قبل الخصم» من **صافي ما قبل الخصم + ضريبته**،
    /// مش من الإجمالي بعد الخصم + الخصم. الاتنين بيدّوا نفس الرقم (٧٠٢٢٫٤٠)، لكن التفصيل
    /// لازم يطبع ٦١٦٠٫٠٠ و٨٦٢٫٤٠ — وإلا العميل بيجمع صافي بعد الخصم على ضريبته ويلاقي فرق.
    /// </summary>
    public static string? DiscountCaption(InvoicePaperModel model)
    {
        if (model.DiscountWithVat <= 0m) return null;

        var rate = model.VatRate;
        var vatOnDiscount = decimal.Round(model.DiscountWithVat * rate / (100m + rate), 2, MidpointRounding.AwayFromZero);
        var netDiscount = model.DiscountWithVat - vatOnDiscount;
        var preNet = model.Subtotal + netDiscount;
        var preVat = model.Vat + vatOnDiscount;
        // الإضافة جزء من الإجمالي قبل الخصم زي ما هي جزء من Total (Total = Subtotal + Addition + Vat).
        // بدونها بلوك «قبل الخصم» بيرجع مش بيركّب على أي فاتورة فيها إضافة.
        var preTotal = preNet + preVat + model.AdditionAmount;

        // الإضافة بتتكتب في التفصيل كمان: القارئ بيجمع اللي بين القوسين ويقارن بالإجمالي،
        // فلو الإضافة مش مذكورة بيرجع فرق تاني.
        var parts = model.AdditionAmount > 0m
            ? $"(صافي {Money(preNet)} + إضافات {Money(model.AdditionAmount)} + ضريبة {Money(preVat)})"
            : $"(صافي {Money(preNet)} + ضريبة {Money(preVat)})";
        return $"الخصم شامل الضريبة {Money(model.DiscountWithVat)} — الإجمالي قبل الخصم {Money(preTotal)} {parts}";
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
