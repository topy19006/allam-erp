using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace AllamErp.Infrastructure.Reporting.Paper;

/// <summary>
/// نظام تصميم الورق المعتمد — القياسات مأخوذة بالمللي من المواصفة المعتمدة (v1.0):
/// هوامش 13/13/10، عرض محتوى 184مم، هيدر 13.9مم، عنوان 19pt/700، أقسام مرقّمة،
/// جداول بخطوط رفيعة (0.6pt رأس / 0.25pt خلايا)، إجمالي 25pt، وتوقيعات 21مم أسفل الصفحة.
/// أسود فقط، وأرقام لاتينية ثابتة العرض.
/// </summary>
public static class AllamPaperV2
{
    /// <summary>سقف الحبر لكل صفحة مستند في التصميم الجديد.</summary>
    public const double TargetInkPercent = 2.0;

    /// <summary>عرض المحتوى الصافي بالمليمتر (210 − 13 − 13).</summary>
    public const float ContentWidthMm = 184f;

    /// <summary>علامة الشركة: مكعب بخطوط رفيعة 8.4×8.4مم.</summary>
    private const string CubeSvg = """
        <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 42 42" width="42" height="42">
          <g fill="none" stroke="#000000" stroke-width="1.5" stroke-linejoin="round" stroke-linecap="round">
            <path d="M21 2 L39 11.5 L39 30.5 L21 40 L3 30.5 L3 11.5 Z" />
            <path d="M21 2 L21 21 M21 21 L39 11.5 M21 21 L3 11.5 M21 21 L21 40" />
          </g>
        </svg>
        """;

    /// <summary>رأس الهوية: المكعب واسم العلامة على اليمين، وشبكة بيانات الشركة على الشمال.</summary>
    public static void Identity(IContainer container, PaperCompany company)
    {
        container.Column(outer =>
        {
            outer.Item().Row(row =>
            {
                row.RelativeItem().Row(brand =>
                {
                    brand.ConstantItem(15).Height(15).AlignTop().Svg(CubeSvg);

                    brand.RelativeItem().PaddingRight(8).Column(col =>
                    {
                        col.Item().Text(text =>
                        {
                            text.DefaultTextStyle(s => s.FontFamily(ArabicFonts.Family).FontSize(12.5f)
                                .FontColor(Colors.Black).SemiBold());
                            text.Span(string.IsNullOrWhiteSpace(company.Name) ? "علام" : company.Name);
                        });
                        if (!string.IsNullOrWhiteSpace(company.NameEn))
                            col.Item().PaddingTop(1.2f).Text(text =>
                            {
                                text.DefaultTextStyle(s => s.FontFamily(ArabicFonts.Family).FontSize(4.9f)
                                    .FontColor(Colors.Black).Bold());
                                text.Span(Track(company.NameEn!, 0.28f));
                            });
                        col.Item().PaddingTop(0.8f).Text(text =>
                        {
                            text.DefaultTextStyle(s => s.FontFamily(ArabicFonts.Family).FontSize(4.9f)
                                .FontColor(Colors.Black).SemiBold());
                            text.Span(Track("TEXTILE · PRINT", 0.16f));
                        });
                    });
                });

                row.ConstantItem(92, Unit.Millimetre).Column(grid =>
                {
                    // الخانة الفاضية بتختفي خالص — «—» في خانة السجل التجاري بتخلي العميل
                    // يفتكر البرنامج بيهيس. اللي الشركة مالياه بس هو اللي بيتطبع.
                    var facts = new List<(string Label, string Value)>();
                    if (!string.IsNullOrWhiteSpace(company.TaxId)) facts.Add(("البطاقة الضريبية", company.TaxId!));
                    if (!string.IsNullOrWhiteSpace(company.Cr)) facts.Add(("السجل التجاري", company.Cr!));
                    if (!string.IsNullOrWhiteSpace(company.Address)) facts.Add(("العنوان", company.Address!));
                    var phones = company.Phones.Count > 0 ? string.Join(" · ", company.Phones) : null;
                    if (!string.IsNullOrWhiteSpace(phones)) facts.Add(("التليفون", phones!));

                    for (var i = 0; i < facts.Count; i += 2)
                    {
                        var first = facts[i];
                        var second = i + 1 < facts.Count ? facts[i + 1] : default;
                        var hasSecond = i + 1 < facts.Count;
                        var rowItem = grid.Item();
                        if (i > 0) rowItem = rowItem.PaddingTop(1.4f, Unit.Millimetre);
                        rowItem.Row(r =>
                        {
                            r.RelativeItem().Element(c => Micro(c, first.Label, first.Value));
                            if (hasSecond)
                                r.RelativeItem().PaddingRight(6).Element(c => Micro(c, second.Label, second.Value));
                            else
                                r.RelativeItem();
                        });
                    }
                });
            });

            // خط فصل الهيدر: 0.9pt بعد 3.2مم
            outer.Item().PaddingTop(2.2f, Unit.Millimetre).LineHorizontal(0.9f).LineColor(Colors.Black);
        });
    }

