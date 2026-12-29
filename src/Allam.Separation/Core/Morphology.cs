namespace Allam.Separation.Core;

/// <summary>
/// عمليات شكلية بعنصر بنية دايرة (مسافة إقليدية)، مش مربع: المربع بياكل القطر ١٫٤١ ضعف
/// الحافة، فالشوك والتخين على الخطوط المايلة بيطلعوا أكبر من المطلوب.
/// </summary>
public static class Morphology
{
    /// <summary>توسيع لبره بنصف قطر بالبكسل.</summary>
    public static Mask Dilate(Mask mask, double radiusPx)
    {
        ArgumentNullException.ThrowIfNull(mask);
        if (radiusPx <= 0) return mask.Clone();
        var inverted = new Mask(mask.Width, mask.Height);
        for (var i = 0; i < inverted.Data.Length; i++) inverted.Data[i] = mask.Data[i] == 0 ? (byte)255 : (byte)0;
        var distance = DistanceTransform.DistanceToBackground(inverted);
        var result = new Mask(mask.Width, mask.Height);
        for (var i = 0; i < distance.Length; i++)
            if (mask.Data[i] != 0 || distance[i] <= radiusPx) result.Data[i] = 255;
        return result;
    }

    /// <summary>تقليص لجوه بنصف قطر بالبكسل (نفس الشوك).</summary>
    public static Mask Erode(Mask mask, double radiusPx)
    {
        ArgumentNullException.ThrowIfNull(mask);
        if (radiusPx <= 0) return mask.Clone();
        var distance = DistanceTransform.DistanceToBackground(mask);
        var result = new Mask(mask.Width, mask.Height);
        for (var i = 0; i < distance.Length; i++)
            if (distance[i] > radiusPx) result.Data[i] = 255;
        return result;
    }

    /// <summary>closing عادي: توسيع بعدد صحيح من البكسلات بعدين تقليص بنفس العدد.</summary>
    public static Mask Close(Mask mask, int radiusPx)
    {
        ArgumentNullException.ThrowIfNull(mask);
        if (radiusPx <= 0) return mask.Clone();
        return Erode(Dilate(mask, radiusPx), radiusPx);
    }
}
