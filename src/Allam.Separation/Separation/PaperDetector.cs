using Allam.Separation.Core;

namespace Allam.Separation.Separation;

/// <summary>
/// أرضية التصميم (الورق/القماش اللي حوالين الرسمة). مش مضمون إنها أبيض ناصع — تصميم JPEG
/// خلفيته (240,240,240) بيفضل يطلع حبر ضعيف في كل القنوات، والمونوتون بالتحديد بيطلع
/// معكوس: أرضية مدهونة وتصميم فاتح. فبنقيس الأرضية من حدود الصورة نفسها.
/// </summary>
public static class PaperDetector
{
    public static Rgb Detect(PixelBuffer image)
    {
        var width = image.Width;
        var height = image.Height;
        var band = Math.Max(1, Math.Min(width, height) / 100);
        var counts = new Dictionary<int, int>();

        void Sample(int x, int y)
        {
            if (image.GetAlpha(x, y) < 8) return;
            var c = image.GetRgb(x, y);
            // تقريب لـ٨ مستويات عشان الضوضاء ماتفرّقش اللون الواحد
            var key = ((c.R & 0xF8) << 16) | ((c.G & 0xF8) << 8) | (c.B & 0xF8);
            counts[key] = counts.TryGetValue(key, out var n) ? n + 1 : 1;
        }

        for (var y = 0; y < band; y++)
            for (var x = 0; x < width; x++) { Sample(x, y); Sample(x, height - 1 - y); }
        for (var x = 0; x < band; x++)
            for (var y = 0; y < height; y++) { Sample(x, y); Sample(width - 1 - x, y); }

        if (counts.Count == 0) return Rgb.White;
        var best = counts.OrderByDescending(kv => kv.Value).First().Key;
        return new Rgb((byte)((best >> 16) & 0xFF), (byte)((best >> 8) & 0xFF), (byte)(best & 0xFF));
    }

    /// <summary>
    /// بكسل أرضية ولا حبر؟ القريب جدًا من لون الورق أرضية، والقريب منه بشرط ما يكون
    /// ملون: الأبيض المايل للرمادي (ضوضاء JPEG) أرضية، والسماوي الفاتح حبر — الاتنين
    /// فرقهم عن الأبيض واحد تقريبًا، والصبغة هي اللي بتفرّق.
    /// </summary>
    private static bool IsPaper(Rgb c, Rgb paper, double tolerance)
    {
        var distance = Rgb.Distance(c, paper);
        if (distance <= 12) return true;
        if (distance > tolerance) return false;
        var (_, a1, b1) = Rgb.ToLab(c);
        var (_, a2, b2) = Rgb.ToLab(paper);
        var chroma = Math.Sqrt(a1 * a1 + b1 * b1) - Math.Sqrt(a2 * a2 + b2 * b2);
        return Math.Abs(chroma) <= 4;
    }

    /// <summary>
    /// نسخة من الصورة والأرضية المتصلة بالحدود شفافة — كل المفصولات بتتخطى الشفاف أصلًا.
    /// الأرضية بتتمسح بالانتشار من حدود الصورة، مش بمسح كل بكسل قريب من لون الورق:
    /// المسح الشامل كان بياكل الألوان الفاتحة جوه التصميم (سماوي فاتح على ورق أبيض
    /// كان بيختفي من الفصل، والتصميم يطلع أقل لون).
    /// </summary>
    /// <summary>
    /// بيشيل لون الورق من الحواف. <paramref name="inPlace"/> = يشتغل على نفس الصورة:
    /// النسخة الكاملة بتخلي الصورة ونسختها حيّين مع بعض (٢٧٠ ميجا × ٢ على ٢٨٠ مم)
    /// في أحرج نقطة في الفصل. المنادي اللي بيرمي الأصل يقدر يطلبها.
    /// </summary>
    public static PixelBuffer ClearPaper(PixelBuffer image, Rgb paper, double tolerance, out long cleared,
        bool inPlace = false)
    {
        var copy = inPlace
            ? image
            : new PixelBuffer(image.Width, image.Height, image.Dpi, (byte[])image.Data.Clone());
        cleared = 0;
        var width = copy.Width;
        var height = copy.Height;
        if (width == 0 || height == 0) return copy;
        var visited = new bool[(long)width * height];
        var stack = new Stack<int>();

        void Push(int x, int y)
        {
            var index = y * width + x;
            if (visited[index]) return;
            visited[index] = true;
            if (copy.GetAlpha(x, y) >= 8 && !IsPaper(copy.GetRgb(x, y), paper, tolerance)) return;
            stack.Push(index);
        }

        for (var x = 0; x < width; x++) { Push(x, 0); Push(x, height - 1); }
        for (var y = 0; y < height; y++) { Push(0, y); Push(width - 1, y); }

        while (stack.Count > 0)
        {
            var index = stack.Pop();
            var x = index % width;
            var y = index / width;
            if (copy.Data[index * 4 + 3] >= 8)
            {
                copy.Data[index * 4 + 3] = 0;
                cleared++;
            }
            if (x > 0) Push(x - 1, y);
            if (x < width - 1) Push(x + 1, y);
            if (y > 0) Push(x, y - 1);
            if (y < height - 1) Push(x, y + 1);
        }

        return copy;
    }
}
