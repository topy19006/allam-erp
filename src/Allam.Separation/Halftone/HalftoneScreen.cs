using Allam.Separation.Core;

namespace Allam.Separation.Halftone;

/// <summary>
/// تحويل قناع تغطية متصل لفيلم هافتون: نقط بزاوية معينة وتردد معين.
/// كل خلية (cell) بتتحول لنقطة مساحتها = متوسط التغطية جواها × مساحة الخلية.
///
/// فوق ٥٠٪ الخلية بتتطبع مليانة والنقطة بتتحول لحفرة في وسطها — زي الـRIPs:
/// الدايرة اللي مساحتها ٩٥٪ من خلية أكبر من الخلية نفسها، فبتتلامس مع اللي جنبها
/// وتتغطى مرتين، والفيلم بيطلع أفتح من التصميم (كان ٩٠٪ بيطلع ٨٦٫٥٪، و٩٦٪ بيقفز لـ٩٩٪).
/// </summary>
public static class HalftoneScreen
{
    /// <summary>أقل تردد مسموح في الورشة — أقل من كده النقط بتبان.</summary>
    public const int MinLpi = 25;

    /// <summary>أعلى تردد مسموح — أكتر من كده الشبلونة بتتسدّ.</summary>
    public const int MaxLpi = 65;

    /// <summary>أصغر خلية ممكنة بالبكسل — أقل من كده النقطة مش هتترسم.</summary>
    private const double MinCellPx = 1.5;

    /// <summary>تحت الحجم ده النقطة مش بتترسم كشكل، فبنقطّع بالتقطيع المرتّب بدل ما نطلع بقع.</summary>
    private const double MinDotCellPx = 3.0;

    /// <summary>مصفوفة ٨×٨ للتقطيع المرتّب (Bayer) — متوسط الحبر بيطلع زي التغطية بالظبط.</summary>
    private static readonly byte[] Bayer8 =
    {
        0, 32, 8, 40, 2, 34, 10, 42,
        48, 16, 56, 24, 50, 18, 58, 26,
        12, 44, 4, 36, 14, 46, 6, 38,
        60, 28, 52, 20, 62, 30, 54, 22,
        3, 35, 11, 43, 1, 33, 9, 41,
        51, 19, 59, 27, 49, 17, 57, 25,
        15, 47, 7, 39, 13, 45, 5, 37,
        63, 31, 55, 23, 61, 29, 53, 21,
    };

    /// <summary>
    /// تقطيع مرتّب: بكسل يبقى حبر لو تغطيته أكبر من عتبة الخلية في المصفوفة.
    /// بيحافظ على متوسط التغطية لما الخلية تبقى أصغر من إنها تتشكّل نقطة.
    /// </summary>
    private static Mask OrderedDither(Mask coverage, double dotGainPercent, byte minDotPercent, byte maxDotPercent)
    {
        var result = new Mask(coverage.Width, coverage.Height);
        for (var y = 0; y < coverage.Height; y++)
        {
            var row = y * coverage.Width;
            var matrixRow = (y & 7) * 8;
            for (var x = 0; x < coverage.Width; x++)
            {
                var value = coverage.Data[row + x] / 255.0;
                if (value <= 0) continue;
                var dot = ApplyCurve(value, dotGainPercent, minDotPercent, maxDotPercent);
                if (dot <= 0) continue;
                var threshold = (Bayer8[matrixRow + (x & 7)] + 0.5) / 64.0;
                if (dot > threshold) result.Data[row + x] = 255;
            }
        }

        if (result.CountNonZero() == 0 && coverage.CountNonZero() > 0) return Solid(coverage);
        return result;
    }

    public static readonly string[] Shapes = { "round", "oval", "square", "diamond", "line" };

    private enum ShapeKind { Round, Oval, Square, Diamond, Line }

