using Allam.Separation.Separation;

namespace Allam.Separation.Output;

/// <summary>مقاسات ورق الفيلم بالمليمتر — مصدر واحد للحقيقة.</summary>
public static class SheetSize
{
    public static (double WidthMm, double HeightMm) Of(SeparationOptions.FilmOptions film) => film.Size switch
    {
        FilmSize.A4 => (210, 297),
        FilmSize.A3 => (297, 420),
        FilmSize.A3Plus => (329, 483),
        _ => (film.CustomWidthMm, film.CustomHeightMm),
    };

    public static (double WidthMm, double HeightMm) OfSize(FilmSize size) => size switch
    {
        FilmSize.A4 => (210, 297),
        FilmSize.A3 => (297, 420),
        FilmSize.A3Plus => (329, 483),
        _ => (329, 483),
    };

    public static string Label(SeparationOptions.FilmOptions film) => film.Size switch
    {
        FilmSize.A4 => "A4",
        FilmSize.A3 => "A3",
        FilmSize.A3Plus => "A3 Plus",
        _ => $"{film.CustomWidthMm:0}×{film.CustomHeightMm:0} مم",
    };

    public static string Label(FilmSize size, double widthMm, double heightMm) => size switch
    {
        FilmSize.A4 => "A4",
        FilmSize.A3 => "A3",
        FilmSize.A3Plus => "A3 Plus",
        _ => $"{widthMm:0}×{heightMm:0} مم",
    };
}
