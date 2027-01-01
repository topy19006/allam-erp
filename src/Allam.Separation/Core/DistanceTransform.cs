namespace Allam.Separation.Core;

/// <summary>
/// مسافة كل بكسل حبر عن أقرب بكسل بره الحبر (chamfer ١ و١٫٤١٤) — خطوتين على المصفوفة، O(n).
/// الشوك والحد الأدنى لعرض الخط كلهم مبنيين عليها.
///
/// <para>
/// الذاكرة: النسخة الكاملة بتعمل <c>double[]</c> بحجم الصورة (٥٤٠ ميجا على ٦٧ مليون بكسل)،
/// وده أكبر حجز مفرد في مسار الفصل. عشان كده فيه نسخة شرائحية بتحسب نفس الأرقام على شريحة
/// صفوف، والذاكرة بتبقى عرض × ارتفاع الشريحة.
/// </para>
/// </summary>
public static class DistanceTransform
{
    private const double Far = 1e9;
    private const double Diagonal = 1.4142135623730951;

    public static double[] DistanceToBackground(Mask mask)
    {
        ArgumentNullException.ThrowIfNull(mask);
        var width = mask.Width;
        var height = mask.Height;
        var n = width * height;
        var distance = new double[n];
        for (var i = 0; i < n; i++) distance[i] = mask.Data[i] == 0 ? 0 : Far;

        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var i = y * width + x;
            if (distance[i] == 0) continue;
            var best = distance[i];
            if (x > 0) best = Math.Min(best, distance[i - 1] + 1);
            if (y > 0) best = Math.Min(best, distance[i - width] + 1);
            if (x > 0 && y > 0) best = Math.Min(best, distance[i - width - 1] + Diagonal);
            if (x < width - 1 && y > 0) best = Math.Min(best, distance[i - width + 1] + Diagonal);
            distance[i] = best;
        }

        for (var y = height - 1; y >= 0; y--)
        for (var x = width - 1; x >= 0; x--)
        {
            var i = y * width + x;
            if (distance[i] == 0) continue;
            var best = distance[i];
            if (x < width - 1) best = Math.Min(best, distance[i + 1] + 1);
            if (y < height - 1) best = Math.Min(best, distance[i + width] + 1);
            if (x < width - 1 && y < height - 1) best = Math.Min(best, distance[i + width + 1] + Diagonal);
            if (x > 0 && y < height - 1) best = Math.Min(best, distance[i + width - 1] + Diagonal);
            distance[i] = best;
        }

        return distance;
    }

    /// <summary>
    /// نفس حساب الشامفر على صفوف [top, bottom) بس. الصفوف اللي بره الشريحة مش بتدخل، فالقيم
    /// عند حواف الشريحة بتبقى أكبر من الحقيقة أو مساوية — عشان كده اللي بيستخدمها بيكمّل
    /// هامش <c>ceil(radius)+2</c> صف فوق وتحت الشريحة اللي هو محتاجها.
    ///
    /// <para>
    /// الأرقام جوه الشريحة (بعد الهامش) **مطابقة** للنسخة الكاملة: أي بكسل مسافته أقل من
    /// أو تساوي نصف قطر الشوك بيلاقي مصدره في حدود نصف القطر صفوف، يعني جوه الشريحة.
    /// وأي بكسل مصدره بره الشريحة مسافته الحقيقية أكبر من الهامش أصلًا — فالحكم
    /// «أكبر من نصف القطر» مايتغيّرش.
    /// </para>
    /// </summary>
    public static float[] DistanceToBackground(Mask mask, int top, int bottom, float[]? buffer = null)
    {
        ArgumentNullException.ThrowIfNull(mask);
        var width = mask.Width;
        var from = Math.Max(0, top);
        var to = Math.Min(mask.Height, bottom);
        var rows = to - from;
        if (rows <= 0) return Array.Empty<float>();

        // بافر واحد بيتعاد استخدامه عبر الشرائح والعمليات: من غيره كل نداء بيحجز
        // شريحة جديدة (~١٤ ميجا على ٢٤٠مم) والـLOH مابيلحقش يجمعها.
        var needed = rows * width;
        var distance = buffer is not null && buffer.Length >= needed ? buffer : new float[needed];
        var data = mask.Data;
        for (var y = 0; y < rows; y++)
        {
            var src = (from + y) * width;
            var dst = y * width;
            for (var x = 0; x < width; x++)
                distance[dst + x] = data[src + x] == 0 ? 0 : (float)Far;
        }

        for (var y = 0; y < rows; y++)
        for (var x = 0; x < width; x++)
        {
            var i = y * width + x;
            if (distance[i] == 0) continue;
            var best = distance[i];
            if (x > 0) best = Math.Min(best, distance[i - 1] + 1);
            if (y > 0) best = Math.Min(best, distance[i - width] + 1);
            if (x > 0 && y > 0) best = Math.Min(best, distance[i - width - 1] + DiagonalF);
            if (x < width - 1 && y > 0) best = Math.Min(best, distance[i - width + 1] + DiagonalF);
            distance[i] = best;
        }

        for (var y = rows - 1; y >= 0; y--)
        for (var x = width - 1; x >= 0; x--)
        {
            var i = y * width + x;
            if (distance[i] == 0) continue;
            var best = distance[i];
            if (x < width - 1) best = Math.Min(best, distance[i + 1] + 1);
            if (y < rows - 1) best = Math.Min(best, distance[i + width] + 1);
            if (x < width - 1 && y < rows - 1) best = Math.Min(best, distance[i + width + 1] + DiagonalF);
            if (x > 0 && y < rows - 1) best = Math.Min(best, distance[i + width - 1] + DiagonalF);
            distance[i] = best;
        }

        return distance;
    }

    private const float DiagonalF = 1.4142135623730951f;
}