    /// <summary>
    /// مصفوفة ترتيب ٤×٤ لتهدئة حد النقطة نصف بكسل. من غيرها، الشاشة اللي زاويتها ٠°
    /// بتحط كل النقط على نفس إزاحة البكسل، فخطأ التقريب بيتجمع: ٤٠٪ كانت بتطلع ٤٣٫٧٥٪.
    ///
    /// المقابل: حد النقطة بيطلع متعرج ١ بكسل في الشاشات اللي زاويتها ٠° أو ٩٠° (بالبكسل،
    /// مش بالمليمتر: ٠٫٠٣٥ مم على ٧٢٠ DPI). على الزوايا التانية التعرج بيتوزّع ومش باين.
    /// لو المطبعة اشتكت من خشونة الحد، الحل إما تهدئة أنعم (jitter أقل) أو تنعيم الحد
    /// بخطوة منفصلة — والاتنين بيغيّروا دقة التغطية، فبيتقاسوا الأول.
    /// </summary>
    private static readonly double[] EdgeDither =
    {
        0.5, 8.5, 2.5, 10.5,
        12.5, 4.5, 14.5, 6.5,
        3.5, 11.5, 1.5, 9.5,
        15.5, 7.5, 13.5, 5.5,
    };

    private static ShapeKind KindOf(string shape) => shape switch
    {
        "oval" => ShapeKind.Oval,
        "square" => ShapeKind.Square,
        "diamond" => ShapeKind.Diamond,
        "line" => ShapeKind.Line,
        _ => ShapeKind.Round,
    };

    public static Mask Screen(Mask coverage, double dpi, int lpi, double angleDegrees,
        double dotGainPercent = 0, byte minDotPercent = 3, byte maxDotPercent = 98,
        string dotShape = "round", double ovalRatio = 1.35)
    {
        var result = new Mask(coverage.Width, coverage.Height);
        if (coverage.Width <= 0 || coverage.Height <= 0) return result;

        // المدخلات بتتظبط هنا: قيمة غلط ماينفعش تطلع فيلم فاضي من غير ما حد يعرف.
        dpi = SafeDpi(dpi);
        lpi = SafeLpi(lpi);
        angleDegrees = SafeAngle(angleDegrees);
        dotGainPercent = SafeGain(dotGainPercent);
        (minDotPercent, maxDotPercent) = SafeDotRange(minDotPercent, maxDotPercent);
        var shape = NormalizeShape(dotShape);
        var kind = KindOf(shape);
        var ratio = SafeRatio(ovalRatio);

        var cellPx = Math.Max(MinCellPx, dpi / Math.Max(1, lpi));

        // خلية أصغر من ٣ بكسل: النقطة مش هتلاقي مكان تترسم فيه (٦٥ خط على ١٥٠ DPI = ٢٫٣ بكسل).
        // بنحوّل للتقطيع المرتّب (ordered dither): التغطية تفضل مظبوطة، والشكل هو اللي بيتنازل عنه.
        if (cellPx < MinDotCellPx)
            return OrderedDither(coverage, dotGainPercent, minDotPercent, maxDotPercent);
        var rad = angleDegrees * Math.PI / 180.0;
        var cos = Math.Cos(rad);
        var sin = Math.Sin(rad);

        // حدود الخلايا اللي بتغطي الصورة بالظبط (بدل ما نلف على مربع قطر الصورة كله)
        var (cxMin, cxMax, cyMin, cyMax) = CellRange(coverage.Width, coverage.Height, cellPx, cos, sin);
        var half = cellPx * 0.5;

        for (var cy = cyMin; cy <= cyMax; cy++)
        for (var cx = cxMin; cx <= cxMax; cx++)
        {
            var gx = cx * cellPx;
            var gy = cy * cellPx;
            var px = coverage.Width / 2.0 + gx * cos - gy * sin;
            var py = coverage.Height / 2.0 + gx * sin + gy * cos;

            var average = AverageCoverage(coverage, px, py, cellPx);
            if (average <= 0) continue;

            var dot = ApplyCurve(average, dotGainPercent, minDotPercent, maxDotPercent);
            // خلية تغطيتها ١٠٠٪ بتتطبع سادة — التصميم السادة مش شبكة بحفر.
            if (average >= 0.999) dot = 1;
            if (dot <= 0) continue;

            if (dot >= 0.999)
            {
                FillCell(result, px, py, half, cos, sin);
                continue;
            }

            if (dot >= 0.5) DrawHole(result, px, py, cellPx, dot, kind, ratio, cos, sin);
            else DrawDot(result, px, py, cellPx, dot, kind, ratio, cos, sin);
        }

        // ضمانة: لو الشبلونة فيها حبر والفيلم طلع فاضي (تصميم أصغر من خلية، أو حد رفيع
        // وقع بين النقط) بنرجع سادة — فيلم فاضي من تصميم فيه حبر عيب مش حالة حافة.
        if (result.CountNonZero() == 0 && coverage.CountNonZero() > 0)
            return Solid(coverage);

        return result;
    }

