using System.Globalization;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace AllamErp.Infrastructure.Reporting.Paper;

/// <summary>مقاس ورق الفيلم: A3 صفحة واحدة (الافتراضي)، أو A4×2 أجزاء بالحجم الحقيقي.</summary>
public enum FilmPaperSize
{
    A3,
    A4x2
}

/// <summary>إعدادات الفيلم — المقاس والعتبة والتداخل، كلها من الإعدادات وثابتة على %100.</summary>
public sealed record FilmSettings(FilmPaperSize Paper, byte Threshold = 128, float OverlapMm = 10f)
{
    public static FilmSettings Default { get; } = new(FilmPaperSize.A3);

    /// <summary>قراءة الإعداد: «A3» (افتراضي) أو «A4x2» / «A4×2».</summary>
    public static FilmSettings Parse(string? value, byte threshold = 128)
    {
        var text = (value ?? string.Empty).Trim().ToUpperInvariant()
            .Replace("×", "X").Replace(" ", string.Empty).Replace("-", string.Empty);
        var paper = text is "A4X2" or "A4*2" or "A4X2PAGES" ? FilmPaperSize.A4x2 : FilmPaperSize.A3;
        return new FilmSettings(paper, threshold);
    }

    /// <summary>النص اللي بيتطبع على الفيلم ويظهر في الإعدادات.</summary>
    public string Label => Paper == FilmPaperSize.A4x2 ? "A4 × 2" : "A3";
}

/// <summary>جزء فيلم جاهز للطبع: الصورة بمقاسها الحقيقي وموضعها من التقسيم.</summary>
public sealed record FilmSheet(byte[] Image, float WidthMm, float HeightMm, int Columns, int Rows,
    int Column, int Row, float AreaWidthMm, float AreaHeightMm)
{
    public int Part => ((Row - 1) * Columns) + Column;
    public int Parts => Columns * Rows;
}

/// <summary>
/// صفحة الفيلم: التصميم نفسه بالحجم الحقيقي (١٠٠٪)، مونوكروم 1-bit، مع علامات ريجستري فوق وتحت
/// على خط منتصف العرض بره مساحة الطباعة. مفيش تصغير في أي حالة — لو التصميم أكبر من مساحة الورق
/// بيتقسم أجزاء بتداخل ١٠مم وكل جزء بياخد عنوان «الجزء ١ من ٢».
/// </summary>
public static class PaperFilm
{
    public const float A3WidthMm = 297f;
    public const float A3HeightMm = 420f;
    public const float A4WidthMm = 210f;
    public const float A4HeightMm = 297f;

    /// <summary>عرض مساحة الطباعة في المواصفة (A3).</summary>
    public const float SpecAreaWidthMm = 280f;

    /// <summary>مساحة الطباعة في المواصفة للـA3 — القيمة المرجعية اللي التصميم بيطلع عليها.</summary>
    public const float SpecAreaHeightMm = 220f;

    /// <summary>عرض الجزء في وضع A4×2 حسب المواصفة.</summary>
    public const float A4PartWidthMm = 140f;

    private const float HeaderMm = 12f;
    private const float FooterMm = 10f;
    private const float MarksBandMm = 17f;
    private const float A3SideMm = 8.5f;
    private const float A4SideMm = 13f;

    /// <summary>مساحة الطباعة المتاحة على كل مقاس: العرض من المواصفة، والارتفاع اللي فاضل بعد الهيدر والتذييل والعلامات.</summary>
    public static (float PageWidth, float PageHeight, float AreaWidth, float AreaHeight, float Side) Geometry(FilmPaperSize paper)
    {
        var (pageWidth, pageHeight, side, areaWidth) = paper == FilmPaperSize.A4x2
            ? (A4WidthMm, A4HeightMm, A4SideMm, A4PartWidthMm)
            : (A3WidthMm, A3HeightMm, A3SideMm, SpecAreaWidthMm);

        // ٤مم أمان عشان الصفحة ما تتقسمش غلط بسبب التقريب.
        var areaHeight = pageHeight - (2 * side) - HeaderMm - FooterMm - (2 * MarksBandMm) - 4f;
        return (pageWidth, pageHeight, areaWidth, areaHeight, side);
    }

