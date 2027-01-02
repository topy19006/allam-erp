using Allam.Separation.Core;
using Allam.Separation.Films;
using Allam.Separation.Separation;
using Xunit;

namespace Allam.Separation.Tests;

/// <summary>
/// دمج اللوحتين (البند ١٣ و٦٠ في جرد Color Sep Pro).
///
/// العيب اللي الاختبارات دي بتقفله: الدمج القديم كان بيعدّل قناع اللوحة الأولى في مكانه،
/// فـ«تراجع» كان بيرجّع البلاطة والشارة بس، والقناع بيفضل مدموج. وكان الفيلم على القرص
/// عمره ما بيتعاد رسمه، فالمطبعة بتاخد فيلم قبل الدمج وشارة بتقول إنه بعد الدمج.
/// </summary>
public sealed class LayerMergerTests
{
    private static SeparationChannel Channel(string name, string hex, byte[] data, int width, int height,
        bool isFlat = true)
        => new()
        {
            Name = name,
            InkColor = Rgb.FromHex(hex),
            Coverage = new Mask(width, height, data),
            IsFlat = isFlat,
            AngleDegrees = 45,
        };

    /// <summary>مستطيل حبر جوه قناع فاضي.</summary>
    private static byte[] Block(int width, int height, int x0, int y0, int x1, int y1, byte value = 255)
    {
        var data = new byte[width * height];
        for (var y = y0; y < y1; y++)
        for (var x = x0; x < x1; x++)
            data[y * width + x] = value;
        return data;
    }

    [Fact]
    public void Merge_TakesMaxCoverage_PerPixel()
    {
        const int w = 6, h = 2;
        var left = Channel("أحمر", "#C8102E", Block(w, h, 0, 0, 2, 2), w, h);
        var right = Channel("أزرق", "#0033A0", Block(w, h, 4, 0, 6, 2), w, h);

        var merged = LayerMerger.Merge(left, right);

        Assert.Equal(255, merged.Coverage[0, 0]);
        Assert.Equal(0, merged.Coverage[3, 0]);
        Assert.Equal(255, merged.Coverage[5, 1]);
        Assert.Equal(4, merged.Coverage.CountNonZero() / 2);
    }

    [Fact]
    public void Merge_KeepsHigherValue_WhereBothHaveInk()
    {
        const int w = 2, h = 1;
        var first = Channel("أحمر", "#C8102E", new byte[] { 80, 0 }, w, h);
        var second = Channel("أزرق", "#0033A0", new byte[] { 200, 30 }, w, h);

        var merged = LayerMerger.Merge(first, second);

        Assert.Equal(200, merged.Coverage[0, 0]);
        Assert.Equal(30, merged.Coverage[1, 0]);
    }

    /// <summary>ده قلب العيب: الأصل لازم يفضل زي ما هو عشان التراجع يرجّعه.</summary>
    [Fact]
    public void Merge_LeavesBothOriginalsUntouched()
    {
        const int w = 6, h = 2;
        var firstData = Block(w, h, 0, 0, 2, 2);
        var secondData = Block(w, h, 4, 0, 6, 2);
        var first = Channel("أحمر", "#C8102E", firstData, w, h);
        var second = Channel("أزرق", "#0033A0", secondData, w, h);
        var firstBefore = (byte[])first.Coverage.Data.Clone();
        var secondBefore = (byte[])second.Coverage.Data.Clone();

        _ = LayerMerger.Merge(first, second);

        Assert.Equal(firstBefore, first.Coverage.Data);
        Assert.Equal(secondBefore, second.Coverage.Data);
        Assert.Equal(4, first.Coverage.CountNonZero());
        Assert.Equal(4, second.Coverage.CountNonZero());
    }

    [Fact]
    public void Merge_KeepsNameAndInkOfFirst_AndBecomesTonalIfEitherIsTonal()
    {
        var first = Channel("أحمر", "#C8102E", Block(4, 4, 0, 0, 2, 4), 4, 4);
        var second = Channel("أزرق", "#0033A0", Block(4, 4, 2, 0, 4, 4, 128), 4, 4, isFlat: false);

        var merged = LayerMerger.Merge(first, second);

        Assert.Equal("أحمر", merged.Name);
        Assert.Equal("#C8102E", merged.InkColor.Hex);
        Assert.False(merged.IsFlat);
    }

    [Fact]
    public void Merge_ResizesSecondWhenSizesDiffer()
    {
        var first = Channel("أحمر", "#C8102E", Block(4, 4, 0, 0, 2, 4), 4, 4);
        var second = Channel("أزرق", "#0033A0", Block(8, 8, 4, 0, 8, 8), 8, 8);

        var merged = LayerMerger.Merge(first, second);

        Assert.Equal(4, merged.Coverage.Width);
        Assert.Equal(4, merged.Coverage.Height);
        // الربع اليمين من القناع الكبير لازم يبان في النص اليمين من الصغير.
        Assert.True(merged.Coverage[3, 1] > 0);
        Assert.True(merged.Coverage[3, 3] > 0);
        Assert.True(merged.Coverage[1, 3] > 0);
    }

    /// <summary>
    /// الفيلم المكتوب بعد الدمج لازم يشيل حبر اللوحتين — ده اللي بيتطبع في المطبعة.
    /// </summary>
    [Fact]
    public void Merge_ThenRender_WritesFilmWithBothInks()
    {
        const int w = 60, h = 40;
        var first = Channel("أحمر", "#C8102E", Block(w, h, 2, 2, 20, 38), w, h);
        var second = Channel("أزرق", "#0033A0", Block(w, h, 40, 2, 58, 38), w, h);

        var options = QuietFilmOptions();
        var before = Path.Combine(Path.GetTempPath(), $"merge-before-{Guid.NewGuid():N}.png");
        var after = Path.Combine(Path.GetTempPath(), $"merge-after-{Guid.NewGuid():N}.png");
        try
        {
            SeparationPipeline.RenderChannelToPng(first, options, before);
            var merged = LayerMerger.Merge(first, second);
            SeparationPipeline.RenderChannelToPng(merged, options, after);

            var beforeInk = DarkPixels(PngProbe.Read(before));
            var afterInk = DarkPixels(PngProbe.Read(after));

            // الفيلم بعد الدمج فيه حبر الاتنين، ومش أقل من التاني لوحده.
            Assert.True(afterInk >= beforeInk * 2 - 2,
                $"الفيلم المدموج {afterInk} بكسل واللوحة الأولى لوحدها {beforeInk} — الدمج مش واقع على القرص.");
        }
        finally
        {
            if (File.Exists(before)) File.Delete(before);
            if (File.Exists(after)) File.Delete(after);
        }
    }

    /// <summary>فيلم من غير علامات ولا اسم طبقة — عشان عدّ البكسلات يبقى حبر بس.</summary>
    private static SeparationOptions QuietFilmOptions()
    {
        var options = new SeparationOptions
        {
            Dpi = 72,
            PrintWidthMm = 30,
        };
        options.Film.Size = FilmSize.A4;
        options.Film.MirrorForExposure = false;
        options.Registration.Enabled = false;
        options.Registration.ShowLayerName = false;
        return options;
    }

    private static long DarkPixels(PngProbe probe)
    {
        long n = 0;
        foreach (var p in probe.Pixels)
            if (p < 128) n++;
        return n;
    }
}