    /// <summary>نقطة مساحتها dot × مساحة الخلية (تحت ٥٠٪).</summary>
    private static void DrawDot(Mask target, double px, double py, double cellPx, double dot,
        ShapeKind shape, double ratio, double cos, double sin)
        => Rasterize(target, px, py, cellPx * 0.6, cellPx, dot, shape, ratio, cos, sin, hole: false);

    /// <summary>خلية مليانة بحفرة مساحتها (١ − dot) × مساحة الخلية (فوق ٥٠٪).</summary>
    private static void DrawHole(Mask target, double px, double py, double cellPx, double dot,
        ShapeKind shape, double ratio, double cos, double sin)
        => Rasterize(target, px, py, cellPx * 0.72, cellPx, 1 - dot, shape, ratio, cos, sin, hole: true);

    /// <summary>
    /// رسم خلية واحدة. hole=false: نقطة مساحتها share من الخلية.
    /// hole=true: الخلية كلها حبر ما عدا حفرة مساحتها share.
    ///
    /// كل شكل بياخد حلقة رسم متخصصة (مفيش switch جوه حلقة البكسل): القرار على الشكل
    /// مرة واحدة لكل خلية، والحلقة نفسها زي ما هي — أسرع ٣٫٥ مرة من قرار لكل بكسل.
    /// </summary>
    private static void Rasterize(Mask target, double px, double py, double reach, double cellPx, double share,
        ShapeKind shape, double ratio, double cos, double sin, bool hole)
    {
        var area = share * cellPx * cellPx;
        var half = cellPx * 0.5;
        double a, b, c;
        switch (shape)
        {
            case ShapeKind.Square:
                a = b = Math.Sqrt(area) * 0.5;
                c = 0;
                break;
            case ShapeKind.Diamond:
                a = b = c = Math.Sqrt(area * 0.5);
                break;
            case ShapeKind.Line:
                a = half;
                b = area / cellPx * 0.5;
                c = 0;
                break;
            case ShapeKind.Oval:
            {
                var r = Math.Sqrt(area / Math.PI);
                a = r * Math.Sqrt(ratio);
                b = r / Math.Sqrt(ratio);
                c = 0;
                break;
            }
            default:
                a = b = Math.Sqrt(area / Math.PI);
                c = 0;
                break;
        }

        if (!hole)
        {
            var shapeReach = Math.Max(Math.Max(a, b), c) + 1.0;
            if (shapeReach < reach) reach = shapeReach;
        }

        var xStart = Math.Max(0, (int)Math.Floor(px - reach));
        var xEnd = Math.Min(target.Width - 1, (int)Math.Ceiling(px + reach));
        var yStart = Math.Max(0, (int)Math.Floor(py - reach));
        var yEnd = Math.Min(target.Height - 1, (int)Math.Ceiling(py + reach));
        if (xEnd < xStart || yEnd < yStart) return;

        switch (shape)
        {
            case ShapeKind.Diamond:
                PaintDiamond(target, xStart, xEnd, yStart, yEnd, px, py, cos, sin, a, hole, half);
                break;
            case ShapeKind.Square:
            case ShapeKind.Line:
                PaintRect(target, xStart, xEnd, yStart, yEnd, px, py, cos, sin, a, b, hole, half);
                break;
            default:
                if (hole) PaintEllipse(target, xStart, xEnd, yStart, yEnd, px, py, cos, sin, a, b, true, half);
                else PaintEllipseDot(target, xStart, xEnd, yStart, yEnd, px, py, cos, sin, a, b);
                break;
        }
    }

