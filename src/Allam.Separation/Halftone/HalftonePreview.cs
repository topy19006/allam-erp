using Allam.Separation.Colors;
using Allam.Separation.Core;

namespace Allam.Separation.Halftone;

/// <summary>
/// تحويل تغطية قناة واحدة (٨ بت: ٠–٢٥٥ لكل بكسل) لصورة نقاط بنفس السكرين اللي بيروح
/// للمخرج، فالمعاينة بتطابق الفيلم بالظبط. بيشتغل على قناة واحدة عند الطلب، وفيه نسخة
/// **شريحة شريحة** عشان القنوات الكبيرة ما تحتاجش تتحمل كاملة في الذاكرة.
/// </summary>
public static class HalftonePreview
{
    /// <summary>يرسم قناة واحدة (Mask) على خلفية بيضا أو شفافة.</summary>
    public static PixelBuffer Render(Mask coverage, HalftoneScreen screen, Rgb? ink = null, Rgb? background = null)
    {
        ArgumentNullException.ThrowIfNull(coverage);
        return Render(coverage.Data, coverage.Width, coverage.Height, screen, ink, background);
    }

    /// <summary>يرسم تغطية قناة واحدة من مصفوفة ٨ بت مباشرة (من غير Mask).</summary>
    public static PixelBuffer Render(byte[] coverage, int width, int height, HalftoneScreen screen, Rgb? ink = null, Rgb? background = null)
    {
        ArgumentNullException.ThrowIfNull(coverage);
        ArgumentNullException.ThrowIfNull(screen);
        if (coverage.Length < (long)width * height) throw new ArgumentException("مصفوفة التغطية أصغر من المقاس.", nameof(coverage));

        var result = new PixelBuffer(width, height, screen.Dpi);
        if (background is { } bg) result.Fill(bg);
        RenderBand(coverage, width, height, 0, height, screen, ink, result.Data);
        return result;
    }

    /// <summary>
    /// يرسم شريحة صفوف [rowStart, rowStart+rowCount) من القناة في بَفر BGRA جاهز.
    /// الذاكرة المطلوبة = صفوف الشريحة بس، فقناة ١٠٠ مليون بكسل تتسكرين شريحة شريحة.
    /// </summary>
    public static void RenderBand(
        byte[] coverage, int width, int height, int rowStart, int rowCount,
        HalftoneScreen screen, Rgb? ink, byte[] destination)
    {
        ArgumentNullException.ThrowIfNull(coverage);
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(destination);
        if (rowStart < 0 || rowCount < 0 || rowStart + rowCount > height)
            throw new ArgumentOutOfRangeException(nameof(rowCount), "الشريحة خارج القناة.");
        if (destination.Length < (long)rowCount * width * 4)
            throw new ArgumentException("بَفر الشريحة أصغر من المطلوب.", nameof(destination));

        var colour = ink ?? Rgb.Black;
        for (int row = 0; row < rowCount; row++)
        {
            int y = rowStart + row;
            int srcRow = y * width;
            int dstRow = row * width * 4;
            for (int x = 0; x < width; x++)
            {
                byte value = coverage[srcRow + x];
                if (value == 0 || !screen.IsInk(x, y, value)) continue;
                int d = dstRow + x * 4;
                destination[d] = colour.B;
                destination[d + 1] = colour.G;
                destination[d + 2] = colour.R;
                destination[d + 3] = 255;
            }
        }
    }

    /// <summary>يرسم قناة بخطة الهافتون الكاملة (منحنى الدرجات + أقل/أكبر نقطة + قوة النقطة)،
    /// فالمعاينة اللي المستخدم بيشوفها هي الفيلم نفسه بالظبط.</summary>
    public static PixelBuffer Render(Mask coverage, HalftonePlan plan, Rgb? ink = null, Rgb? background = null)
    {
        ArgumentNullException.ThrowIfNull(coverage);
        return Render(coverage.Data, coverage.Width, coverage.Height, plan, ink, background);
    }

    /// <summary>نفس الرسم من مصفوفة تغطية ٨ بت.</summary>
    public static PixelBuffer Render(byte[] coverage, int width, int height, HalftonePlan plan, Rgb? ink = null, Rgb? background = null)
    {
        ArgumentNullException.ThrowIfNull(coverage);
        ArgumentNullException.ThrowIfNull(plan);
        if (coverage.Length < (long)width * height) throw new ArgumentException("مصفوفة التغطية أصغر من المقاس.", nameof(coverage));

        var result = new PixelBuffer(width, height, plan.Dpi);
        if (background is { } bg) result.Fill(bg);
        RenderBand(coverage, width, height, 0, height, plan, ink, result.Data);
        return result;
    }

    /// <summary>شريحة صفوف من قناة بخطة الهافتون في بَفر BGRA جاهز.</summary>
    public static void RenderBand(
        byte[] coverage, int width, int height, int rowStart, int rowCount,
        HalftonePlan plan, Rgb? ink, byte[] destination)
    {
        ArgumentNullException.ThrowIfNull(coverage);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(destination);
        if (rowStart < 0 || rowCount < 0 || rowStart + rowCount > height)
            throw new ArgumentOutOfRangeException(nameof(rowCount), "الشريحة خارج القناة.");
        if (destination.Length < (long)rowCount * width * 4)
            throw new ArgumentException("بَفر الشريحة أصغر من المطلوب.", nameof(destination));

        var colour = ink ?? Rgb.Black;
        var screen = plan.Screen;
        for (int row = 0; row < rowCount; row++)
        {
            int y = rowStart + row;
            int srcRow = y * width;
            int dstRow = row * width * 4;
            for (int x = 0; x < width; x++)
            {
                byte film = plan.FilmCoverage(coverage[srcRow + x]);
                if (film == 0) continue;
                bool dot = screen is null ? film > 127 : screen.IsInk(x, y, film);
                if (!dot) continue;
                int d = dstRow + x * 4;
                destination[d] = colour.B;
                destination[d + 1] = colour.G;
                destination[d + 2] = colour.R;
                destination[d + 3] = 255;
            }
        }
    }

    /// <summary>نسبة البكسلات اللي هتتطبع فعلًا بعد السكرين (٠–١) لقناة واحدة.</summary>
    public static double InkShare(Mask coverage, HalftoneScreen screen)
    {
        ArgumentNullException.ThrowIfNull(coverage);
        return InkShare(coverage.Data, coverage.Width, coverage.Height, screen);
    }

    /// <summary>نسبة الحبر الفعلية لقناة واحدة من مصفوفة ٨ بت.</summary>
    public static double InkShare(byte[] coverage, int width, int height, HalftoneScreen screen)
    {
        ArgumentNullException.ThrowIfNull(coverage);
        ArgumentNullException.ThrowIfNull(screen);

        long inked = 0;
        for (int y = 0; y < height; y++)
        {
            int row = y * width;
            for (int x = 0; x < width; x++)
            {
                byte value = coverage[row + x];
                if (value != 0 && screen.IsInk(x, y, value)) inked++;
            }
        }
        return (double)inked / Math.Max(1, (long)width * height);
    }
}
