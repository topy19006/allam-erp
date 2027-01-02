using Allam.Separation.Output;
using SkiaSharp;
using Xunit;

namespace Allam.Separation.Tests;

/// <summary>
/// مصغّرة التصميم للملفات الأخيرة (بند ٤٩): بتتولد مرة، وبتتخزن، ومابتتولدش تاني،
/// وأي ملف مش صورة بترجع null بدل ما ترمي.
/// </summary>
public sealed class DesignThumbnailTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"sep-thumbs-{Guid.NewGuid():N}");

    public DesignThumbnailTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { /* ملفات مقفولة على ويندوز */ }
    }

    private string WritePng(string name, int width, int height)
    {
        var path = Path.Combine(_dir, name);
        using var bitmap = new SKBitmap(width, height);
        using (var canvas = new SKCanvas(bitmap))
            canvas.Clear(new SKColor(200, 30, 40));
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }

    [Fact]
    public void GetOrCreate_WritesASmallPngOnce_ThenReusesIt()
    {
        var design = WritePng("design.png", 800, 400);
        var cache = Path.Combine(_dir, "cache");

        var first = DesignThumbnail.GetOrCreate(design, cache);

        Assert.NotNull(first);
        Assert.True(File.Exists(first));
        using var thumb = SKBitmap.Decode(first);
        // النسبة محفوظة والضلع الأكبر = الحد بالظبط.
        Assert.Equal(160, thumb.Width);
        Assert.Equal(80, thumb.Height);

        var stamp = File.GetLastWriteTimeUtc(first!);
        var second = DesignThumbnail.GetOrCreate(design, cache);

        Assert.Equal(first, second);
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(second!));
    }

    [Fact]
    public void GetOrCreate_GivesANewCacheNameWhenTheDesignChanges()
    {
        var design = WritePng("design.png", 400, 400);
        var cache = Path.Combine(_dir, "cache");
        var first = DesignThumbnail.GetOrCreate(design, cache);

        File.SetLastWriteTimeUtc(design, DateTime.UtcNow.AddMinutes(5));
        var second = DesignThumbnail.GetOrCreate(design, cache);

        Assert.NotNull(second);
        Assert.NotEqual(first, second);
    }

    [Fact]
    public void GetOrCreate_ReturnsNullForANonImageFile()
    {
        var path = Path.Combine(_dir, "notes.txt");
        File.WriteAllText(path, "مش صورة");

        Assert.Null(DesignThumbnail.GetOrCreate(path, Path.Combine(_dir, "cache")));
    }

    [Fact]
    public void GetOrCreate_ReturnsNullForAMissingFile()
    {
        Assert.Null(DesignThumbnail.GetOrCreate(Path.Combine(_dir, "ghost.png"), Path.Combine(_dir, "cache")));
    }
}