    private static void PaintEllipse(Mask target, int xStart, int xEnd, int yStart, int yEnd,
        double px, double py, double cos, double sin, double a, double b, bool hole, double half)
    {
        var invA = 1.0 / (a * a);
        var invB = 1.0 / (b * b);
        var width = target.Width;
        var data = target.Data;
        for (var y = yStart; y <= yEnd; y++)
        {
            var dy = y + 0.5 - py;
            var row = y * width;
            for (var x = xStart; x <= xEnd; x++)
            {
                var dx = x + 0.5 - px;
                var u = dx * cos + dy * sin;
                var v = -dx * sin + dy * cos;
                var inside = u * u * invA + v * v * invB <= 1;
                if (hole)
                {
                    if (u < -half - 1e-6 || u > half + 1e-6 || v < -half - 1e-6 || v > half + 1e-6) continue;
                    if (inside) continue;
                    data[row + x] = 255;
                }
                else if (inside)
                {
                    data[row + x] = 255;
                }
            }
        }
    }

    /// <summary>مسار النقطة لوحده: حلقة بشرط واحد بدل شرطين — أسرع بكتير في الرسم.</summary>
    private static void PaintEllipseDot(Mask target, int xStart, int xEnd, int yStart, int yEnd,
        double px, double py, double cos, double sin, double a, double b)
    {
        var invA = 1.0 / (a * a);
        var invB = 1.0 / (b * b);
        var jitter = 0.9 / Math.Max(0.5, Math.Min(a, b));
        var width = target.Width;
        var data = target.Data;
        Span<double> limit = stackalloc double[4];
        for (var y = yStart; y <= yEnd; y++)
        {
            var dy = y + 0.5 - py;
            var row = y * width;
            var ditherRow = (y & 3) * 4;
            for (var k = 0; k < 4; k++) limit[k] = 1 + (EdgeDither[ditherRow + k] - 7.5) / 8.0 * jitter;
            for (var x = xStart; x <= xEnd; x++)
            {
                var dx = x + 0.5 - px;
                var u = dx * cos + dy * sin;
                var v = -dx * sin + dy * cos;
                if (u * u * invA + v * v * invB <= limit[x & 3]) data[row + x] = 255;
            }
        }
    }

    private static void PaintDiamond(Mask target, int xStart, int xEnd, int yStart, int yEnd,
        double px, double py, double cos, double sin, double c, bool hole, double half)
    {
        var width = target.Width;
        var data = target.Data;
        for (var y = yStart; y <= yEnd; y++)
        {
            var dy = y + 0.5 - py;
            var row = y * width;
            for (var x = xStart; x <= xEnd; x++)
            {
                var dx = x + 0.5 - px;
                var u = dx * cos + dy * sin;
                var v = -dx * sin + dy * cos;
                var inside = Math.Abs(u) + Math.Abs(v) <= c;
                if (hole)
                {
                    if (u < -half - 1e-6 || u > half + 1e-6 || v < -half - 1e-6 || v > half + 1e-6) continue;
                    if (inside) continue;
                    data[row + x] = 255;
                }
                else if (inside)
                {
                    data[row + x] = 255;
                }
            }
        }
    }

    private static void PaintRect(Mask target, int xStart, int xEnd, int yStart, int yEnd,
        double px, double py, double cos, double sin, double a, double b, bool hole, double half)
    {
        var width = target.Width;
        var data = target.Data;
        for (var y = yStart; y <= yEnd; y++)
        {
            var dy = y + 0.5 - py;
            var row = y * width;
            for (var x = xStart; x <= xEnd; x++)
            {
                var dx = x + 0.5 - px;
                var u = dx * cos + dy * sin;
                var v = -dx * sin + dy * cos;
                var inside = Math.Abs(u) <= a && Math.Abs(v) <= b;
                if (hole)
                {
                    if (u < -half - 1e-6 || u > half + 1e-6 || v < -half - 1e-6 || v > half + 1e-6) continue;
                    if (inside) continue;
                    data[row + x] = 255;
                }
                else if (inside)
                {
                    data[row + x] = 255;
                }
            }
        }
    }