    /// <summary>عنوان المستند 19pt على اليمين، وخانات الميتا على الشمال (رقم المستند في الوسط).</summary>
    public static void Title(IContainer container, string titleAr, string titleEn,
        params (string Label, string? Value)[] facts)
    {
        // الخانة الفاضية بتختفي — «—» في خانة «أمر الشراء» على إذن استلام مش مربوط
        // بتخلي الورقة تبان ناقصة، والصح إن الخانة ما تتطبعش أصلًا.
        facts = facts.Where(fact => !string.IsNullOrWhiteSpace(fact.Value)).ToArray();

        container.PaddingTop(3f, Unit.Millimetre).PaddingBottom(2f, Unit.Millimetre).Row(row =>
        {
            row.RelativeItem().Column(col =>
            {
                col.Item().Text(text =>
                {
                    text.DefaultTextStyle(s => s.FontFamily(ArabicFonts.Family).FontSize(19f)
                        .FontColor(Colors.Black).Bold());
                    text.Span(titleAr);
                });
                col.Item().PaddingTop(1.6f).Text(text =>
                {
                    text.DefaultTextStyle(s => s.FontFamily(ArabicFonts.Family).FontSize(5.2f)
                        .FontColor(Colors.Black).Bold());
                    text.Span(Track(titleEn, 0.26f));
                });
            });

            row.ConstantItem(96, Unit.Millimetre).Row(factsRow =>
            {
                // عرض كل خانة على قد أطول حاجة فيها. قبل كده كانوا متساويين، ورقم كارت طويل
                // زي «SILK-SC-2026-0204» كان بيتكسر على سطرين في ترويسة مستند رسمي.
                var weights = facts
                    .Select(f => (float)Math.Clamp(Math.Max(f.Value?.Length ?? 0, f.Label.Length + 2), 4, 24))
                    .ToArray();
                for (var i = 0; i < facts.Length; i++)
                {
                    var (label, value) = facts[i];
                    factsRow.RelativeColumn(weights[i]).PaddingRight(7f, Unit.Millimetre).Column(col =>
                    {
                        col.Item().Element(c => Caption(c, label));
                        col.Item().PaddingTop(0.6f, Unit.Millimetre).Text(text =>
                        {
                            text.DefaultTextStyle(s => s.FontFamily(ArabicFonts.Family).FontSize(8.2f)
                                .FontColor(Colors.Black).SemiBold());
                            // القيمة بتتعزل LTR: البطاقة الضريبية والتليفون أرقام بشرطات، ومن غير العزل بتطلع معكوسة.
                text.Span(AllamErp.Infrastructure.Reporting.PdfDocuments.Isolate(value) is { Length: > 0 } isolated
                    ? isolated
                    : string.Empty);
                        });
                    });
                }
            });
        });
    }

    /// <summary>عنوان قسم مرقّم: خانة رقم بإطار رفيع، عنوان 7.8pt، وسطر توضيحي على اليسار.</summary>
    public static void Section(IContainer container, string number, string title, string? hint = null, bool hintLtr = false)
    {
        container.PaddingTop(2.4f, Unit.Millimetre).PaddingBottom(1f, Unit.Millimetre).Row(row =>
        {
            row.AutoItem().Element(c => c
                .Border(0.4f).BorderColor(Colors.Black).CornerRadius(1)
                .PaddingVertical(0.2f, Unit.Millimetre).PaddingHorizontal(1.2f, Unit.Millimetre)
                .Text(number).FontFamily(ArabicFonts.Family).FontSize(5.4f).ExtraBold().FontColor(Colors.Black));

            row.AutoItem().PaddingRight(2.4f, Unit.Millimetre).AlignMiddle().Text(text =>
            {
                text.DefaultTextStyle(s => s.FontFamily(ArabicFonts.Family).FontSize(7.8f)
                    .FontColor(Colors.Black).Bold());
                text.Span(title);
            });

            if (!string.IsNullOrWhiteSpace(hint))
                row.RelativeItem().AlignMiddle().AlignLeft().Text(text =>
                {
                    // hintLtr: الخانة دي نصها لاتيني وأرقام (زي ترتيب الألوان على البرس)،
                    // فاتجاه الفقرة نفسه بيتثبت LTR — علامات التضمين المخفية (U+202A) مش بتتحترم
                    // في محرك الـPDF، والرقم اللي في أول السطر بيقفز لآخره.
                    text.DefaultTextStyle(s =>
                    {
                        var style = s.FontFamily(ArabicFonts.Family).FontSize(5.4f).FontColor(Colors.Black);
                        return hintLtr ? style.DirectionFromLeftToRight() : style;
                    });
                    text.Span(hint!);
                });
            else
                row.RelativeItem();
        });
    }

