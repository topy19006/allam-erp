using Allam.Separation.Colors;
using Allam.Separation.Core;

namespace Allam.Separation.Analysis;

/// <summary>
/// صورة العميل بتيجي بأي دقة (٧٣٦ بكسل من الموبايل = ٦٧ DPI). الفيلم لازم يطلع على دقة المخرج
/// (٣٠٠ DPI)، فالتكبير بيتحدد تلقائيًا من الصورة نفسها: ٦٧ DPI = ٤×، ١٥٠ DPI = ٢×،
/// ٣٠٠+ = مفيش تكبير. مفيش إعداد بيسأل المستخدم — القرار من الدقة.
/// </summary>
public static class AutoUpscale
{
    /// <summary>دقة الفيلم المعتمدة — أقل منها بيتكبّر، وأعلى منها مفيش تكبير.</summary>
    public const double TargetDpi = 300;

    /// <summary>أقصى تكبير مسموح — فوق كده الصورة بتبقى مدهّنة مش أدق.</summary>
    public const int MaxFactor = 4;

    /// <summary>حد أمان للذاكرة: لو التكبير هيعدّي الحد ده من البكسلات بنخفّضه.</summary>
    public const long MaxPixels = 40_000_000;

    public sealed record Outcome(PixelBuffer Image, int Factor, double FromDpi, double ToDpi);

    public static Outcome Apply(PixelBuffer image, double targetDpi)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (targetDpi <= 0 || image.Dpi <= 0) return new Outcome(image, 1, image.Dpi, image.Dpi);
        if (image.Dpi >= targetDpi - 0.01) return new Outcome(image, 1, image.Dpi, image.Dpi);

        var factor = (int)Math.Ceiling(targetDpi / image.Dpi);
        factor = Math.Clamp(factor, 2, MaxFactor);
        while (factor > 1 && (long)image.Width * factor * image.Height * factor > MaxPixels) factor--;
        if (factor <= 1) return new Outcome(image, 1, image.Dpi, image.Dpi);

        var width = image.Width * factor;
        var height = image.Height * factor;
        var up = new PixelBuffer(width, height, image.Dpi * factor);

        // Bilinear: كل بكسل جديد بياخد المتوسط الموزون لأقرب ٤ بكسلات في الأصل.
        for (var y = 0; y < height; y++)
        {
            var sourceY = (y + 0.5) / factor - 0.5;
            var y0 = (int)Math.Floor(sourceY);
            var fy = sourceY - y0;
            var y1 = Math.Clamp(y0 + 1, 0, image.Height - 1);
            y0 = Math.Clamp(y0, 0, image.Height - 1);

            for (var x = 0; x < width; x++)
            {
                var sourceX = (x + 0.5) / factor - 0.5;
                var x0 = (int)Math.Floor(sourceX);
                var fx = sourceX - x0;
                var x1 = Math.Clamp(x0 + 1, 0, image.Width - 1);
                x0 = Math.Clamp(x0, 0, image.Width - 1);

                var colour = Blend(
                    Blend(image.GetRgb(x0, y0), image.GetRgb(x1, y0), fx),
                    Blend(image.GetRgb(x0, y1), image.GetRgb(x1, y1), fx),
                    fy);

                var alpha = (byte)Math.Round(
                    (image.GetAlpha(x0, y0) * (1 - fx) + image.GetAlpha(x1, y0) * fx) * (1 - fy) +
                    (image.GetAlpha(x0, y1) * (1 - fx) + image.GetAlpha(x1, y1) * fx) * fy);

                var offset = up.Offset(x, y);
                up.Data[offset] = colour.B;
                up.Data[offset + 1] = colour.G;
                up.Data[offset + 2] = colour.R;
                up.Data[offset + 3] = alpha;
            }
        }

        return new Outcome(up, factor, image.Dpi, up.Dpi);
    }

    private static Rgb Blend(Rgb a, Rgb b, double t) => new(
        (byte)Math.Round(a.R + (b.R - a.R) * t),
        (byte)Math.Round(a.G + (b.G - a.G) * t),
        (byte)Math.Round(a.B + (b.B - a.B) * t));
}