    /// <summary>مربع الخلية نفسه (بدون حفرة) — التغطية الكاملة.</summary>
    private static void FillCell(Mask target, double px, double py, double half, double cos, double sin)
    {
        var reach = half * 1.45;
        var xStart = Math.Max(0, (int)Math.Floor(px - reach));
        var xEnd = Math.Min(target.Width - 1, (int)Math.Ceiling(px + reach));
        var yStart = Math.Max(0, (int)Math.Floor(py - reach));
        var yEnd = Math.Min(target.Height - 1, (int)Math.Ceiling(py + reach));
        for (var y = yStart; y <= yEnd; y++)
        {
            var dy = y + 0.5 - py;
            for (var x = xStart; x <= xEnd; x++)
            {
                var dx = x + 0.5 - px;
                var u = dx * cos + dy * sin;
                var v = -dx * sin + dy * cos;
                if (Math.Abs(u) <= half + 1e-6 && Math.Abs(v) <= half + 1e-6) target[x, y] = 255;
            }
        }
    }

    /// <summary>أول وأخر خلية في اتجاهي الشبكة اللي بيتقاطعوا مع الصورة.</summary>
    private static (int CxMin, int CxMax, int CyMin, int CyMax) CellRange(int w, int h, double cellPx,
        double cos, double sin)
    {
        double minX = double.MaxValue, maxX = double.MinValue, minY = double.MaxValue, maxY = double.MinValue;
        Span<(double X, double Y)> corners = stackalloc (double, double)[]
        {
            (0, 0), (w, 0), (0, h), (w, h),
        };
        foreach (var (x, y) in corners)
        {
            var dx = x - w / 2.0;
            var dy = y - h / 2.0;
            // عكس الدوران: من إحداثيات الصورة لإحداثيات الشبكة
            var gx = (dx * cos + dy * sin) / cellPx;
            var gy = (-dx * sin + dy * cos) / cellPx;
            if (gx < minX) minX = gx;
            if (gx > maxX) maxX = gx;
            if (gy < minY) minY = gy;
            if (gy > maxY) maxY = gy;
        }

        return ((int)Math.Floor(minX) - 2, (int)Math.Ceiling(maxX) + 2,
            (int)Math.Floor(minY) - 2, (int)Math.Ceiling(maxY) + 2);
    }