    /// <summary>صندوق بيانات بأعمدة متساوية: تسمية صغيرة فوق قيمة كبيرة، وفواصل رأسية رفيعة.</summary>
    public static void CellRow(IContainer container, params (string Label, string? Value)[] cells)
    {
        if (cells.Length == 0) return;

        container.Border(0.3f).BorderColor(Colors.Black).Row(row =>
        {
            for (var i = 0; i < cells.Length; i++)
            {
                var (label, value) = cells[i];
                var cell = row.RelativeItem();
                if (i > 0)
                    cell = cell.BorderRight(0.25f).BorderColor(Colors.Black);

                cell.PaddingVertical(1.2f, Unit.Millimetre).PaddingHorizontal(2.2f, Unit.Millimetre).Column(col =>
                {
                    col.Item().Element(c => Caption(c, label));
                    col.Item().PaddingTop(0.7f, Unit.Millimetre).Text(text =>
                    {
                        text.DefaultTextStyle(s => s.FontFamily(ArabicFonts.Family).FontSize(10.6f)
                            .FontColor(Colors.Black).Bold());
                        text.Span(value ?? "—");
                    });
                });
            }
        });
    }

    /// <summary>صفوف بيانات بعرض الصفحة: تسمية يمين وقيمة شمال، وفاصل رفيع بينها — زي صندوق السداد في التصميم.</summary>
    public static void FactRows(IContainer container, params (string Label, string? Value)[] rows)
    {
        if (rows.Length == 0) return;

        container.Column(col =>
        {
            foreach (var (label, value) in rows)
            {
                col.Item().BorderBottom(0.25f).BorderColor(Colors.Black)
                    .PaddingTop(1.4f, Unit.Millimetre).PaddingBottom(1.4f, Unit.Millimetre).Row(row =>
                    {
                        row.ConstantItem(70, Unit.Millimetre).Element(c => Caption(c, label));
                        row.RelativeItem().AlignLeft().Element(c => LtrText(c, value ?? "—", 7.4f, bold: true));
                    });
            }
        });
    }

    /// <summary>صندوق ملاحظات بخط يد — إطار رفيع، والفراغ اللي فاضل بيتنفس فيه.</summary>
    public static void Notes(IContainer container, string title, string? text, float heightMm = 14f)
    {
        container.PaddingTop(3f, Unit.Millimetre).Column(col =>
        {
            col.Item().Element(c => Caption(c, title));
            col.Item().PaddingTop(0.8f, Unit.Millimetre).Height(heightMm, Unit.Millimetre)
                .Border(0.3f).BorderColor(Colors.Black)
                .Padding(2f, Unit.Millimetre)
                .Element(c =>
                {
                    if (string.IsNullOrWhiteSpace(text))
                        Caption(c, "مساحة مكتوبة باليد — تُكتب هنا أي ملاحظة على الاستلام أو النقص، ويُوقّع عليها المستلم.");
                    else
                        Rtl(c, text!, 6.6f);
                });
        });
    }

