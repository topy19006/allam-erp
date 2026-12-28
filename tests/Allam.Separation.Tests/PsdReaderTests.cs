using Allam.Separation.Core;
using Allam.Separation.Import;
using Allam.Separation.Separation;
using Xunit;

namespace Allam.Separation.Tests;

/// <summary>PSD: الطبقات بتتقري بأسمائها، وكل طبقة بتبقى حبر باسمها.</summary>
/// <summary>
/// الحالة الثابتة في ProcessSeparator (LastFragments/LastTrap/LastUnderbase) مشتركة على مستوى العملية،
/// فلازم كل التيستات اللي بتنادي Separate تشتغل بالتتابع — من غير كده التيستات بتتسابق على نفس الحقل
/// وتفشل بشكل عشوائي (FragmentCleanerTests.DisabledCleanup كانت بتفشل ١ من ٨).
/// </summary>
[Collection("ProcessSeparator")]
public class PsdReaderTests
{
    private static string DemoFile()
    {
        var path = Path.Combine(Path.GetTempPath(), $"allam-test-{Guid.NewGuid():N}.psd");
        PsdWriter.WriteDemo(path);
        return path;
    }

    [Fact]
    public void ReadsTheThreeNamedLayers()
    {
        var path = DemoFile();
        try
        {
            Assert.True(PsdReader.IsPsd(path));
            var layers = PsdReader.ReadLayers(path);
            Assert.Equal(3, layers.Count);
            Assert.Equal(new[] { "أحمر", "أزرق", "أبيض" }, layers.Select(l => l.Name).ToArray());
            Assert.All(layers, l => Assert.True(l.Width > 0 && l.Height > 0));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void LayerNamesBecomeInkNames()
    {
        var path = DemoFile();
        try
        {
            var document = PsdReader.Read(path);
            var options = new SeparationOptions { Dpi = 300, PrintWidthMm = 100, Layers = document.Layers };
            var channels = ProcessSeparator.Separate(document.Flatten(), options, out _, out _);
            Assert.Equal(new[] { "أحمر", "أزرق", "أبيض" }, channels.Select(c => c.Name).ToArray());
            Assert.All(channels, c => Assert.True(c.Coverage.CountNonZero() > 0));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void FlattenDrawsTheLayersOnOneCanvas()
    {
        var path = DemoFile();
        try
        {
            var document = PsdReader.Read(path);
            Assert.Equal(240, document.Width);
            Assert.Equal(240, document.Height);
            var flat = document.Flatten();
            Assert.Equal(240, flat.Width);
            // نقطة جوه دايرة الطبقة الحمراء
            var red = flat.GetRgb(40, 40);
            Assert.True(red.R > red.B, $"expected red-ish, got {red.Hex}");
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void NonPsdFileIsRejected()
    {
        var path = Path.Combine(Path.GetTempPath(), $"not-a-psd-{Guid.NewGuid():N}.bin");
        File.WriteAllBytes(path, new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 });
        try
        {
            Assert.False(PsdReader.IsPsd(path));
            Assert.Throws<InvalidDataException>(() => PsdReader.ReadLayers(path));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
