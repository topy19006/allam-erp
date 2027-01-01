using Allam.Separation.Separation;

namespace Allam.Separation.Output;

/// <summary>
/// مقاس الفيلم: الشبلونة بتتحط على الورقة بمقاسها الحقيقي (١:١) — مفيش إعادة تحجيم خالص.
/// الشبلونة أصلاً اتبنت بـPrintPixels(PrintWidthMm, Dpi)، يعني عرضها بالمليمتر مضبوط؛
/// أي scale هنا كان بيخلي الورقة هي اللي تحدد المقاس بدل PrintWidthMm (٢٨٠ مم على A3
/// كانت بتطلع ٢٧١٫٦، وعلى A3 Plus ٣٠٣٫٦).
/// الورقة هي اللي بتتغيّر: لو الشبلونة + الهوامش مش داخلة في الورقة المختارة، بنرقّي
/// لأصغر ورقة قياسية بتتسع (A4 ← A3 ← A3 Plus) وبنقول ده بالنص. لو مفيش ورقة بتتسع،
/// بنرفض ونقول الأرقام — مفيش قص صامت ومفيش تقسيم على أوراق.
/// </summary>
public sealed record FilmLayout(
    FilmSize SheetUsed,
    double SheetWidthMm,
    double SheetHeightMm,
    int SheetWidthPx,
    int SheetHeightPx,
    int PlateWidthPx,
    int PlateHeightPx,
    int OffsetX,
    int OffsetY,
    int MarginPx,
    double RequiredWidthMm,
    double RequiredHeightMm,
    double PrintedWidthMm,
    double PrintedHeightMm,
    bool Fits,
    bool SheetUpgraded,
    bool Blocked,
    double MaxFittingWidthMm,
    double FitPercent,
    string? Warning)
{
    private const double Epsilon = 0.01;

    public string SheetLabel => SheetSize.Label(SheetUsed, SheetWidthMm, SheetHeightMm);

    public static FilmLayout Compute(SeparationOptions options, int plateWidthPx, int plateHeightPx)
    {
        // نفس احتياطي Mask.PrintPixels بالظبط — دقة غير صالحة = ٣٠٠، وإلا الأبعاد تختلف بين الاتنين.
        var dpi = options.Dpi > 0 ? options.Dpi : 300;
        var marginMm = Math.Max(0, options.Film.MarginMm);
        var plateWmm = plateWidthPx / dpi * 25.4;
        var plateHmm = plateHeightPx / dpi * 25.4;
        var needW = plateWmm + marginMm * 2;
        var needH = plateHmm + marginMm * 2;

        var requested = options.Film.Size;
        var (sheetW, sheetH) = SheetSize.Of(options.Film);
        var used = requested;
        var upgraded = false;

        if (needW > sheetW + Epsilon || needH > sheetH + Epsilon)
        {
            var found = false;
            foreach (var candidate in new[] { FilmSize.A4, FilmSize.A3, FilmSize.A3Plus })
            {
                var (cw, ch) = SheetSize.OfSize(candidate);
                if (needW <= cw + Epsilon && needH <= ch + Epsilon)
                {
                    sheetW = cw;
                    sheetH = ch;
                    used = candidate;
                    upgraded = candidate != requested;
                    found = true;
                    break;
                }
            }

            if (!found)
            {
                // مفيش ورقة قياسية بتتسع: لو الورقة المختارة أكبر من A3 Plus (مخصصة) بنسيبها،
                // غير كده بناخد أكبر ورقة متاحة عشان الأرقام في التحذير تبقى هي الصح.
                var (cw, ch) = SheetSize.OfSize(FilmSize.A3Plus);
                if (sheetW * sheetH < cw * ch)
                {
                    sheetW = cw;
                    sheetH = ch;
                    used = FilmSize.A3Plus;
                }
            }
        }

        var marginPx = (int)Math.Round(marginMm / 25.4 * dpi);
        var sheetWpx = (int)Math.Round(sheetW / 25.4 * dpi);
        var sheetHpx = (int)Math.Round(sheetH / 25.4 * dpi);
        var offX = (sheetWpx - plateWidthPx) / 2;
        var offY = (sheetHpx - plateHeightPx) / 2;

        var fits = needW <= sheetW + Epsilon && needH <= sheetH + Epsilon;
        var blocked = !fits;

        // أقصى عرض يدخل في الورقة بنفس نسبة التصميم — ده أساس «صغّر للاتساع».
        var aspect = plateHmm <= 0 ? 1 : plateHmm / plateWmm;
        var maxByWidth = sheetW - marginMm * 2;
        var maxByHeight = aspect <= 0 ? maxByWidth : (sheetH - marginMm * 2) / aspect;
        var maxWidthMm = Math.Max(10, Math.Min(maxByWidth, maxByHeight));
        var fitPercent = plateWmm <= 0 ? 100 : Math.Min(100, maxWidthMm / plateWmm * 100);

        string? warning = null;
        if (blocked)
        {
            warning =
                $"الفيلم مش داخل في الورقة: المطلوب {needW:0.0}×{needH:0.0} مم " +
                $"(تصميم {plateWmm:0.0}×{plateHmm:0.0} + هامش {marginMm:0.0} مم من كل ناحية)، " +
                $"والمتاح على {SheetSize.Label(used, sheetW, sheetH)} {sheetW:0.0}×{sheetH:0.0} مم. " +
                "مفيش قص ومفيش تقسيم: اختار ورقة أكبر (مقاس مخصص) أو صغّر عرض التصميم — " +
                $"أقصى عرض يدخل بنفس النسبة على {SheetSize.Label(used, sheetW, sheetH)} هو {maxWidthMm:0.0} مم.";
        }
        else if (upgraded)
        {
            warning =
                $"الورقة المختارة ({SheetSize.Label(requested, SheetSize.Of(options.Film).WidthMm, SheetSize.Of(options.Film).HeightMm)}) " +
                $"مش متسعة: المطلوب {needW:0.0} مم والمتاح فيها {SheetSize.Of(options.Film).WidthMm:0.0} مم — " +
                $"الفيلم طلع على {SheetSize.Label(used, sheetW, sheetH)} والتصميم مطبوع 1:1 = {plateWmm:0.0} مم.";
        }

        return new FilmLayout(used, sheetW, sheetH, sheetWpx, sheetHpx, plateWidthPx, plateHeightPx,
            offX, offY, marginPx, needW, needH, plateWmm, plateHmm, fits, upgraded, blocked,
            maxWidthMm, fitPercent, warning);
    }
}
