using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace AllamErp.Infrastructure.Reporting.Paper;

/// <summary>
/// نظام تصميم الورق المعتمد (نسخة ٢): هوية الشركة بعلامة المكعب، أقسام مرقّمة، جداول بخطوط رفيعة،
/// إجمالي كبير، وخانات توقيع متقطعة. أسود فقط، وكل النصوص والأرقام من البيانات.
/// </summary>
public static class AllamPaperV2
{
    /// <summary>حد الحبر المعتمد في التصميم الجديد لكل صفحة مستند.</summary>
    public const double TargetInkPercent = 2.0;

    /// <summary>علامة الشركة: مكعب مرسوم بخطوط رفيعة (SVG) — أسود فقط.</summary>
    private const string CubeSvg = """
        <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 44 48" width="44" height="48">
          <g fill="none" stroke="#000000" stroke-width="1.6" stroke-linejoin="round" stroke-linecap="round">
            <path d="M22 2 L41 12 L41 34 L22 44 L3 34 L3 12 Z" />
            <path d="M22 2 L22 24 M22 24 L41 12 M22 24 L3 12" />
            <path d="M22 24 L22 44" stroke-width="0.9" />
          </g>
        </svg>
        """;

    /// <summary>رأس الهوية: علامة المكعب واسم الشركة على اليمين، وشبكة بيانات الشركة على الشمال.</summary>
    public static void Identity(IContainer container, PaperCompany company)
    {
        container.Column(outer =>
        {
            outer.Item().Row(row =>
            {
                // اليمين: العلامة والاسم
                row.RelativeItem().Row(brand =>
                {
                    brand.ConstantItem(46).Height(46).AlignTop().Svg(CubeSvg);

                    brand.RelativeItem().PaddingRight(10).Column(col =>
                    {
                        col.Item().Element(c => Strong(c, string.IsNullOrWhiteSpace(company.Name) ? "علام" : company.Name, 19f, rightAligned: true));
                        if (!string.IsNullOrWhiteSpace(company.NameEn))
                            col.Item().Element(c => Tracked(c, company.NameEn!, 8f, rightAligned: true));
                        col.Item().Element(c => Tracked(c, "TEXTILE · PRINT", 6.5f, rightAligned: true));
                    });
                });

                // الشمال: بيانات الشركة في شبكة صغيرة
                row.ConstantItem(250).Column(grid =>
                {
                    grid.Item().Row(r1 =>
                    {
                        r1.RelativeItem().Element(c => Micro(c, "السجل التجاري", company.Cr));
                        r1.RelativeItem().Element(c => Micro(c, "الرقم الضريبي", company.TaxId));
                    });
                    grid.Item().PaddingTop(4).Row(r2 =>
                    {
                        r2.RelativeItem().Element(c => Micro(c, "العنوان", company.Address));
                        r2.RelativeItem().Element(c => Micro(c, "الهاتف", company.Phones.Count > 0 ? string.Join(" · ", company.Phones) : null));
                    });
                });
            });

            outer.Item().PaddingTop(6).LineHorizontal(1.1f).LineColor(Colors.Black);
        });
    }

    /// <summary>عنوان المستند الكبير على اليمين، وخاناته (رقم، تاريخ، …) على الشمال.</summary>
    public static void Title(IContainer container, string titleAr, string titleEn,
        params (string Label, string? Value)[] facts)
    {
        container.PaddingTop(10).Row(row =>
        {
            row.RelativeItem().Column(col =>
            {
                col.Item().Element(c => Strong(c, titleAr, 24f, rightAligned: true));
                col.Item().Element(c => Tracked(c, titleEn, 7f, rightAligned: true));
            });

            row.ConstantItem(300).Row(factsRow =>
            {
                foreach (var (label, value) in facts)
                {
                    factsRow.RelativeItem().PaddingLeft(10).Column(col =>
                    {
                        col.Item().Element(c => Caption(c, label));
                        col.Item().PaddingTop(2).Element(c => Strong(c, value ?? "—", 11f, rightAligned: true));
                    });
                }
            });
        });
    }