    /// <summary>
    /// خانات التوقيع والختم: صف واحد بارتفاع ثابت ٢١مم وأعمدة نسب متساوية — ١ أو ٢ أو ٣ خانات
    /// كلهم في نفس الصفحة. مفيش Extend ولا ارتفاع ثابت جوه الصندوق (ده اللي كان بيطلّع
    /// الصف في صفحة لوحده) ومفيش wrap.
    /// </summary>
    public static void SignatureBoxes(IContainer container, IReadOnlyList<PaperSignature> signatures)
    {
        if (signatures.Count == 0) return;

        container.PaddingTop(4f, Unit.Millimetre).Height(21f, Unit.Millimetre).Row(row =>
        {
            for (var i = 0; i < signatures.Count; i++)
            {
                var signature = signatures[i];
                var cell = row.RelativeItem();

                // فاصل ٤مم بين الخانات بس — من غير هامش على الطرفين عشان العرض يفضل كامل.
                if (i > 0) cell = cell.PaddingRight(4f, Unit.Millimetre);

                cell.Border(0.3f).BorderColor(Colors.Black).Padding(2.4f, Unit.Millimetre).Column(box =>
                {
                    box.Item().Text(text =>
                    {
                        text.DefaultTextStyle(s2 => s2.FontFamily(ArabicFonts.Family).FontSize(4.9f)
                            .FontColor(Colors.Black).Bold());
                        text.Span(signature.Title);
                    });

                    // مساحة الكتابة باليد — مسافة ثابتة بتسيب الصندوق يتنفّس من غير Extend.
                    box.Item().Height(6.4f, Unit.Millimetre);
                    box.Item().LineHorizontal(0.3f).LineColor(Colors.Black);
                    box.Item().PaddingTop(0.6f, Unit.Millimetre).Row(foot =>
                    {
                        foot.RelativeItem().Element(c => Caption(c, "التوقيع والتاريخ"));
                        if (signature.WithStamp)
                            foot.AutoItem().PaddingRight(2f, Unit.Millimetre).Element(c => Caption(c, "الختم"));
                    });
                });
            }
        });
    }

    /// <summary>التذييل: اسم الورقة والكود يمين، وقت الطباعة وسط، رقم الصفحة شمال.</summary>
    public static void Footer(PageDescriptor page, string documentName, string code, string printedAt, string? userName)
    {
        page.Footer().Column(col =>
        {
            col.Item().PaddingTop(1.6f, Unit.Millimetre).LineHorizontal(0.3f).LineColor(Colors.Black);
            col.Item().PaddingTop(1.6f, Unit.Millimetre).Row(row =>
            {
                row.RelativeItem().Text(text =>
                {
                    text.DefaultTextStyle(s => s.FontFamily(ArabicFonts.Family).FontSize(4.9f).FontColor(Colors.Black));
                    text.Span(documentName + " · ");
                    text.Span(code).Bold();
                });

                row.RelativeItem().AlignCenter().Element(c => Caption(c, printedAt));

                row.RelativeItem().AlignLeft().Text(text =>
                {
                    text.DefaultTextStyle(s => s.FontFamily(ArabicFonts.Family).FontSize(4.9f).FontColor(Colors.Black));
                    if (!string.IsNullOrWhiteSpace(userName))
                        text.Span(userName + " · ");
                    text.Span("صفحة ");
                    text.CurrentPageNumber();
                    text.Span(" من ");
                    text.TotalPages();
                });
            });
        });
    }

    /// <summary>الإجمالي الكبير: 25pt، الوحدة 8pt بعده، والتسمية فوقه.</summary>
    public static void GrandTotal(IContainer container, string label, decimal value, string currency = "ج.م")
    {
        container.Column(col =>
        {
            col.Item().Element(c => Caption(c, label));
            col.Item().PaddingTop(1.2f, Unit.Millimetre).Row(row =>
            {
                row.AutoItem().AlignBottom().PaddingBottom(3f).Text(text =>
                {
                    text.DefaultTextStyle(s => s.FontFamily(ArabicFonts.Family).FontSize(8f)
                        .FontColor(Colors.Black).Bold());
                    text.Span(currency);
                });
                row.AutoItem().PaddingRight(3f).Text(text =>
                {
                    text.DefaultTextStyle(s => s.FontFamily(ArabicFonts.Family).FontSize(25f)
                        .FontColor(Colors.Black).Bold());
                    text.Span(value.ToString("N2", System.Globalization.CultureInfo.InvariantCulture));
                });
            });
        });
    }

    // ===== أدوات نصية =====

