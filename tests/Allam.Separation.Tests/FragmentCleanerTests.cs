using Allam.Separation.Core;
using Allam.Separation.Separation;
using Xunit;

namespace Allam.Separation.Tests;

/// <summary>صفر شظايا: الجزر أقل من ٥٠ بكسل بتتشال، والكبيرة بتفضل، والبكسلات المعزولة بتتنضف.</summary>
/// <summary>
/// الحالة الثابتة في ProcessSeparator (LastFragments/LastTrap/LastUnderbase) مشتركة على مستوى العملية،
/// فلازم كل التيستات اللي بتنادي Separate تشتغل بالتتابع — من غير كده التيستات بتتسابق على نفس الحقل
/// وتفشل بشكل عشوائي (FragmentCleanerTests.DisabledCleanup كانت بتفشل ١ من ٨).
/// </summary>
[Collection("ProcessSeparator")]
public class FragmentCleanerTests
{
    private static Mask Build()
    {
        var mask = new Mask(100, 100);
        // جزيرة كبيرة ١٠×١٠ = ١٠٠ بكسل
        for (var y = 10; y < 20; y++)
        for (var x = 10; x < 20; x++)
            mask[x, y] = 255;
        // جزيرة صغيرة ٥×٥ = ٢٥ بكسل (أقل من الحد)
        for (var y = 50; y < 55; y++)
        for (var x = 50; x < 55; x++)
            mask[x, y] = 255;
        return mask;
    }

    [Fact]
    public void SmallIsland_IsRemoved_BigIslandStays()
    {
        var cleaned = FragmentCleaner.Clean(Build(), 50, false, out var before, out var after, out var removed);
        Assert.Equal(2, before);
        Assert.Equal(1, after);
        Assert.Equal(25, removed);
        Assert.Equal(0, cleaned[52, 52]);
        Assert.Equal(255, cleaned[15, 15]);
    }

    [Fact]
    public void ThresholdIsInclusive_LargerIslandSurvives()
    {
        var mask = new Mask(40, 40);
        for (var y = 5; y < 15; y++)
        for (var x = 5; x < 10; x++)
            mask[x, y] = 255; // ٥٠ بكسل بالظبط
        var cleaned = FragmentCleaner.Clean(mask, 50, false, out _, out var after, out var removed);
        Assert.Equal(1, after);
        Assert.Equal(0, removed);
        Assert.Equal(255, cleaned[7, 7]);
    }

    [Fact]
    public void EdgeCleanup_RemovesIsolatedPixels()
    {
        var mask = new Mask(20, 20);
        mask[5, 5] = 255;   // معزول
        mask[10, 10] = 255; // معزول
        for (var y = 14; y < 18; y++)
        for (var x = 14; x < 18; x++)
            mask[x, y] = 255; // مربع ١٦ بكسل
        var cleaned = FragmentCleaner.Clean(mask, 4, true, out _, out _, out var removed);
        Assert.Equal(0, cleaned[5, 5]);
        Assert.Equal(0, cleaned[10, 10]);
        Assert.Equal(255, cleaned[15, 15]);
        Assert.True(removed > 0);
    }

    [Fact]
    public void DisabledCleanup_LeavesFragmentsAlone()
    {
        var image = new PixelBuffer(200, 200, 300);
        for (var y = 20; y < 120; y++)
        for (var x = 20; x < 120; x++)
            image.SetRgb(x, y, Rgb.FromHex("#B0202E"));
        var options = new SeparationOptions { Dpi = 300, PrintWidthMm = 50, GarmentColor = Rgb.White };
        options.Cleanup.Enabled = false;
        ProcessSeparator.Separate(image, options, out _, out _);
        Assert.Null(ProcessSeparator.LastFragments);
    }

    [Fact]
    public void CleanAll_ReducesIslandsAcrossChannels()
    {
        var image = new PixelBuffer(300, 300, 300);
        for (var y = 20; y < 200; y++)
        for (var x = 20; x < 200; x++)
            image.SetRgb(x, y, Rgb.FromHex("#B0202E"));
        for (var i = 0; i < 40; i++) image.SetRgb(220 + i % 20, 220 + i / 20, Rgb.FromHex("#1F3A93"));
        var options = new SeparationOptions { Dpi = 300, PrintWidthMm = 50, GarmentColor = Rgb.White };
        ProcessSeparator.Separate(image, options, out _, out _);
        var report = ProcessSeparator.LastFragments;
        Assert.NotNull(report);
        Assert.True(report!.IslandsRemoved > 0, "لازم تشيل شظايا");
        Assert.True(report.PixelsAfter < report.PixelsBefore);
    }
}