    /// <summary>عنوان قسم مرقّم: خانة صغيرة فيها ٠١، بعدها اسم القسم، وخط رفيع بيكمّل السطر.</summary>
    public static void Section(IContainer container, string number, string title, string? hint = null)
    {
        container.PaddingTop(12).PaddingBottom(5).Row(row =>
        {
            row.ConstantItem(24).Element(c => c
                .Border(0.7f).BorderColor(Colors.Black).Padding(2)
                .AlignCenter().AlignMiddle()
                .Text(number).FontFamily(ArabicFonts.Family).FontSize(7.5f).FontColor(Colors.Black));

            row.RelativeItem().PaddingRight(8).PaddingLeft(8).AlignMiddle()
                .Element(c => Strong(c, title, 11f, rightAligned: true));

            if (!string.IsNullOrWhiteSpace(hint))
                row.ConstantItem(240).AlignMiddle().Element(c => Caption(c, hint!));
        });
    }

    /// <summary>صندوق بيانات: خانات بعنوان صغير وقيمة كبيرة، بحدود رفيعة.</summary>
    public static void CellRow(IContainer container, params (string Label, string? Value)[] cells)
    {
        if (cells.Length == 0) return;

        container.Border(0.7f).BorderColor(Colors.Black).Row(row =>
        {
            for (var i = 0; i < cells.Length; i++)
            {
                var (label, value) = cells[i];
                var cell = row.RelativeItem();
                if (i < cells.Length - 1)
                    cell = cell.BorderLeft(0.5f).BorderColor(Colors.Black);

                cell.Padding(7).Column(col =>
                {
                    col.Item().Element(c => Caption(c, label));
                    col.Item().PaddingTop(3).Element(c => Strong(c, value ?? "—", 10.5f, rightAligned: true));
                });
            }
        });
    }

    /// <summary>خانة ملاحظة متقطعة — مساحة للكتابة بالإيد.</summary>
    public static void Notes(IContainer container, string title, string? text, float height = 42)
    {
        container.PaddingTop(8).Column(col =>
        {
            col.Item().Element(c => Strong(c, title, 9f, rightAligned: true));
            col.Item().PaddingTop(3).Height(height)
                .Border(0.5f).BorderColor(Colors.Black)
                .Padding(7)
                .Element(c =>
                {
                    if (string.IsNullOrWhiteSpace(text))
                        Caption(c, "مساحة مكتوبة باليد — تُكتب هنا أي ملاحظة على الاستلام أو النقص. ويُوقّع عليها المستلم.");
                    else
                        Rtl(c, text!, 8.5f);
                });
        });
    }

    /// <summary>خانات التوقيع والختم: مربعات متقطعة بعنوان فوقها.</summary>
    public static void SignatureBoxes(IContainer container, IReadOnlyList<PaperSignature> signatures)
    {
        if (signatures.Count == 0) return;

        container.PaddingTop(12).Row(row =>
        {
            foreach (var signature in signatures)
            {
                row.RelativeItem().PaddingLeft(6).Column(col =>
                {
                    col.Item().Element(c => Strong(c, signature.Title, 8.5f, rightAligned: true));
                    col.Item().PaddingTop(3).Height(58)
                        .Border(0.5f).BorderColor(Colors.Black)
                        .Padding(6).Column(box =>
                        {
                            box.Item().Element(c => Caption(c, "التوقيع"));
                            box.Item().Element(c => Caption(c, "التاريخ"));
                            if (signature.WithStamp)
                                box.Item().AlignCenter().Element(c => Caption(c, "الختم"));
                        });
                });
            }
        });
    }