    /// <summary>أجزاء الفيلم للتصميم: عتبة مونوكروم ثم تقطيع ١:١ على مساحة الورق.</summary>
    public static IReadOnlyList<FilmSheet> Sheets(byte[]? artwork, float designWidthMm, float designHeightMm,
        FilmSettings settings)
    {
        if (artwork is not { Length: > 0 } || designWidthMm <= 0 || designHeightMm <= 0)
            return Array.Empty<FilmSheet>();

        var mono = PaperArtwork.Monochrome(artwork, settings.Threshold);
        if (mono is null) return Array.Empty<FilmSheet>();

        var (_, _, areaWidth, areaHeight, _) = Geometry(settings.Paper);
        return PaperArtwork.Tiles(mono, designWidthMm, designHeightMm, areaWidth, areaHeight, settings.OverlapMm)
            .Select(tile => new FilmSheet(tile.Png, tile.WidthMm, tile.HeightMm, tile.Columns, tile.Rows,
                tile.Column, tile.Row, areaWidth, areaHeight))
            .ToList();
    }

    /// <summary>عدد صفحات الفيلم المتوقع لكارت: صفحة لكل لون، وكل لون بياخد أجزاءه.</summary>
    public static int PageCount(DepartmentCardPaperModel model)
    {
        if (model.Design is not { } design) return 0;
        var colors = Math.Max(1, model.FilmColors?.Count ?? 1);
        var sheets = Sheets(design.Image, design.WidthMm, design.HeightMm, model.Film ?? FilmSettings.Default);
        return colors * Math.Max(1, sheets.Count);
    }

    /// <summary>صفحات الفيلم: صفحة لكل لون (FILM-xxxx-01/02/03) بالحجم الحقيقي.</summary>
    public static void AddFilmPages(IDocumentContainer container, DepartmentCardPaperModel model)
    {
        if (model.Design is not { } design) return;

        var settings = model.Film ?? FilmSettings.Default;
        var (pageWidth, pageHeight, areaWidth, _, side) = Geometry(settings.Paper);
        var sheets = Sheets(design.Image, design.WidthMm, design.HeightMm, settings);
        var colors = model.FilmColors is { Count: > 0 } list ? list : new[] { "—" };
        var order = $"{model.DepartmentCode}-{model.Number}";
        var number = FilmNumber(model.Number);

        for (var index = 0; index < colors.Count; index++)
        {
            var color = colors[index];
            var film = $"FILM-{number}-{index + 1:00}";

            if (sheets.Count == 0)
            {
                container.Page(page =>
                {
                    page.Size(pageWidth, pageHeight, Unit.Millimetre);
                    page.Margin(0);
                    page.Content().Padding(side, Unit.Millimetre).Column(column =>
                    {
                        column.Item().Element(c => AllamPaperV2.Caption(c, $"{film} · {color} · {order}"));
                        column.Item().PaddingTop(4, Unit.Millimetre).Element(c => AllamPaperV2.Rtl(c,
                            "مفيش صورة للتصميم على الأمر — الفيلم محتاج ملف صورة (PNG/JPG) في مكتبة الرسمات. " +
                            "الملفات PDF/AI بتتحوّل لصورة قبل الطبع.", 7f));
                    });
                });
                continue;
            }

            foreach (var sheet in sheets)
            {
                var tile = sheet;
                container.Page(page =>
                {
                    page.Size(pageWidth, pageHeight, Unit.Millimetre);
                    page.Margin(0);
                    page.Content().PaddingHorizontal(side, Unit.Millimetre).PaddingTop(side, Unit.Millimetre).Column(column =>
                    {
                        // الهيدر: رقم الأمر · ملف التصميم · عدد الألوان · الشبكة · رقم الفيلم · التاريخ
                        column.Item().Row(row =>
                        {
                            row.RelativeItem().Element(c => AllamPaperV2.Rtl(c, order, 7f, bold: true));
                            row.RelativeItem().AlignCenter().Element(c => AllamPaperV2.Caption(c,
                                $"{film} · {color} · {design.Code} · {design.Colors} ألوان" +
                                (string.IsNullOrWhiteSpace(model.FilmMesh) ? string.Empty : $" · شبكة {model.FilmMesh}")));
                            row.RelativeItem().AlignLeft().Element(c => AllamPaperV2.Caption(c,
                                $"{model.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)} · {settings.Label} · 100%"));
                        });
                        column.Item().PaddingTop(1.2f, Unit.Millimetre).LineHorizontal(0.5f).LineColor(Colors.Black);

                        // علامة ريجستري علوية على خط منتصف العرض
                        column.Item().Height(MarksBandMm, Unit.Millimetre).Width(areaWidth, Unit.Millimetre).AlignCenter()
                            .Svg(MarksSvg(areaWidth, top: true));

                        // التصميم بالحجم الحقيقي ١:١ + إطار مساحة الطباعة المتقطع (للدلالة بس)
                        column.Item().AlignCenter()
                            .Width(tile.WidthMm, Unit.Millimetre)
                            .Height(tile.HeightMm, Unit.Millimetre)
                            .Layers(layers =>
                            {
                                layers.Layer().Svg(AreaFrameSvg(tile.WidthMm, tile.HeightMm));
                                layers.PrimaryLayer().Image(tile.Image).FitUnproportionally();
                            });

                        // علامة ريجستري سفلية
                        column.Item().Height(MarksBandMm, Unit.Millimetre).Width(areaWidth, Unit.Millimetre).AlignCenter()
                            .Svg(MarksSvg(areaWidth, top: false));

                        column.Item().Extend();

                        // التذييل: المقياس ورقم الفيلم والجزء
                        column.Item().PaddingTop(1.2f, Unit.Millimetre).LineHorizontal(0.5f).LineColor(Colors.Black);
                        column.Item().PaddingTop(1.2f, Unit.Millimetre).Row(row =>
                        {
                            row.RelativeItem().Element(c => AllamPaperV2.Rtl(c,
                                $"{film} · «100% — بالحجم الحقيقي» · مفيش تصغير في أي حالة", 6f, bold: true));

                            if (sheet.Parts > 1)
                                row.AutoItem().PaddingRight(6, Unit.Millimetre).Element(c => AllamPaperV2.Rtl(c,
                                    $"الجزء {sheet.Part} من {sheet.Parts} — تداخل {settings.OverlapMm:0} مم", 6f, bold: true));

                            row.AutoItem().PaddingRight(6, Unit.Millimetre).Element(c => AllamPaperV2.Caption(c,
                                $"مقاس مساحة الطباعة {sheet.AreaWidthMm:0} × {sheet.AreaHeightMm:0} مم · " +
                                $"التصميم {design.Size}"));

                            row.AutoItem().PaddingRight(6, Unit.Millimetre).Text(text =>
                            {
                                text.DefaultTextStyle(s => s.FontFamily(ArabicFonts.Family).FontSize(5.2f)
                                    .FontColor(Colors.Black));
                                text.Span("صفحة ");
                                text.CurrentPageNumber();
                                text.Span(" من ");
                                text.TotalPages();
                            });
                        });
                    });
                });
            }
        }
    }

