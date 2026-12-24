using Allam.Separation.Core;
using Allam.Separation.Separation;

namespace Allam.Separation.Layout;

public enum MarkKind { Top, Bottom }

public sealed record RegistrationMark(double CenterXmm, double CenterYmm, MarkKind Kind);

/// <summary>One printed film page: where it sits on the page and which part of the design it shows.</summary>
public sealed class FilmTile
{
    public int Index { get; init; }
    public int Column { get; init; }
    public int Row { get; init; }
    public double PrintXmm { get; init; }
    public double PrintYmm { get; init; }
    public double PrintWidthMm { get; init; }
    public double PrintHeightMm { get; init; }
    public double SourceXmm { get; init; }
    public double SourceYmm { get; init; }
    public double SourceWidthMm { get; init; }
    public double SourceHeightMm { get; init; }
    public IReadOnlyList<RegistrationMark> Marks { get; init; } = Array.Empty<RegistrationMark>();

    public double CenterXmm => PrintXmm + PrintWidthMm / 2.0;
}

/// <summary>
/// Page geometry for the films. One layout object is used for every layer, which is what keeps
/// the registration marks in exactly the same place on all of them.
/// </summary>
public sealed class FilmLayout
{
    public double PageWidthMm { get; init; }
    public double PageHeightMm { get; init; }
    public double Dpi { get; init; }
    public bool Landscape { get; init; }
    public double DesignWidthMm { get; init; }
    public double DesignHeightMm { get; init; }
    public IReadOnlyList<FilmTile> Tiles { get; init; } = Array.Empty<FilmTile>();

    public FilmTile First => Tiles[0];
    public bool IsTiled => Tiles.Count > 1;

    public double PrintXmm => First.PrintXmm;
    public double PrintYmm => First.PrintYmm;
    public double PrintWidthMm => First.PrintWidthMm;
    public double PrintHeightMm => First.PrintHeightMm;
    public double CenterXmm => First.CenterXmm;
    public double PrintRightMm => First.PrintXmm + First.PrintWidthMm;
    public double PrintBottomMm => First.PrintYmm + First.PrintHeightMm;
    public IReadOnlyList<RegistrationMark> Marks => First.Marks;

    public int PageWidthPx => (int)Math.Round(PageWidthMm * Dpi / 25.4);
    public int PageHeightPx => (int)Math.Round(PageHeightMm * Dpi / 25.4);
    public int PrintXPx => MmToPx(First.PrintXmm);
    public int PrintYPx => MmToPx(First.PrintYmm);
    public int PrintWidthPx => MmToPx(First.PrintWidthMm);
    public int PrintHeightPx => MmToPx(First.PrintHeightMm);

    public int MmToPx(double mm) => (int)Math.Round(mm * Dpi / 25.4);

