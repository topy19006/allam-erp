using Allam.Separation.Core;

namespace Allam.Separation.Halftone;

/// <summary>
/// تحويل قناع تغطية متصل لفيلم هافتون: نقط بزاوية معينة وتردد معين.
/// كل خلية (cell) بتتحول لنقطة قطرها بيتناسب مع متوسط التغطية جواها.
/// </summary>
public static class HalftoneScreen
{
    public static Mask Screen(Mask coverage, double dpi, int lpi, double angleDegrees,
        double dotGainPercent = 0, byte minDotPercent = 3, byte maxDotPercent = 98,
        string dotShape = "round", double ovalRatio = 1.35)
    {
        var cellPx = dpi / Math.Max(1, lpi);
        if (cellPx < 1.5) cellPx = 1.5;

        var result = new Mask(coverage.Width, coverage.Height);
        var rad = angleDegrees * Math.PI / 180.0;
        var cos = Math.Cos(rad);
        var sin = Math.Sin(rad);
        var diag = Math.Sqrt(coverage.Width * (double)coverage.Width + coverage.Height * (double)coverage.Height);
        var cells = (int)Math.Ceiling(diag / cellPx) + 2;

        for (var cy = -cells; cy < cells; cy++)
            for (var cx = -cells; cx < cells; cx++)
            {
                // مركز الخلية في إحداثيات الصورة
                var gx = cx * cellPx;
                var gy = cy * cellPx;
                var px = coverage.Width / 2.0 + gx * cos - gy * sin;
                var py = coverage.Height / 2.0 + gx * sin + gy * cos;

                var average = AverageCoverage(coverage, px, py, cellPx);
                if (average <= 0) continue;

                var dot = ApplyCurve(average, dotGainPercent, minDotPercent, maxDotPercent);
                if (dot <= 0) continue;

                // نصف القطر من المساحة: مساحة النقطة = تغطية × مساحة الخلية.
                // (كان ٠٫٥×الخلية×الجذر = ٧٨٫٥٪ من المساحة بس، فالتغطية الكاملة كانت
                // بتطلع سلسلة نقط متلامسة بحفر بينها بدل ما تطلع سادة.)
                // التغطية الكاملة = خلية مليانة مستطيل، مش دايرة. الدايرة بتسيب
                // حفر في الأركان حتى لو مساحتها مساوية، والحروف السادة بتطلع شبكة.
                if (dot >= 0.95)
                {
                    FillCell(result, px, py, cellPx);
                    continue;
                }

                var radius = cellPx * Math.Sqrt(dot / Math.PI);
                var oval = string.Equals(dotShape, "oval", StringComparison.OrdinalIgnoreCase);
                var ratio = Math.Clamp(ovalRatio, 1.0, 2.5);
                var rx = oval ? radius * Math.Sqrt(ratio) : radius;
                var ry = oval ? radius / Math.Sqrt(ratio) : radius;
                var reach = Math.Max(rx, ry);
                var x0 = (int)Math.Floor(px - reach);
                var x1 = (int)Math.Ceiling(px + reach);
                var y0 = (int)Math.Floor(py - reach);
                var y1 = (int)Math.Ceiling(py + reach);
                for (var y = Math.Max(0, y0); y <= Math.Min(coverage.Height - 1, y1); y++)
                    for (var x = Math.Max(0, x0); x <= Math.Min(coverage.Width - 1, x1); x++)
                    {
                        var dx = x + 0.5 - px;
                        var dy = y + 0.5 - py;
                        var u = dx * cos + dy * sin;
                        var v = -dx * sin + dy * cos;
                        var nx = u / rx;
                        var ny = v / ry;
                        if (nx * nx + ny * ny <= 1) result[x, y] = 255;
                    }
            }

        return result;
    }

    private static void FillCell(Mask target, double cx, double cy, double cellPx)
    {
        var half = cellPx * 0.5;
        var x0 = (int)Math.Max(0, Math.Floor(cx - half));
        var x1 = (int)Math.Min(target.Width - 1, Math.Ceiling(cx + half));
        var y0 = (int)Math.Max(0, Math.Floor(cy - half));
        var y1 = (int)Math.Min(target.Height - 1, Math.Ceiling(cy + half));
        for (var y = y0; y <= y1; y++)
            for (var x = x0; x <= x1; x++)
                target[x, y] = 255;
    }

    private static double AverageCoverage(Mask mask, double cx, double cy, double cellPx)
    {
        var half = cellPx * 0.5;
        var x0 = (int)Math.Max(0, Math.Floor(cx - half));
        var x1 = (int)Math.Min(mask.Width - 1, Math.Ceiling(cx + half));
        var y0 = (int)Math.Max(0, Math.Floor(cy - half));
        var y1 = (int)Math.Min(mask.Height - 1, Math.Ceiling(cy + half));
        if (x1 < x0 || y1 < y0) return 0;

        long sum = 0;
        long n = 0;
        for (var y = y0; y <= y1; y++)
            for (var x = x0; x <= x1; x++)
            {
                sum += mask[x, y];
                n++;
            }

        return n == 0 ? 0 : sum / (n * 255.0);
    }

