using Allam.Separation.Core;
using Xunit;

namespace Allam.Separation.Tests;

/// <summary>
/// العمليات الشكلية بقت على شرائح صفوف (ذاكرة عرض × شريحة بدل عرض × ارتفاع).
/// الاختبار هنا بيقارنها بالنسخة الكاملة على نفس المدخلات: **لازم يطلع نفس البايتات**،
/// وإلا الشوك والترابينج وأفلام محمد تتغيّر.
/// </summary>
public sealed class MorphologyBandTests
{
    private static Mask Random(int width, int height, int seed, double inkShare)
    {
        var random = new Random(seed);
        var mask = new Mask(width, height);
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
            if (random.NextDouble() < inkShare) mask.Data[y * width + x] = 255;
        return mask;
    }

    private static Mask Shapes(int width, int height)
    {
        var mask = new Mask(width, height);
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var dx = x - width / 2.0;
            var dy = y - height / 2.0;
            var circle = dx * dx + dy * dy < (height / 3.0) * (height / 3.0);
            var bar = y > height * 0.75 && x > width * 0.1 && x < width * 0.9;
            var thin = Math.Abs(y - height * 0.15) < 2;
            if (circle || bar || thin) mask.Data[y * width + x] = 255;
        }
        return mask;
    }

    private static Mask ReferenceErode(Mask mask, double radius)
    {
        var distance = DistanceTransform.DistanceToBackground(mask);
        var result = new Mask(mask.Width, mask.Height);
        for (var i = 0; i < distance.Length; i++)
            if (distance[i] > radius) result.Data[i] = 255;
        return result;
    }

    private static Mask ReferenceDilate(Mask mask, double radius)
    {
        var inverted = new Mask(mask.Width, mask.Height);
        for (var i = 0; i < inverted.Data.Length; i++) inverted.Data[i] = mask.Data[i] == 0 ? (byte)255 : (byte)0;
        var distance = DistanceTransform.DistanceToBackground(inverted);
        var result = new Mask(mask.Width, mask.Height);
        for (var i = 0; i < distance.Length; i++)
            if (mask.Data[i] != 0 || distance[i] <= radius) result.Data[i] = 255;
        return result;
    }

    private static void Same(Mask expected, Mask actual, string what)
    {
        Assert.Equal(expected.Width, actual.Width);
        Assert.Equal(expected.Height, actual.Height);
        var different = 0;
        var firstX = -1;
        var firstY = -1;
        for (var i = 0; i < expected.Data.Length; i++)
        {
            if (expected.Data[i] == actual.Data[i]) continue;
            if (firstX < 0)
            {
                firstX = i % expected.Width;
                firstY = i / expected.Width;
            }

            different++;
        }

        Assert.True(different == 0,
            $"{what}: {different} بكسل مختلف (أول واحد عند {firstX},{firstY})");
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(2.0)]
    [InlineData(8.5)]
    [InlineData(14.0)]
    public void التوسيع_والتقليص_بالشرايح_بيطلعوا_نفس_النسخة_الكاملة(double radius)
    {
        // ١١٠٠ صف = بيقطع أكتر من شريحة (٥١٢)، فهامش الصفوف بيتختبر فعلًا.
        var shapes = Shapes(320, 1100);
        Same(ReferenceErode(shapes, radius), Morphology.Erode(shapes, radius), $"تقليص {radius} — أشكال");
        Same(ReferenceDilate(shapes, radius), Morphology.Dilate(shapes, radius), $"توسيع {radius} — أشكال");

        var noise = Random(180, 1100, seed: 7, inkShare: 0.35);
        Same(ReferenceErode(noise, radius), Morphology.Erode(noise, radius), $"تقليص {radius} — عشوائي");
        Same(ReferenceDilate(noise, radius), Morphology.Dilate(noise, radius), $"توسيع {radius} — عشوائي");
    }

    [Fact]
    public void الشكل_الفاضي_والكامل_بيطلعوا_صح()
    {
        var empty = new Mask(64, 600);
        Assert.All(Morphology.Erode(empty, 3).Data, v => Assert.Equal(0, v));
        Assert.All(Morphology.Dilate(empty, 3).Data, v => Assert.Equal(0, v));

        var full = new Mask(64, 600);
        Array.Fill(full.Data, (byte)255);
        Assert.All(Morphology.Dilate(full, 3).Data, v => Assert.Equal(255, v));
        // قناع كامل مالوش «خلفية» جوه الصورة، فالمسافة بعيدة في كل بكسل والتقليص مايشيلش حاجة
        // — نفس سلوك النسخة الكاملة بالحرف (الحدود مش خلفية).
        Assert.All(Morphology.Erode(full, 3).Data, v => Assert.Equal(255, v));
    }
}
