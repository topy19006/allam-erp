using Allam.Separation.Colors;
using Allam.Separation.Core;
using Allam.Separation.Halftone;
using Allam.Separation.Separation;

namespace Allam.Separation.Output;

/// <summary>
/// جزء واحد من قناة واحدة، مرتين: «قبل الهافتون» (تغطية الحبر المستمرة على لون القماش) و«بعد
/// الهافتون» (النقط اللي هتتحرق على الشبلونة بالظبط). الاتنين على نفس الجزء ونفس المقاس،
/// عشان المشغّل يقارن النقط بالشكل مش يتخيّل.
/// </summary>
public sealed record ChannelDetail(
    PixelBuffer Before,
    PixelBuffer After,
    double FilmDpi,
    double WindowWidthMm,
    double WindowHeightMm)
{
    public int Width => After.Width;
    public int Height => After.Height;
}

/// <summary>
/// معاينة «قبل/بعد» لقناة. الجزء بيتاخد من وسط مساحة الحبر، بمقاس أقصاه
/// <c>maxEdge</c> بكسل على دقة الفيلم — يعني اللي بيتشاف هو النقط الحقيقية ١:١،
/// مش صورة مصغّرة بتخفي مشاكل النقط.
/// </summary>
public static class ChannelProof
{
    public const double DefaultFilmDpi = 600;

    public static ChannelDetail Render(SeparationChannel channel, Rgb garment, double sourceDpi,
        double filmDpi = DefaultFilmDpi, int maxEdge = 700)
    {
        ArgumentNullException.ThrowIfNull(channel);
        if (maxEdge < 32) maxEdge = 32;

        var coverage = channel.Coverage;
        double maskDpi = sourceDpi > 0 ? sourceDpi : 300;
        double dotDpi = filmDpi > 0 ? filmDpi : DefaultFilmDpi;

        // الجزء بالبكسل على دقة الفيلم: أقصى عرض، وبس لو التصميم أصغر منه.
        double designWidthMm = coverage.Width * 25.4 / maskDpi;
        double designHeightMm = coverage.Height * 25.4 / maskDpi;
        int outWidth = (int)Math.Min(maxEdge, Math.Max(1, Math.Round(designWidthMm / 25.4 * dotDpi)));
        int outHeight = (int)Math.Min(maxEdge, Math.Max(1, Math.Round(designHeightMm / 25.4 * dotDpi)));

        // المركز: وسط مساحة الحبر (مش وسط الصورة) — عشان الجزء يبان فيه شكل، مش هامش فاضي.
        var (centerX, centerY) = InkCenter(coverage);
        double halfWidthMm = outWidth / dotDpi * 25.4 / 2.0;
        double halfHeightMm = outHeight / dotDpi * 25.4 / 2.0;
        double startXmm = Math.Clamp(centerX / maskDpi * 25.4 - halfWidthMm, 0,
            Math.Max(0, designWidthMm - halfWidthMm * 2));
        double startYmm = Math.Clamp(centerY / maskDpi * 25.4 - halfHeightMm, 0,
            Math.Max(0, designHeightMm - halfHeightMm * 2));

        var before = new PixelBuffer(outWidth, outHeight, dotDpi);
        var after = new PixelBuffer(outWidth, outHeight, dotDpi);
        before.Fill(garment);
        after.Fill(Rgb.White);

        var plan = ResolvePlan(channel, dotDpi);
        var screen = plan.Screen;

        for (int y = 0; y < outHeight; y++)
        {
            double mmY = startYmm + y / dotDpi * 25.4;
            int maskY = Math.Clamp((int)Math.Round(mmY * maskDpi / 25.4), 0, coverage.Height - 1);
            for (int x = 0; x < outWidth; x++)
            {
                double mmX = startXmm + x / dotDpi * 25.4;
                int maskX = Math.Clamp((int)Math.Round(mmX * maskDpi / 25.4), 0, coverage.Width - 1);
                byte cov = coverage.Data[maskY * coverage.Width + maskX];
                if (cov == 0) continue;

                before.SetRgb(x, y, Rgb.Lerp(garment, channel.InkColor, cov / 255.0));

                byte film = plan.FilmCoverage(cov);
                if (film == 0) continue;
                bool ink = screen is null ? film > 127 : screen.IsInk(x, y, film);
                if (ink) after.SetRgb(x, y, channel.InkColor);
            }
        }

        return new ChannelDetail(before, after, dotDpi, outWidth / dotDpi * 25.4, outHeight / dotDpi * 25.4);
    }

    /// <summary>
    /// نفس قاعدة الفيلم: خطة المحرك لو موجودة، وإلا بنبنيها من إعدادات القناة —
    /// عشان المعاينة والتقرير والفيلم ما يختلفوش أبدًا.
    /// </summary>
    public static HalftonePlan ResolvePlan(SeparationChannel channel, double filmDpi)
    {
        var plan = channel.Plan ?? HalftonePlan.Build(filmDpi, channel.Lpi, channel.AngleDegrees, channel.Shape,
            channel.MinDotPercent, channel.MaxDotPercent, 0, 100, null, channel.Style != HalftoneStyle.Solid);
        return Math.Abs(plan.Dpi - filmDpi) > 0.01 ? plan.WithDpi(filmDpi) : plan;
    }

    private static (double X, double Y) InkCenter(Mask coverage)
    {
        double sumX = 0, sumY = 0;
        long count = 0;
        for (int y = 0; y < coverage.Height; y++)
        {
            int row = y * coverage.Width;
            for (int x = 0; x < coverage.Width; x++)
            {
                if (coverage.Data[row + x] == 0) continue;
                sumX += x;
                sumY += y;
                count++;
            }
        }

        if (count == 0) return (coverage.Width / 2.0, coverage.Height / 2.0);
        return (sumX / count, sumY / count);
    }
}
