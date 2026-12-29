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
        // الحد الممدود هو السقف، والشكل الأصلي هو البذرة: أي فراغ جوه الشكل بيتقفل،
        // والحد الخارجي ما بيتعدّاش الشكل الممدود.
        var marker = Morphology.Dilate(mask, radiusPx);
        return ReconstructByErosion(bound: marker, seed: mask);
    }

    /// <summary>
    /// إعادة بناء (dilation by reconstruction): بتبدأ من <paramref name="seed"/> وتنتشر
    /// جوه حدود <paramref name="bound"/> بس. الحدود بتحدد أقصى شكل ممكن، والبذرة بتحدد
    /// الأجزاء اللي بترجع — من غير البذرة مفيش انتشار.
    /// </summary>
    public static Mask ReconstructByErosion(Mask bound, Mask seed)
    {
        ArgumentNullException.ThrowIfNull(bound);
        ArgumentNullException.ThrowIfNull(seed);
        int w = bound.Width, h = bound.Height;
        if (seed.Width != w || seed.Height != h) throw new ArgumentException("mask size mismatch");

        var result = new Mask(w, h);
        var stack = new Stack<int>();
        for (int i = 0; i < result.Data.Length; i++)
        {
            if (seed.Data[i] == 0 || bound.Data[i] == 0) continue;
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
                    if (result.Data[q] != 0 || bound.Data[q] == 0) continue;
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

        // العرض بيتقرّب لفوق لنص بكسل: التقريب لتحت كان بيخلّي طلب ٠٫٣ مم يطلع ٠٫٢٥٤ مم
        // (٣ بكسل على ٣٠٠ دي بي آي) — أقل من المطلوب. التقريب لفوق بيضمن ≥ المطلوب.
        double targetPx = minStrokeMm * dpi / 25.4;
        // سماكة الخط بعد التخين = ١ + ٢×نصف القطر (أعداد فردية بس على المحور)، فبناخد
        // أصغر نصف قطر بيضمن ≥ المطلوب: التقريب لتحت كان بيخلّي طلب ٠٫٣ مم يطلع ٠٫٢٥٤ مم.
        double radiusPx = Math.Max(1, Math.Ceiling((targetPx - 1) / 2.0));
        if (radiusPx <= 0) return mask.Clone();

        // الأجزاء التخينة بتتفصل عن الرفيعة بـopening بالـreconstruction: الشكل التخين
        // بيرجع بكسلاته زي ما هي (مفيش ريم بيتقص)، والخط الرفيع بيختفي من الـmarker.
        // قبل كده كان كل بكسل قريب من الحافة بيتحسب "رفيع" فحدود البلوك التخين كانت بتتخن.
        var marker = Morphology.Erode(mask, radiusPx);
        var thick = marker.IsEmpty ? new Mask(mask.Width, mask.Height) : ReconstructByErosion(mask, marker);

        var thin = new Mask(mask.Width, mask.Height);
        for (int i = 0; i < thin.Data.Length; i++)
            if (mask.Data[i] != 0 && thick.Data[i] == 0) thin.Data[i] = 255;
        if (thin.IsEmpty) return mask.Clone();

        var grown = Morphology.Dilate(thin, radiusPx);
        var result = mask.Clone();
        for (int i = 0; i < result.Data.Length; i++)
            if (grown.Data[i] != 0) result.Data[i] = 255;
        return result;
    }
}
