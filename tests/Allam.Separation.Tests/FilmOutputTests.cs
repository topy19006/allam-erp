using Allam.Separation.Colors;
using Allam.Separation.Core;
using Allam.Separation.Output;
using Allam.Separation.Separation;
using Xunit;

namespace Allam.Separation.Tests;

/// <summary>
/// الفيلم كما بيطلع من المطبعة الحقيقية: صفحة لكل قناة، علامات تسجيل على كل صفحة،
/// والصورة معكوسة عشان الحبر يتحط على الشبلونة والشبلونة تتعرّض من الضهر.
/// </summary>
public class FilmOutputTests
{
    private static SeparationResult Separate(PixelBuffer design, bool mirror = true, double dpi = 300)
    {
        var options = new SeparationOptions { Dpi = dpi, TargetChannelCount = 4 };
        options.Garment.Color = new Rgb(250, 250, 250);
        options.Film.MirrorForExposure = mirror;
        return new SeparationEngine().Separate(design, options);
    }

    /// <summary>مستطيل أسود في نص التصميم الشمال بس — عشان نعرف الفيلم اتعكس ولا لأ.</summary>
    private static PixelBuffer LeftBlock()
    {
        var buffer = new PixelBuffer(600, 400, 300);
        for (int y = 100; y < 300; y++)
            for (int x = 20; x < 160; x++)
                buffer.SetRgb(x, y, Rgb.Black);
        return buffer;
    }

    private static (int left, int right) InkHalves(PixelBuffer page)
    {
        int left = 0, right = 0;
        for (int y = 0; y < page.Height; y++)
            for (int x = 0; x < page.Width; x++)
                if (page.GetRgb(x, y).Luminance < 0.4)
                {
                    if (x < page.Width / 2) left++; else right++;
                }
        return (left, right);
    }

    [Fact]
    public void Film_comes_out_mirrored_for_exposure_and_not_mirrored_when_switched_off()
    {
        var design = LeftBlock();
        var channel = Separate(design, mirror: true).Channels.First(c => c.Kind == ChannelKind.Black);
        var mirrored = FilmRenderer.Render(channel, Separate(design).Layout, Separate(design).Options);

        var plainResult = Separate(design, mirror: false);
        var plain = FilmRenderer.Render(channel, plainResult.Layout, plainResult.Options);

        var (ml, mr) = InkHalves(mirrored);
        var (pl, pr) = InkHalves(plain);

        // التصميم نفسه في الشمال: من غير عكس الحبر بيقع شمال، وبالعكس بيقع يمين.
        Assert.True(pl > pr, $"من غير عكس المفروض الحبر شمال: شمال={pl} يمين={pr}");
        Assert.True(mr > ml, $"بالعكس المفروض الحبر يمين: شمال={ml} يمين={mr}");
    }

    [Fact]
    public void Every_channel_film_carries_registration_marks_outside_the_print_area()
    {
        var design = LeftBlock();
        var result = Separate(design);
        var tile = result.Layout.Tiles[0];
        int printX = result.Layout.MmToPx(tile.PrintXmm);
        int printY = result.Layout.MmToPx(tile.PrintYmm);
        int printW = result.Layout.MmToPx(tile.PrintWidthMm);
        int printH = result.Layout.MmToPx(tile.PrintHeightMm);

        foreach (var channel in result.Channels.Where(c => c.Visible))
        {
            var page = FilmRenderer.Render(channel, result.Layout, result.Options);
            int outside = 0;
            for (int y = 0; y < page.Height; y++)
                for (int x = 0; x < page.Width; x++)
                {
                    bool inside = x >= printX && x < printX + printW && y >= printY && y < printY + printH;
                    if (!inside && page.GetRgb(x, y).Luminance < 0.4) outside++;
                }

            Assert.True(outside > 40, $"القناة {channel.Name}: مفيش علامات تسجيل بره مساحة الطبع ({outside} بكسل)");
        }
    }

    [Fact]
    public void Thin_stroke_survives_the_separation()
    {
        var buffer = new PixelBuffer(600, 400, 300);
        // خط شعرة: بكسل واحد عرضًا على طول ٢٠٠ بكسل — أرفع من أي خط في التصميمات العادية.
        for (int y = 100; y < 300; y++)
            buffer.SetRgb(300, y, Rgb.Black);

        var result = Separate(buffer);
        var black = result.Channels.FirstOrDefault(c => c.Kind == ChannelKind.Black);
        Assert.NotNull(black);
        Assert.True(black!.InkedPixels >= 150, $"خط الشعرة ضاع: {black.InkedPixels} بكسل بس");
    }

    [Fact]
    public void Reverse_type_inside_a_solid_field_survives()
    {
        var buffer = new PixelBuffer(600, 400, 300);
        // مستطيل أسود صلب وفيه فتحة (حروف مقلوبة) في النص.
        for (int y = 80; y < 320; y++)
            for (int x = 100; x < 500; x++)
                buffer.SetRgb(x, y, Rgb.Black);
        for (int y = 170; y < 230; y++)
            for (int x = 250; x < 350; x++)
                buffer.SetRgb(x, y, new Rgb(250, 250, 250));

        var result = Separate(buffer);
        var black = result.Channels.First(c => c.Kind == ChannelKind.Black);

        // الفتحة لازم تفضل مفتوحة: مفيش حبر في وسطها، والحبر حوالينها موجود.
        int cx = black.Coverage.Width / 2, cy = black.Coverage.Height / 2;
        Assert.Equal(0, black.Coverage.Data[cy * black.Coverage.Width + cx]);
        Assert.NotEqual(0, black.Coverage.Data[(cy - 60) * black.Coverage.Width + cx]);
    }
}