    /// <summary>التذييل: اسم الورقة على اليمين، واسم البرنامج والمستخدم والصفحة والوقت على الشمال.</summary>
    public static void Footer(PageDescriptor page, string documentName, string printedAt, string? userName)
    {
        page.Footer().Column(col =>
        {
            col.Item().PaddingBottom(3).LineHorizontal(0.7f).LineColor(Colors.Black);
            col.Item().Row(row =>
            {
                row.RelativeItem().Element(c => Strong(c, documentName, 7f, rightAligned: true));

                var left = string.IsNullOrWhiteSpace(userName)
                    ? $"ALLAM ERP · {printedAt}"
                    : $"ALLAM ERP · المستخدم: {userName} · {printedAt}";

                row.ConstantItem(260).AlignLeft().Column(col2 =>
                {
                    col2.Item().Element(c => LtrText(c, left, 6.5f));
                    col2.Item().AlignLeft().Text(text =>
                    {
                        text.DefaultTextStyle(s => s.FontFamily(ArabicFonts.Family).FontSize(6.5f).FontColor(Colors.Black));
                        text.Span("صفحة ");
                        text.CurrentPageNumber();
                        text.Span(" من ");
                        text.TotalPages();
                    });
                });
            });
        });
    }

    /// <summary>الإجمالي الكبير: أكبر رقم في الصفحة.</summary>
    public static void GrandTotal(IContainer container, string label, decimal value, string currency = "ج.م")
    {
        container.Column(col =>
        {
            col.Item().Element(c => Caption(c, label));
            col.Item().PaddingTop(2).Row(row =>
            {
                row.AutoItem().AlignBottom().PaddingBottom(4).Element(c => Strong(c, currency, 10f, rightAligned: false));
                row.AutoItem().PaddingRight(6).Element(c =>
                    c.Text(value.ToString("N2")).FontFamily(ArabicFonts.Family).FontSize(26f)
                        .SemiBold().FontColor(Colors.Black));
            });
        });
    }

    // ===== أدوات نصية =====

    public static void Rtl(IContainer container, string text, float size = 9f, bool bold = false)
    {
        var span = container.Text(text).FontFamily(ArabicFonts.Family).FontSize(size)
            .FontColor(Colors.Black).DirectionFromRightToLeft();
        if (bold) span.SemiBold();
    }

    public static void LtrText(IContainer container, string text, float size = 9f, bool bold = false)
    {
        var span = container.Text(text).FontFamily(ArabicFonts.Family).FontSize(size).FontColor(Colors.Black);
        if (bold) span.SemiBold();
    }

    public static void Strong(IContainer container, string text, float size, bool rightAligned)
    {
        var target = rightAligned ? container.AlignRight() : container.AlignLeft();
        target.Text(text).FontFamily(ArabicFonts.Family).FontSize(size).SemiBold().FontColor(Colors.Black);
    }

    /// <summary>عنوان صغير رمادي-أسود بخط رفيع (مش رمادي فعليًا — خط أخف وأصغر).</summary>
    public static void Caption(IContainer container, string text) =>
        container.Text(text).FontFamily(ArabicFonts.Family).FontSize(7f).FontColor(Colors.Black);

    /// <summary>اسم لاتيني بحروف متباعدة — للعناوين الإنجليزية تحت الاسم.</summary>
    public static void Tracked(IContainer container, string text, float size, bool rightAligned)
    {
        var target = rightAligned ? container.AlignRight() : container.AlignLeft();
        target.Text(t =>
        {
            t.DefaultTextStyle(s => s.FontFamily(ArabicFonts.Family).FontSize(size).FontColor(Colors.Black));
            t.Span(string.Join(" ", text.Select(ch => ch.ToString()))).LetterSpacing(0.02f);
        });
    }

    /// <summary>خانة بيانات صغيرة: عنوان فوق قيمة.</summary>
    public static void Micro(IContainer container, string label, string? value)
    {
        container.Column(col =>
        {
            col.Item().Element(c => Caption(c, label));
            col.Item().PaddingTop(1).Element(c => Strong(c, value ?? "—", 8.5f, rightAligned: true));
        });
    }
}