    private static double AverageCoverage(Mask mask, double cx, double cy, double cellPx)
    {
        var half = cellPx * 0.5;
        // خلية مركزها بره الصورة (خلية الحافة) لسه بتغطي جزء منها — مركز البحث بيتقرّب
        // لجوه، وإلا الخلية دي كانت بتتشال كأنها فاضية ويسيب شريط أبيض على الحافة.
        cx = Math.Clamp(cx, 0, mask.Width - 1);
        cy = Math.Clamp(cy, 0, mask.Height - 1);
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

    /// <summary>
    /// منحنى النقطة: dot gain حقيقة على المكبس (الحبر بينتشر فالنقطة بتكبر)، فالفيلم لازم
    /// يطلع أقل من القناع بنفس المقدار عشان المطبوع يقع على درجة التصميم. قبل كده كان
    /// بيزوّد الحبر على الفيلم — يعني تعويض في الاتجاه الغلط، والفيلم بيطبع أغمق من القناع
    /// بـ١٢–٢١٪ نسبي. صفر = الفيلم = القناع بالحرف، والحدود بتمنع النقط الميتة والمسدودة.
    /// </summary>
    public static double ApplyCurve(double average, double dotGainPercent, byte minDotPercent, byte maxDotPercent)
    {
        var v = Math.Clamp(double.IsNaN(average) ? 0 : average, 0, 1);
        var gain = Math.Clamp(SafeGain(dotGainPercent), 0, 60) / 100.0;
        v = Math.Clamp(v - gain * v * (1 - v) * 2, 0, 1);
        if (v <= 0.004) return 0;
        var (min, max) = SafeDotRange(minDotPercent, maxDotPercent);
        return Math.Clamp(v, min / 100.0, max / 100.0);
    }

    /// <summary>فيلم سادة: الشبلونة نفسها بلا شبكة — الحبر بيتطبع زي ما هو في التصميم.</summary>
    public static Mask Solid(Mask plate)
    {
        var result = new Mask(plate.Width, plate.Height);
        for (var i = 0; i < plate.Data.Length; i++)
            result.Data[i] = plate.Data[i] >= 128 ? (byte)255 : (byte)0;
        return result;
    }

    /// <summary>
    /// الخط الرفيع مش بيتطبع بنقط: أي حبر أرفع من حوالي خليتين بيتحول لصف نقط
    /// والخط يتقطع. الـRIPs بتحافظ على الخط رفيع صلب، وإحنا كمان.
    /// القاعدة: بكسل حبر (≥١٢٨) وحواليه حبر قليل (أقل من ٥٥٪ في مربع خلية)
    /// = خط رفيع، بيتطبع صلب مش منقّط.
    ///
    /// منطقة ملهاش أي حبر في المربع مش «خط رفيع» — دي تدرّج عادي (٤٠٪ مثلاً) والهافتون
    /// بتاعها بيفضل زي ما هو. (قبل كده كانت بتتمسح بالكامل: أي تغطية تحت ٥٠٪ كانت بتختفي.)
    /// </summary>
    public static long PreserveThinLines(Mask plate, Mask screen, double cellPx)
    {
        var width = plate.Width;
        var height = plate.Height;
        if (width <= 0 || height <= 0 || screen.Width != width || screen.Height != height) return 0;

        var radius = Math.Max(2, (int)Math.Round(cellPx));
        // مجموع الحبر في عمود واحد جوه شريط الصفوف الحالي — بيتحدّث صف بصف.
        var colInk = new int[width];
        long changed = 0;

        void AddRow(int y, int sign)
        {
            if (y < 0 || y >= height) return;
            var row = y * width;
            for (var x = 0; x < width; x++)
                if (plate.Data[row + x] >= 128) colInk[x] += sign;
        }

        for (var y = -radius; y <= radius; y++) AddRow(y, +1);

        for (var y = 0; y < height; y++)
        {
            if (y > 0)
            {
                AddRow(y + radius, +1);
                AddRow(y - radius - 1, -1);
            }

            // مجموع متحرك على عرض الصف
            var xStart = 0;
            var xEnd = Math.Min(width - 1, radius);
            long window = 0;
            for (var x = xStart; x <= xEnd; x++) window += colInk[x];

            for (var x = 0; x < width; x++)
            {
                if (x > 0)
                {
                    var add = x + radius;
                    var drop = x - radius - 1;
                    if (add < width) window += colInk[add];
                    if (drop >= 0) window -= colInk[drop];
                }

                if (window == 0) continue; // مفيش حبر خالص — تدرّج عادي، سيب الهافتون
                var x0 = Math.Max(0, x - radius);
                var x1 = Math.Min(width - 1, x + radius);
                var y0 = Math.Max(0, y - radius);
                var y1 = Math.Min(height - 1, y + radius);
                var area = (long)(x1 - x0 + 1) * (y1 - y0 + 1);
                if (window * 100 >= area * 55) continue; // منطقة كبيرة: تفضل هافتون

                var index = y * width + x;
                var want = plate.Data[index] >= 128 ? (byte)255 : (byte)0;
                if (screen.Data[index] != want)
                {
                    screen.Data[index] = want;
                    changed++;
                }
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

    // ---------- تنظيف المدخلات: كل حاجة غلط بتترجع لقيمة صالحة، ومفيش فيلم فاضي بالغلط ----------

    public static double SafeDpi(double dpi)
        => double.IsNaN(dpi) || double.IsInfinity(dpi) || dpi <= 0 ? 720 : Math.Clamp(dpi, 36, 4800);

    public static int SafeLpi(int lpi) => lpi <= 0 ? MinLpi : Math.Clamp(lpi, 1, 400);

    public static double SafeAngle(double angle)
    {
        if (double.IsNaN(angle) || double.IsInfinity(angle)) return 45;
        var a = angle % 90;
        return a < 0 ? a + 90 : a;
    }

    public static double SafeGain(double gain) => double.IsNaN(gain) || double.IsInfinity(gain) ? 20 : Math.Clamp(gain, 0, 60);

    public static (byte Min, byte Max) SafeDotRange(byte minDotPercent, byte maxDotPercent)
        => minDotPercent > maxDotPercent ? (maxDotPercent, minDotPercent) : (minDotPercent, maxDotPercent);

    public static double SafeRatio(double ratio) => double.IsNaN(ratio) || double.IsInfinity(ratio) ? 1.35 : Math.Clamp(ratio, 1.0, 2.5);

    /// <summary>أشكال النقط المعروفة. أي اسم تاني بيرجع دايرة.</summary>
    public static string NormalizeShape(string? shape)
    {
        var s = (shape ?? "").Trim().ToLowerInvariant();
        return s switch
        {
            "oval" or "ellipse" or "elliptical" => "oval",
            "square" or "box" => "square",
            "diamond" or "rhombus" => "diamond",
            "line" or "linescreen" or "bar" => "line",
            _ => "round",
        };
    }

    /// <summary>التردد اللي الفيلم بيطلع بيه فعلاً — لو الدقة قليلة، الخلية بتتقص على ١٫٥ بكسل.</summary>
    public static double EffectiveLpi(double dpi, int lpi)
    {
        var d = SafeDpi(dpi);
        var l = SafeLpi(lpi);
        return d / Math.Max(MinCellPx, d / l);
    }

    /// <summary>
    /// تحذيرات الإعدادات قبل الرسم — بتتكتب في ملاحظات الشغل بدل ما الفيلم يطلع غلط في السكوت.
    /// </summary>
    public static IReadOnlyList<string> Validate(double dpi, int lpi, double angleDegrees, double dotGainPercent,
        byte minDotPercent, byte maxDotPercent, string? dotShape, double ovalRatio)
    {
        var warnings = new List<string>();
        if (double.IsNaN(dpi) || double.IsInfinity(dpi) || dpi <= 0)
            warnings.Add($"دقة الفيلم {dpi} غير صالحة — اتحسبت 720.");
        else if (dpi < 36 || dpi > 4800)
            warnings.Add($"دقة الفيلم {dpi} خارج المدى — اتحسبت {SafeDpi(dpi):0}.");

        if (lpi < MinLpi || lpi > MaxLpi)
            warnings.Add($"عدد الخطوط {lpi} خارج مدى الورشة ({MinLpi}–{MaxLpi}) — الفيلم بيطلع على {EffectiveLpi(dpi, lpi):0} خط.");
        else if (Math.Abs(EffectiveLpi(dpi, lpi) - lpi) > 0.5)
            warnings.Add($"الدقة {dpi:0} مش كفاية لـ{lpi} خط — الفيلم بيطلع على {EffectiveLpi(dpi, lpi):0} خط.");

        if (double.IsNaN(angleDegrees) || double.IsInfinity(angleDegrees))
            warnings.Add("زاوية الشبكة غير صالحة — اتحسبت 45°.");

        if (double.IsNaN(dotGainPercent) || double.IsInfinity(dotGainPercent))
            warnings.Add("تضخيم النقطة غير صالح — اتحسب 20٪.");

        if (minDotPercent > maxDotPercent)
            warnings.Add($"أقل نقطة ({minDotPercent}٪) أكبر من أعلاها ({maxDotPercent}٪) — اتبدلوا.");

        var raw = (dotShape ?? "").Trim().ToLowerInvariant();
        var known = raw is "round" or "oval" or "ellipse" or "elliptical" or "square" or "box"
            or "diamond" or "rhombus" or "line" or "linescreen" or "bar";
        if (raw.Length > 0 && !known)
            warnings.Add($"شكل النقطة «{dotShape}» مش معروف — اترسم دايرة.");
        if (double.IsNaN(ovalRatio) || double.IsInfinity(ovalRatio) || ovalRatio < 1 || ovalRatio > 2.5)
            warnings.Add($"نسبة النقطة البيضاوية {ovalRatio} خارج المدى — اتحسبت 1.35.");

        return warnings;
    }
}
