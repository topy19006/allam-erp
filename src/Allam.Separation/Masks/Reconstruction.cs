using System.Collections.Generic;
using Allam.Separation.Core;

namespace Allam.Separation.Masks;

/// <summary>
/// إعادة بناء شكلية (morphological reconstruction): عمليات مقفولة على الشكل الأصلي،
/// فبتقفل الفتحات وتلحم الفراغات **من غير** ما تدوّر الزوايا أو تغيّر الحد الخارجي —
/// عكس الـclosing العادي اللي بياكل الأركان وبيقصّ الحروف.
/// </summary>
public static class Reconstruction
{
    /// <summary>
    /// يسدّ أي فتحة (خلفية محبوسة جوّه الحبر) مهما كان شكلها — بنشر من حدود الصورة على
    /// الخلفية، وأي خلفية ما اتوصلتش بالحدود تبقى فتحة جوّه الشكل وبتتسد.
    /// </summary>
    public static Mask FillHoles(Mask mask)
    {
        ArgumentNullException.ThrowIfNull(mask);
        int w = mask.Width, h = mask.Height;
        var background = new bool[w * h];
        var reached = new bool[w * h];
        var queue = new Queue<int>();

        for (int x = 0; x < w; x++)
        {
            Seed(x);
            Seed((h - 1) * w + x);
        }
        for (int y = 0; y < h; y++)
        {
            Seed(y * w);
            Seed(y * w + w - 1);
        }

        void Seed(int p)
        {
            if (mask.Data[p] != 0 || reached[p]) return;
            reached[p] = true;
            queue.Enqueue(p);
        }

        while (queue.Count > 0)
        {
            int p = queue.Dequeue();
            int x = p % w, y = p / w;
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0) continue;
                    int nx = x + dx, ny = y + dy;
                    if ((uint)nx >= (uint)w || (uint)ny >= (uint)h) continue;
                    int q = ny * w + nx;
                    if (reached[q] || mask.Data[q] != 0) continue;
                    reached[q] = true;
                    queue.Enqueue(q);
                }
        }

        var result = new Mask(w, h);
        for (int i = 0; i < result.Data.Length; i++)
            result.Data[i] = mask.Data[i] != 0 || !reached[i] ? (byte)255 : (byte)0;
        return result;
    }

    /// <summary>
    /// closing بالـreconstruction: بيمدّد الشكل بنصف القطر وبعدين يرجّعه بالأصل جوه الحد
    /// الممدود — الفتحات اللي أقل من ٢×نصف القطر بتتقفل، والحد الخارجي ما بيتغيّرش.
    /// </summary>
    public static Mask CloseByReconstruction(Mask mask, double radiusPx)
    {
        ArgumentNullException.ThrowIfNull(mask);
        if (radiusPx <= 0) return mask.Clone();
        var marker = Morphology.Dilate(mask, radiusPx);
        return ReconstructByErosion(marker, mask);
    }

    /// <summary>closing بالـreconstruction على مساحة مفتوحة (نفس الفكرة بمقياس مساحة).</summary>
    public static Mask ReconstructByErosion(Mask marker, Mask constraint)
    {
        ArgumentNullException.ThrowIfNull(marker);
        ArgumentNullException.ThrowIfNull(constraint);
        int w = marker.Width, h = marker.Height;
        if (constraint.Width != w || constraint.Height != h) throw new ArgumentException("mask size mismatch");

        var result = new Mask(w, h);
        var stack = new Stack<int>();
        for (int i = 0; i < result.Data.Length; i++)
        {
            if (constraint.Data[i] == 0) continue;
            result.Data[i] = 255;
            stack.Push(i);
        }

        // بنعيد الانتشار جوه الحد الممدود: أي بكسل في الحد ليه جار في النتيجة بيتضاف.
        while (stack.Count > 0)
        {
            int p = stack.Pop();
            int x = p % w, y = p / w;
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0) continue;
                    int nx = x + dx, ny = y + dy;
                    if ((uint)nx >= (uint)w || (uint)ny >= (uint)h) continue;
                    int q = ny * w + nx;
                    if (result.Data[q] != 0 || marker.Data[q] == 0) continue;
                    result.Data[q] = 255;
                    stack.Push(q);
                }
        }
        return result;
    }

    /// <summary>
    /// حد أدنى لعرض الخط: الخطوط الأرفع من العرض المطلوب بتتخن لحد ما توصل له،
    /// والخطوط التخينة ما بتتغيّرش. العرض بالمليمتر.
    /// </summary>
    public static Mask EnforceMinimumStroke(Mask mask, double minStrokeMm, double dpi)
    {
        ArgumentNullException.ThrowIfNull(mask);
        if (minStrokeMm <= 0 || dpi <= 0) return mask.Clone();

        double radiusPx = minStrokeMm * dpi / 25.4 / 2.0;
        if (radiusPx <= 0) return mask.Clone();

        var dist = DistanceTransform.DistanceToBackground(mask);
        var thin = new Mask(mask.Width, mask.Height);
        for (int i = 0; i < dist.Length; i++)
            if (mask.Data[i] != 0 && dist[i] <= radiusPx) thin.Data[i] = 255;
        if (thin.IsEmpty) return mask.Clone();

        var grown = Morphology.Dilate(thin, radiusPx);
        var result = mask.Clone();
        for (int i = 0; i < result.Data.Length; i++)
            if (grown.Data[i] != 0) result.Data[i] = 255;
        return result;
    }
}
