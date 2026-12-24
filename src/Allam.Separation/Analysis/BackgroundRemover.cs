using Allam.Separation.Colors;
using Allam.Separation.Core;

namespace Allam.Separation.Analysis;

/// <summary>
/// خلفية التصميم = القميص، مش شبلونة. التصميم بييجي من المصمم على خلفية غامقة أو بيضا، ولو الخلفية
/// دخلت عدّ الألوان بتطلع فيلم أسود أو أبيض بيغطي نص التصميم (SILENCED طلّع أسود ٧٦٪، وSTAY FOCUSED
/// طلّع أبيض ٤٤٪ — والاتنين خلفية مش رسم).
///
/// الكشف: لون واحد بيغطي ٨٠٪ من محيط الصورة أو أكتر، ومساحته المتصلة بالمحيط أكبر من ٤٠٪ من الصورة.
/// الإزالة بتعبئة من المحيط (flood fill) مش بمطابقة اللون في الصورة كلها — عشان خطوط الرسم اللي
/// بنفس لون الخلفية جوه التصميم تفضل مكانها.
/// </summary>
public static class BackgroundRemover
{
    /// <summary>اللون لازم يغطي النسبة دي من محيط الصورة عشان يتحسب خلفية.</summary>
    public const double BorderShareThreshold = 0.80;

    /// <summary>ومساحته المتصلة بالمحيط لازم تعدّي النسبة دي من الصورة كلها.</summary>
    public const double AreaShareThreshold = 0.40;

    /// <summary>لو الإزالة هتاكل الصورة كلها تقريبًا يبقى مفيش تصميم أصلاً — بنرفضها.</summary>
    public const double MaxRemovedShare = 0.95;

    /// <summary>أقصى فرق لكل قناة بين البكسل ولون الخلفية (بيغطي ضوضاء JPEG).</summary>
    public const int Tolerance = 28;

    public sealed record Outcome(PixelBuffer Image, bool Removed, Rgb Color, double BorderShare, double AreaShare)
    {
        public double RemovedSharePercent => AreaShare * 100.0;
    }

    public static Outcome Remove(PixelBuffer image, double borderShareThreshold = BorderShareThreshold,
        double areaShareThreshold = AreaShareThreshold, int tolerance = Tolerance)
    {
        ArgumentNullException.ThrowIfNull(image);

        var width = image.Width;
        var height = image.Height;
        var total = (long)width * height;
        if (total == 0 || total > int.MaxValue) return new Outcome(image, false, Rgb.White, 0, 0);

        // ١) اللون الغالب على المحيط (الصفين العلوي والسفلي والعمودين).
        var border = new List<Rgb>(2 * (width + height));
        for (var x = 0; x < width; x++)
        {
            border.Add(image.GetRgb(x, 0));
            border.Add(image.GetRgb(x, height - 1));
        }

        for (var y = 0; y < height; y++)
        {
            border.Add(image.GetRgb(0, y));
            border.Add(image.GetRgb(width - 1, y));
        }

        var background = DominantColor(border);
        if (background is null) return new Outcome(image, false, Rgb.White, 0, 0);

        var color = background.Value;
        var matches = border.Count(c => Near(c, color, tolerance));
        var borderShare = (double)matches / border.Count;
        if (borderShare < borderShareThreshold) return new Outcome(image, false, color, borderShare, 0);

        // ٢) تعبئة من المحيط: المنطقة المتصلة بالحرف بس.
        var inside = new bool[total];
        var stack = new Stack<int>();

        void Seed(int x, int y)
        {
            var index = (int)((long)y * width + x);
            if (inside[index]) return;
            if (image.GetAlpha(x, y) <= 8) return;
            if (!Near(image.GetRgb(x, y), color, tolerance)) return;
            inside[index] = true;
            stack.Push(index);
        }

        for (var x = 0; x < width; x++)
        {
            Seed(x, 0);
            Seed(x, height - 1);
        }

        for (var y = 0; y < height; y++)
        {
            Seed(0, y);
            Seed(width - 1, y);
        }

        long removed = 0;
        while (stack.Count > 0)
        {
            var index = stack.Pop();
            removed++;
            var x = index % width;
            var y = index / width;
            if (x > 0) Seed(x - 1, y);
            if (x + 1 < width) Seed(x + 1, y);
            if (y > 0) Seed(x, y - 1);
            if (y + 1 < height) Seed(x, y + 1);
        }

        var areaShare = (double)removed / total;
        if (areaShare <= areaShareThreshold || areaShare > MaxRemovedShare)
            return new Outcome(image, false, color, borderShare, areaShare);

        // ٣) الخلفية بتتشال بالشفافية: عدّ الألوان والماسكات بيعتبروا البكسل الشفاف «مش موجود».
        var copy = image.Clone();
        for (long i = 0; i < total; i++)
            if (inside[i]) copy.Data[i * 4 + 3] = 0;

        return new Outcome(copy, true, color, borderShare, areaShare);
    }

    private static Rgb? DominantColor(List<Rgb> colors)
    {
        if (colors.Count == 0) return null;

        // تجميع خشن (١٦ مستوى لكل قناة) عشان فروق JPEG البسيطة تتحسب لون واحد.
        var bins = new Dictionary<int, (int Count, long R, long G, long B)>();
        foreach (var color in colors)
        {
            var key = (color.R >> 4) << 8 | (color.G >> 4) << 4 | (color.B >> 4);
            bins.TryGetValue(key, out var bin);
            bins[key] = (bin.Count + 1, bin.R + color.R, bin.G + color.G, bin.B + color.B);
        }

        var best = bins.Values.OrderByDescending(b => b.Count).First();
        return new Rgb((byte)(best.R / best.Count), (byte)(best.G / best.Count), (byte)(best.B / best.Count));
    }

    private static bool Near(Rgb a, Rgb b, int tolerance) =>
        Math.Abs(a.R - b.R) <= tolerance && Math.Abs(a.G - b.G) <= tolerance && Math.Abs(a.B - b.B) <= tolerance;
}
