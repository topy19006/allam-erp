namespace Allam.Separation.Core;

/// <summary>
/// عمليات شكلية بعنصر بنية دايرة (مسافة إقليدية)، مش مربع: المربع بياكل القطر ١٫٤١ ضعف
/// الحافة، فالشوك والتخين على الخطوط المايلة بيطلعوا أكبر من المطلوب.
///
/// <para>
/// بتشتغل على شرائح صفوف: الذاكرة عرض × ارتفاع الشريحة بدل عرض × ارتفاع الصورة.
/// على تصميم ٢٨٠ مم @ ٧٢٠ (٦٧٫٥ مليون بكسل) ده بيفرق ~٥١٥ ميجا في العملية الواحدة.
/// </para>
/// </summary>
public static class Morphology
{
    /// <summary>ارتفاع الشريحة بالصف. ٥١٢ صف × عرض ٨ آلاف = ٤ ميجا للبافر الواحد.</summary>
    public const int BandRows = 512;

    /// <summary>توسيع لبره بنصف قطر بالبكسل.</summary>
    public static Mask Dilate(Mask mask, double radiusPx)
    {
        ArgumentNullException.ThrowIfNull(mask);
        if (radiusPx <= 0) return mask.Clone();

        var width = mask.Width;
        var height = mask.Height;
        var inverted = new Mask(width, height);
        for (var i = 0; i < inverted.Data.Length; i++) inverted.Data[i] = mask.Data[i] == 0 ? (byte)255 : (byte)0;

        var result = new Mask(width, height);
        var pad = Padding(radiusPx);
        var buffer = new float[(Math.Min(BandRows, height) + 2 * pad) * width];
        for (var y0 = 0; y0 < height; y0 += BandRows)
        {
            var y1 = Math.Min(height, y0 + BandRows);
            var top = Math.Max(0, y0 - pad);
            var distance = DistanceTransform.DistanceToBackground(inverted, top, y1 + pad, buffer);
            for (var y = y0; y < y1; y++)
            {
                var src = (y - top) * width;
                var dst = y * width;
                for (var x = 0; x < width; x++)
                    if (mask.Data[dst + x] != 0 || distance[src + x] <= radiusPx) result.Data[dst + x] = 255;
            }
        }

        return result;
    }

    /// <summary>تقليص لجوه بنصف قطر بالبكسل (نفس الشوك).</summary>
    public static Mask Erode(Mask mask, double radiusPx)
    {
        ArgumentNullException.ThrowIfNull(mask);
        if (radiusPx <= 0) return mask.Clone();

        var width = mask.Width;
        var height = mask.Height;
        var result = new Mask(width, height);
        var pad = Padding(radiusPx);
        var buffer = new float[(Math.Min(BandRows, height) + 2 * pad) * width];
        for (var y0 = 0; y0 < height; y0 += BandRows)
        {
            var y1 = Math.Min(height, y0 + BandRows);
            var top = Math.Max(0, y0 - pad);
            var distance = DistanceTransform.DistanceToBackground(mask, top, y1 + pad, buffer);
            for (var y = y0; y < y1; y++)
            {
                var src = (y - top) * width;
                var dst = y * width;
                for (var x = 0; x < width; x++)
                    if (distance[src + x] > radiusPx) result.Data[dst + x] = 255;
            }
        }

        return result;
    }

    /// <summary>closing عادي: توسيع بعدد صحيح من البكسلات بعدين تقليص بنفس العدد.</summary>
    public static Mask Close(Mask mask, int radiusPx)
    {
        ArgumentNullException.ThrowIfNull(mask);
        if (radiusPx <= 0) return mask.Clone();
        return Erode(Dilate(mask, radiusPx), radiusPx);
    }

    /// <summary>هامش الصفوف اللي لازم يتقرا فوق وتحت الشريحة عشان حكم المسافة يفضل صح.</summary>
    private static int Padding(double radiusPx) => (int)Math.Ceiling(radiusPx) + 2;
}
