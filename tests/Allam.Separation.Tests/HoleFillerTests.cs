using Allam.Separation.Core;
using Allam.Separation.Masks;
using Xunit;

namespace Allam.Separation.Tests;

/// <summary>
/// سد الفتحات الصغيرة: الفتحة المحبوسة جوه الحبر بتتسد لحد قطر معيّن، وبطن الحروف
/// (زي O) لازم يفضل مفتوح — ده الفرق بين المفتاح والمنشار.
/// </summary>
public class HoleFillerTests
{
    private static Mask Block(int size = 120)
    {
        var mask = new Mask(size, size);
        for (var y = 20; y < size - 20; y++)
        for (var x = 20; x < size - 20; x++)
            mask[x, y] = 255;
        return mask;
    }

    [Fact]
    public void Small_pinholes_are_filled_and_the_count_is_reported()
    {
        var mask = Block();
        for (var i = 0; i < 10; i++) mask[40 + i * 4, 40] = 0;
        var before = mask.CountNonZero();

        var filled = HoleFiller.Fill(mask, thresholdMm: 0.2, dpi: 300, out var report);

        Assert.Equal(10, report.HolesFound);
        Assert.Equal(10, report.HolesFilled);
        Assert.Equal(before + 10, filled.CountNonZero());
        Assert.Equal(10, report.PixelsFilled);
        Assert.False(report.LettersAtRisk);
    }

    [Fact]
    public void A_hole_bigger_than_the_threshold_is_left_open()
    {
        var mask = Block();
        for (var y = 50; y < 60; y++)
        for (var x = 50; x < 60; x++)
            mask[x, y] = 0;   // ١٠×١٠ بكسل = ٠.٨٥ مم على ٣٠٠ دي بي آي

        var small = HoleFiller.Fill(mask, 0.2, 300, out var smallReport);
        Assert.Equal(1, smallReport.HolesFound);
        Assert.Equal(0, smallReport.HolesFilled);
        Assert.Equal(0, small[55, 55]);

        var big = HoleFiller.Fill(mask, 1.0, 300, out var bigReport);
        Assert.Equal(1, bigReport.HolesFilled);
        Assert.Equal(255, big[55, 55]);
    }

    [Fact]
    public void Letter_counters_stay_open_at_the_default_threshold()
    {
        // حرف O: حلقة سماكتها ٦ بكسل وبطنها ٢٨ بكسل (≈٢٫٤ مم) — أكبر من الحد الافتراضي
        var mask = new Mask(80, 80);
        for (var y = 20; y < 60; y++)
        for (var x = 20; x < 60; x++)
            if (x < 26 || x >= 54 || y < 26 || y >= 54) mask[x, y] = 255;

        var filled = HoleFiller.Fill(mask, 0.2, 300, out var report);

        Assert.Equal(1, report.HolesFound);
        Assert.Equal(0, report.HolesFilled);
        Assert.Equal(0, filled[40, 40]);
    }

    [Fact]
    public void A_large_threshold_raises_the_letters_warning()
    {
        HoleFiller.Fill(Block(), 0.6, 300, out var report);
        Assert.True(report.LettersAtRisk);

        HoleFiller.Fill(Block(), 0.5, 300, out var ok);
        Assert.False(ok.LettersAtRisk);
    }

    [Fact]
    public void Zero_threshold_changes_nothing()
    {
        var mask = Block();
        for (var i = 0; i < 5; i++) mask[40 + i * 4, 40] = 0;
        var filled = HoleFiller.Fill(mask, 0, 300, out var report);
        Assert.Equal(0, report.HolesFound);
        Assert.Equal(mask.CountNonZero(), filled.CountNonZero());
    }
}
