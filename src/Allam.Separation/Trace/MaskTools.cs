using Allam.Separation.Core;
using Allam.Separation.Masks;

namespace Allam.Separation.Trace;

/// <summary>
/// عمليات الشكل المستخدمة في التنضيف. الفرق عن <see cref="Morphology"/> المباشر إن
/// التمديد بيتعمل على صورة مبطّنة بحافة مليانة، فما بتطلعش حلقة وهمية على حدود الصورة.
/// </summary>
internal static class MaskTools
{
    public static Mask Dilate(Mask mask, double radiusPx)
    {
        if (radiusPx <= 0) return mask.Clone();
        var padded = Pad(mask, radiusPx, 255);
        var dilated = Morphology.Dilate(padded, radiusPx);
        return Crop(dilated, radiusPx);
    }

    public static Mask Erode(Mask mask, double radiusPx)
    {
        if (radiusPx <= 0) return mask.Clone();
        var padded = Pad(mask, radiusPx, 0);
        var eroded = Morphology.Erode(padded, radiusPx);
        return Crop(eroded, radiusPx);
    }

    public static Mask Close(Mask mask, double radiusPx)
        => radiusPx <= 0 ? mask.Clone() : Erode(Dilate(mask, radiusPx), radiusPx);

    /// <summary>يشيل المكوّنات الأصغر من مساحة معينة، وبيرجع عددها.</summary>
    public static int RemoveSmallComponents(Mask mask, double minAreaPx)
    {
        if (minAreaPx <= 0) return 0;
        var (labels, count) = ContourTracer.LabelComponents(mask, foreground: true, out _);
        if (count == 0) return 0;
        var areas = new long[count + 1];
        for (int i = 0; i < labels.Length; i++)
            if (labels[i] > 0) areas[labels[i]]++;

        int removed = 0;
        for (int label = 1; label <= count; label++)
        {
            if (areas[label] >= minAreaPx) continue;
            removed++;
            for (int i = 0; i < labels.Length; i++)
                if (labels[i] == label) mask.Data[i] = 0;
        }
        return removed;
    }

    private static int PadSize(double radiusPx) => Math.Max(1, (int)Math.Ceiling(radiusPx) + 2);

    private static Mask Pad(Mask mask, double radiusPx, byte border)
    {
        int pad = PadSize(radiusPx);
        var padded = new Mask(mask.Width + pad * 2, mask.Height + pad * 2);
        if (border != 0)
            for (int i = 0; i < padded.Data.Length; i++) padded.Data[i] = border;
        for (int y = 0; y < mask.Height; y++)
            Buffer.BlockCopy(mask.Data, y * mask.Width, padded.Data, (y + pad) * padded.Width + pad, mask.Width);
        return padded;
    }

    private static Mask Crop(Mask padded, double radiusPx)
    {
        int pad = PadSize(radiusPx);
        var result = new Mask(padded.Width - pad * 2, padded.Height - pad * 2);
        for (int y = 0; y < result.Height; y++)
            Buffer.BlockCopy(padded.Data, (y + pad) * padded.Width + pad, result.Data, y * result.Width, result.Width);
        return result;
    }
}
