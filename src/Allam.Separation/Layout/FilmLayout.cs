using Allam.Separation.Core;
using Allam.Separation.Separation;

namespace Allam.Separation.Layout;

public enum MarkKind { Top, Bottom }

public sealed record RegistrationMark(double CenterXmm, double CenterYmm, MarkKind Kind);

/// <summary>
/// Page geometry for one film. The same layout object is used for every layer, which is what
/// keeps the registration marks in exactly the same place on all of them.
/// </summary>
public sealed class FilmLayout
{
    public double PageWidthMm { get; init; }
    public double PageHeightMm { get; init; }
    public double PrintXmm { get; init; }
    public double PrintYmm { get; init; }
    public double PrintWidthMm { get; init; }
    public double PrintHeightMm { get; init; }
    public double Dpi { get; init; }
    public bool Landscape { get; init; }
    public IReadOnlyList<RegistrationMark> Marks { get; init; } = Array.Empty<RegistrationMark>();

    public double CenterXmm => PrintXmm + PrintWidthMm / 2.0;
    public double PrintRightMm => PrintXmm + PrintWidthMm;
    public double PrintBottomMm => PrintYmm + PrintHeightMm;

    public int PageWidthPx => (int)Math.Round(PageWidthMm * Dpi / 25.4);
    public int PageHeightPx => (int)Math.Round(PageHeightMm * Dpi / 25.4);
    public int PrintXPx => (int)Math.Round(PrintXmm * Dpi / 25.4);
    public int PrintYPx => (int)Math.Round(PrintYmm * Dpi / 25.4);
    public int PrintWidthPx => (int)Math.Round(PrintWidthMm * Dpi / 25.4);
    public int PrintHeightPx => (int)Math.Round(PrintHeightMm * Dpi / 25.4);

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
        double requiredW = w + 2 * film.MarginMm;
        double requiredH = h + 2 * markBand + 2 * film.MarginMm;

        if (requiredW > pageW + 0.01 || requiredH > pageH + 0.01)
        {
            warnings.Add(new SeparationWarning(
                WarningSeverity.Warning,
                "FILM_TOO_SMALL",
                $"التصميم {w:0.#}×{h:0.#} مم أكبر من الفيلم {pageW:0}×{pageH:0} مم — الصفحة اتوسّعت للمقاس المطلوب. استخدم A3 أو التقسيم."));
            pageW = Math.Max(pageW, Math.Ceiling(requiredW));
            pageH = Math.Max(pageH, Math.Ceiling(requiredH));
        }

        double printX = (pageW - w) / 2.0;
        double printY = (pageH - h) / 2.0;

        var marks = new List<RegistrationMark>();
        if (reg.Enabled)
        {
            double centerX = printX + w / 2.0;
            double topY = printY - reg.DistanceMm - reg.MarkSizeMm / 2.0;
            double bottomY = printY + h + reg.DistanceMm + reg.MarkSizeMm / 2.0;
            marks.Add(new RegistrationMark(centerX, topY, MarkKind.Top));
            marks.Add(new RegistrationMark(centerX, bottomY, MarkKind.Bottom));
        }

        return new FilmLayout
        {
            PageWidthMm = pageW,
            PageHeightMm = pageH,
            PrintXmm = printX,
            PrintYmm = printY,
            PrintWidthMm = w,
            PrintHeightMm = h,
            Dpi = options.Dpi,
            Landscape = landscape,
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