    /// <summary>رقم الفيلم من رقم الأمر: SS-2026-1460 ← 1460.</summary>
    public static string FilmNumber(string orderNumber)
    {
        var digits = new string((orderNumber ?? string.Empty).Reverse().TakeWhile(char.IsDigit).Reverse().ToArray());
        return string.IsNullOrEmpty(digits) ? "0000" : digits;
    }

    /// <summary>
    /// علامة الريجستري: صليب ٨×٨مم بخط 0.25pt، دائرة قطر ٣مم مركزها نقطة التقاطع،
    /// وخط منتصف متقطع ١٢مم بيوصل الصليب بإطار مساحة الطباعة.
    /// </summary>
    private static string MarksSvg(float widthMm, bool top)
    {
        var cx = widthMm / 2f;
        var y = top ? 5f : MarksBandMm - 5f;
        var lineEnd = top ? MarksBandMm : 0f;
        const float arm = 4f;

        return $"""
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {Mm(widthMm)} {Mm(MarksBandMm)}"
                 width="{Mm(widthMm)}" height="{Mm(MarksBandMm)}">
              <g fill="none" stroke="#000000" stroke-width="0.088">
                <path d="M{Mm(cx - arm)} {Mm(y)} L{Mm(cx + arm)} {Mm(y)} M{Mm(cx)} {Mm(y - arm)} L{Mm(cx)} {Mm(y + arm)}" />
                <circle cx="{Mm(cx)}" cy="{Mm(y)}" r="1.5" />
              </g>
              <path d="M{Mm(cx)} {Mm(y)} L{Mm(cx)} {Mm(lineEnd)}" fill="none" stroke="#000000"
                    stroke-width="0.106" stroke-dasharray="1.2 0.8" />
            </svg>
            """;
    }

    /// <summary>إطار مساحة الطباعة: متقطع 0.2pt رمادي للدلالة بس — مش جزء من الفيلم.</summary>
    private static string AreaFrameSvg(float widthMm, float heightMm) =>
        $"""
         <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {Mm(widthMm)} {Mm(heightMm)}"
              width="{Mm(widthMm)}" height="{Mm(heightMm)}">
           <rect x="0.2" y="0.2" width="{Mm(widthMm - 0.4f)}" height="{Mm(heightMm - 0.4f)}"
                 fill="none" stroke="#888888" stroke-width="0.07" stroke-dasharray="1.4 1" />
         </svg>
         """;

    private static string Mm(float value) => value.ToString("0.###", CultureInfo.InvariantCulture);
}