    /// <summary>
    /// جدول بخطوط رفيعة زي التصميم: رأس 4.7pt بخط 0.6pt، خلايا 6.6pt بفواصل 0.25pt،
    /// وأعمدة بعرض ثابت بالمليمتر من بيانات الجدول نفسه (عشان الأعمدة ما تتزحلقش).
    /// </summary>
    public static void Table(IContainer container, PaperTable table)
    {
        if (table.Rows.Count == 0 || table.Columns.Count == 0) return;

        // صف فيه خانات أكتر من الأعمدة = بيانات بتتبلع في صمت. الورق بيطلع ناقص والمراجع
        // مش شايف إن فيه رقم ضاع — فبنوقف الطباعة برسالة تقول الصف والأرقام.
        for (var r = 0; r < table.Rows.Count; r++)
        {
            if (table.Rows[r].Count > table.Columns.Count)
            {
                throw new AllamErp.Domain.Common.DomainException(
                    $"جدول الورق: الصف {r + 1} فيه {table.Rows[r].Count} خانة والأعمدة {table.Columns.Count} — "
                    + "الفرق ده بيانات هتضيع، صلّح الجدول قبل الطباعة");
            }
        }

        container.Table(grid =>
        {
            grid.ColumnsDefinition(columns =>
            {
                foreach (var column in table.Columns) columns.ConstantColumn(column.Width);
            });

            grid.Header(header =>
            {
                foreach (var column in table.Columns)
                    header.Cell().BorderBottom(0.6f).BorderColor(Colors.Black)
                        .PaddingTop(1.6f).PaddingBottom(2.2f)
                        .Element(c => Caption(c, column.Title));
            });

            foreach (var row in table.Rows)
            {
                for (var i = 0; i < table.Columns.Count; i++)
                {
                    var column = table.Columns[i];
                    var value = i < row.Count ? row[i] : string.Empty;
                    grid.Cell().BorderBottom(0.25f).BorderColor(Colors.Black)
                        .PaddingTop(2.2f).PaddingBottom(2.2f)
                        .Element(c =>
                        {
                            if (column.Numeric) LtrText(c, value, 6.6f);
                            else Rtl(c, value, 6.6f);
                        });
                }
            }
        });
    }

    /// <summary>
    /// «٥٪» في نص عربي بتترسم «٪٥» — علامة النسبة محايدة اتجاهيًا فبتنزل على شمال الرقم.
    /// على ورق المخزن «٪٥» بتتقري «٢٥» (حصل فعلًا في مراجعة أمر تشغيل)، والعميل بيصرف
    /// على أساسها قماش. كل رقم بنسبة بيتعزل LTR مع علامته قبل ما يترسم.
    /// </summary>
    public static string IsolatePercent(string text)
    {
        if (string.IsNullOrEmpty(text) || !text.Contains('٪')) return text;
        return System.Text.RegularExpressions.Regex.Replace(text,
            @"(?<![0-9٠-٩])[0-9٠-٩]+(?:\.[0-9٠-٩]+)?\s*٪",
            match => "\u2066" + match.Value + "\u2069");
    }

    public static void Rtl(IContainer container, string text, float size = 6.6f, bool bold = false)
    {
        var span = container.Text(IsolatePercent(text)).FontFamily(ArabicFonts.Family).FontSize(size)
            .FontColor(Colors.Black).DirectionFromRightToLeft();
        if (bold) span.SemiBold();
    }

    public static void LtrText(IContainer container, string text, float size = 6.6f, bool bold = false)
    {
        var span = container.Text(text).FontFamily(ArabicFonts.Family).FontSize(size).FontColor(Colors.Black);
        if (bold) span.SemiBold();
    }

    public static void Strong(IContainer container, string text, float size, bool rightAligned)
    {
        var target = rightAligned ? container.AlignRight() : container.AlignLeft();
        target.Text(IsolatePercent(text)).FontFamily(ArabicFonts.Family).FontSize(size).SemiBold().FontColor(Colors.Black);
    }

    /// <summary>تسمية صغيرة 4.6pt.</summary>
    public static void Caption(IContainer container, string text) =>
        container.Text(IsolatePercent(text)).FontFamily(ArabicFonts.Family).FontSize(4.6f).Bold().FontColor(Colors.Black);

    /// <summary>حروف متباعدة للأسطر الإنجليزية (تقليد تباعد التصميم بدون خط تاني).</summary>
    public static string Track(string text, float spacingEm)
    {
        var gap = new string(' ', Math.Max(1, (int)Math.Round(spacingEm * 10)));
        return string.Join(gap, text.Select(ch => ch.ToString()));
    }

    /// <summary>خانة بيانات صغيرة في شبكة الهيدر: تسمية 4.6 والقيمة 6.4.</summary>
    public static void Micro(IContainer container, string label, string? value)
    {
        container.Column(col =>
        {
            col.Item().Element(c => Caption(c, label));
            col.Item().PaddingTop(0.4f, Unit.Millimetre).Text(text =>
            {
                text.DefaultTextStyle(s => s.FontFamily(ArabicFonts.Family).FontSize(6.4f)
                    .FontColor(Colors.Black).SemiBold());
                text.Span(value ?? "—");
            });
        });
    }
}