    public static FilmLayout Create(double designWidthMm, double designHeightMm, SeparationOptions options, List<SeparationWarning> warnings)
    {
        var film = options.Film;
        var reg = options.Registration;
        double scale = film.Scale <= 0 ? 1.0 : film.Scale;
        double w = designWidthMm * scale;
        double h = designHeightMm * scale;

        var (pageW, pageH) = PageSize(film);
        bool landscape = false;

        bool rotate = film.Rotate == RotateMode.Rotate90 ||
                      (film.Rotate == RotateMode.Auto && w > pageW - 2 * film.MarginMm && h <= pageW - 2 * film.MarginMm);
        if (rotate)
        {
            (pageW, pageH) = (pageH, pageW);
            landscape = true;
        }

        double markBand = reg.Enabled ? reg.DistanceMm + reg.MarkSizeMm : 0;
        double usableW = pageW - 2 * film.MarginMm;
        double usableH = pageH - 2 * markBand - 2 * film.MarginMm;

        // التصميم بياخد عرض مساحة الطباعة (مع الحفاظ على النسبة) — مش بحجم بكسلاته.
        if (film.FitToPageWidth && designWidthMm > 0 && designHeightMm > 0)
        {
            // بنكبّر بس ومبنصغّرش: التصميم الكبير يفضل زي ما هو (ويتقسّم لو محتاج)،
            // والصورة الصغيرة هي اللي بتتمدّد لعرض الفيلم.
            var fit = Math.Min(usableW / designWidthMm, usableH / designHeightMm);
            if (fit > 1.0 && Math.Abs(fit - scale) > 0.001)
            {
                scale = fit;
                w = designWidthMm * scale;
                h = designHeightMm * scale;
            }
        }

        bool needsTiling = w > usableW + 0.01 || h > usableH + 0.01;
        if (needsTiling && !film.Tile)
        {
            warnings.Add(new SeparationWarning(
                WarningSeverity.Warning,
                "FILM_TOO_SMALL",
                $"التصميم {w:0.#}×{h:0.#} مم أكبر من الفيلم {pageW:0}×{pageH:0} مم — الصفحة اتوسّعت للمقاس المطلوب. استخدم A3 أو فعّل التقسيم."));
            pageW = Math.Max(pageW, Math.Ceiling(w + 2 * film.MarginMm));
            pageH = Math.Max(pageH, Math.Ceiling(h + 2 * markBand + 2 * film.MarginMm));
            usableW = pageW - 2 * film.MarginMm;
            usableH = pageH - 2 * markBand - 2 * film.MarginMm;
            needsTiling = false;
        }

        var tiles = new List<FilmTile>();
        if (!needsTiling)
        {
            tiles.Add(MakeTile(0, 0, 0, w, h, 0, 0, w, h, pageW, pageH, reg, film.MarginMm));
        }
        else
        {
            int cols = (int)Math.Ceiling(w / usableW);
            int rows = (int)Math.Ceiling(h / usableH);
            double overlap = Math.Max(0, Math.Min(film.TileOverlapMm, Math.Min(usableW, usableH) / 3.0));
            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < cols; c++)
                {
                    double sx = Math.Max(0, c * usableW - (c > 0 ? overlap : 0));
                    double sy = Math.Max(0, r * usableH - (r > 0 ? overlap : 0));
                    double tw = Math.Min(usableW, w - sx);
                    double th = Math.Min(usableH, h - sy);
                    tiles.Add(MakeTile(r * cols + c, c, r, tw, th, sx, sy, tw, th, pageW, pageH, reg, film.MarginMm));
                }
            }
            warnings.Add(new SeparationWarning(
                WarningSeverity.Info,
                "FILM_TILED",
                $"التصميم أكبر من الفيلم — اتقسّم على {cols}×{rows} = {tiles.Count} ورقة فيلم، فيهم تراكب {overlap:0.#} مم."));
        }

        return new FilmLayout
        {
            PageWidthMm = pageW,
            PageHeightMm = pageH,
            Dpi = options.Dpi,
            Landscape = landscape,
            DesignWidthMm = w,
            DesignHeightMm = h,
            Tiles = tiles,
        };
    }

    private static FilmTile MakeTile(int index, int column, int row, double printW, double printH,
        double sourceX, double sourceY, double sourceW, double sourceH,
        double pageW, double pageH, RegistrationOptions reg, double marginMm)
    {
        double printX = (pageW - printW) / 2.0;
        double printY = (pageH - printH) / 2.0;
        var marks = new List<RegistrationMark>();
        if (reg.Enabled)
        {
            double centerX = printX + printW / 2.0;
            marks.Add(new RegistrationMark(centerX, printY - reg.DistanceMm - reg.MarkSizeMm / 2.0, MarkKind.Top));
            marks.Add(new RegistrationMark(centerX, printY + printH + reg.DistanceMm + reg.MarkSizeMm / 2.0, MarkKind.Bottom));
        }

        return new FilmTile
        {
            Index = index,
            Column = column,
            Row = row,
            PrintXmm = printX,
            PrintYmm = printY,
            PrintWidthMm = printW,
            PrintHeightMm = printH,
            SourceXmm = sourceX,
            SourceYmm = sourceY,
            SourceWidthMm = sourceW,
            SourceHeightMm = sourceH,
            Marks = marks,
        };
    }

    private static (double Width, double Height) PageSize(FilmOptions film) => film.Size switch
    {
        FilmSizeKind.A4 => (210, 297),
        FilmSizeKind.A3 => (297, 420),
        FilmSizeKind.A3Plus => (329, 483),
        FilmSizeKind.Custom => (film.CustomWidthMm > 0 ? film.CustomWidthMm : 297,
                                film.CustomHeightMm > 0 ? film.CustomHeightMm : 420),
        _ => (297, 420),
    };
}