    /// <summary>منحنى النقطة: dot gain بيزوّد الحبر، والحدود بتمنع النقط الميتة والمسدودة.</summary>
    public static double ApplyCurve(double average, double dotGainPercent, byte minDotPercent, byte maxDotPercent)
    {
        var v = Math.Clamp(average, 0, 1);
        var gain = Math.Clamp(dotGainPercent, 0, 60) / 100.0;
        v = Math.Clamp(v + gain * v * (1 - v) * 2, 0, 1);
        if (v <= 0.004) return 0;
        var min = minDotPercent / 100.0;
        var max = maxDotPercent / 100.0;
        return Math.Clamp(v, min, max);
    }

    /// <summary>
    /// الخط الرفيع مش بيتطبع بنقط: أي حبر أرفع من حوالي خليتين بيتحول لصف نقط
    /// والخط يتقطع. الـRIPs بتحافظ على الخط رفيع صلب، وإحنا كمان.
    /// القاعدة: بكسل حبر (≥١٢٨) حواليه حبر قليل (أقل من ٥٥٪ في دايرة خلية)
    /// = خط رفيع، بيتطبع صلب مش منقّط.
    /// </summary>
    /// <summary>فيلم سادة: الشبلونة نفسها بلا شبكة — الحبر بيتطبع زي ما هو في التصميم.</summary>
    public static Mask Solid(Mask plate)
    {
        var result = new Mask(plate.Width, plate.Height);
        for (var i = 0; i < plate.Data.Length; i++)
            result.Data[i] = plate.Data[i] >= 128 ? (byte)255 : (byte)0;
        return result;
    }

    public static long PreserveThinLines(Mask plate, Mask screen, double cellPx)
    {
        var radius = Math.Max(2, (int)Math.Round(cellPx));
        var width = plate.Width;
        var height = plate.Height;

        // مجموع متكامل على «هل البكسل حبر» — بيتحسب مرة واحدة.
        var integral = new int[(long)width * height];
        for (var y = 0; y < height; y++)
        {
            long rowSum = 0;
            for (var x = 0; x < width; x++)
            {
                rowSum += plate[x, y] >= 128 ? 1 : 0;
                integral[(long)y * width + x] =
                    (int)(rowSum + (y > 0 ? integral[(long)(y - 1) * width + x] : 0));
            }
        }

        long changed = 0;
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var x0 = Math.Max(0, x - radius);
                var x1 = Math.Min(width - 1, x + radius);
                var y0 = Math.Max(0, y - radius);
                var y1 = Math.Min(height - 1, y + radius);
                var area = (long)(x1 - x0 + 1) * (y1 - y0 + 1);
                var sum = integral[(long)y1 * width + x1]
                          - (x0 > 0 ? integral[(long)y1 * width + (x0 - 1)] : 0)
                          - (y0 > 0 ? integral[(long)(y0 - 1) * width + x1] : 0)
                          + (y0 > 0 && x0 > 0 ? integral[(long)(y0 - 1) * width + (x0 - 1)] : 0);
                if (sum * 100 / area >= 55) continue; // منطقة كبيرة: تفضل هافتون

                // منطقة رفيعة: الشبلونة نفسها هي الفيلم — حبر مكان حبر، وأبيض مكان أبيض.
                // كده النقط اللي بتطلع بره الخط بتتشال، والخط بيطلع متصل بعرضه الحقيقي.
                var want = plate[x, y] >= 128 ? (byte)255 : (byte)0;
                if (screen[x, y] != want)
                {
                    screen[x, y] = want;
                    changed++;
                }
            }

        return changed;
    }

    /// <summary>يقلل قناع الأرضية بمقدار تشوك بالمليمتر (حتى ما يبانش الأبيض من ورا الحبر).</summary>
    public static Mask Choke(Mask mask, double chokeMm, double dpi)
    {
        var radius = (int)Math.Round(chokeMm / 25.4 * dpi);
        if (radius <= 0) return mask.Clone();

        var result = new Mask(mask.Width, mask.Height);
        for (var y = 0; y < mask.Height; y++)
            for (var x = 0; x < mask.Width; x++)
            {
                if (mask[x, y] == 0) continue;
                var inside = true;
                for (var dy = -radius; dy <= radius && inside; dy++)
                    for (var dx = -radius; dx <= radius; dx++)
                    {
                        if (dx * dx + dy * dy > radius * radius) continue;
                        var nx = x + dx;
                        var ny = y + dy;
                        if (nx < 0 || ny < 0 || nx >= mask.Width || ny >= mask.Height || mask[nx, ny] == 0)
                        {
                            inside = false;
                            break;
                        }
                    }

                if (inside) result[x, y] = mask[x, y];
            }

        return result;
    }
}
