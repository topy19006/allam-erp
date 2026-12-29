using Allam.Separation.Core;
using Allam.Separation.Halftone;
using Allam.Separation.Output;
using Allam.Separation.Separation;
using Xunit;

namespace Allam.Separation.Tests;

/// <summary>
/// الفيلم كما بيطلع من المطبعة: الصورة معكوسة للتعريض، وعلامات التسجيل على كل فيلم
/// بره مساحة الشبلونة وفي نفس المكان بالظبط — منقولة من اختبارات PR #72 على واجهة الفيلم الحالية.
/// </summary>
[Collection("ProcessSeparator")]
public class FilmOutputTests
{
    /// <summary>مستطيل حبر في نص التصميم الشمال بس — عشان نعرف الفيلم اتعكس ولا لأ.</summary>
    private static PixelBuffer LeftBlock()
    {
        var image = new PixelBuffer(600, 400, 300);
        image.Fill(Rgb.White);
        for (var y = 100; y < 300; y++)
        for (var x = 20; x < 160; x++)
            image.SetRgb(x, y, Rgb.Black);
        return image;
    }

    private static SeparationChannel BlackChannel(SeparationOptions options)
        => ProcessSeparator.Separate(LeftBlock(), options, out _, out _)
            .First(c => c.InkColor.Luminance < 0.12);

    private static (int Left, int Right) InkHalves(FilmRows rows)
    {
        var left = 0;
        var right = 0;
        var y = 0;
        foreach (var row in rows.Rows())
        {
            var inside = y >= rows.Layout.OffsetY && y < rows.Layout.OffsetY + rows.Layout.PlateHeightPx;
            if (inside)
                for (var x = 0; x < row.Length; x++)
                {
                    if (row[x] != 0) continue;
                    var insideX = x >= rows.Layout.OffsetX && x < rows.Layout.OffsetX + rows.Layout.PlateWidthPx;
                    if (!insideX) continue;
                    if (x < rows.Layout.OffsetX + rows.Layout.PlateWidthPx / 2) left++;
                    else right++;
                }
            y++;
        }
        return (left, right);
    }

    [Fact]
    public void Film_comes_out_mirrored_for_exposure_and_not_mirrored_when_switched_off()
    {
        var options = new SeparationOptions { Dpi = 300, PrintWidthMm = 120 };
        options.Registration.ShowLayerName = false;
        var channel = BlackChannel(options);
        var plate = HalftoneScreen.Solid(channel.Coverage);

        var mirrored = new FilmRows(options, plate, channel);
        // إعدادات مستقلة: الفيلم بيثبت اتجاهه وقت البناء، فمش بنعدّل نفس الكائن تحت إيده.
        var plainOptions = new SeparationOptions { Dpi = 300, PrintWidthMm = 120 };
        plainOptions.Registration.ShowLayerName = false;
        plainOptions.Film.MirrorForExposure = false;
        var plain = new FilmRows(plainOptions, plate, channel);

        var (ml, mr) = InkHalves(mirrored);
        var (pl, pr) = InkHalves(plain);

        Assert.True(pl > pr, $"من غير عكس المفروض الحبر شمال: شمال={pl} يمين={pr}");
        Assert.True(mr > ml, $"بالعكس المفروض الحبر يمين: شمال={ml} يمين={mr}");
    }

    [Fact]
    public void Every_channel_film_carries_the_same_registration_marks_outside_the_print_area()
    {
        var options = new SeparationOptions { Dpi = 300, PrintWidthMm = 120 };
        options.Registration.ShowLayerName = false;
        options.Film.MirrorForExposure = false;
        var channels = ProcessSeparator.Separate(LeftBlock(), options, out _, out _);
        Assert.True(channels.Count > 0);

        var signatures = new List<string>();
        foreach (var channel in channels)
        {
            var plate = HalftoneScreen.Solid(channel.Coverage);
            var rows = new FilmRows(options, plate, channel);
            long outside = 0;
            var y = 0;
            foreach (var row in rows.Rows())
            {
                var insideY = y >= rows.Layout.OffsetY && y < rows.Layout.OffsetY + rows.Layout.PlateHeightPx;
                for (var x = 0; x < row.Length; x++)
                {
                    if (row[x] != 0) continue;
                    var insideX = x >= rows.Layout.OffsetX && x < rows.Layout.OffsetX + rows.Layout.PlateWidthPx;
                    if (insideX && insideY) continue;
                    outside++;
                }
                y++;
            }
            Assert.True(outside > 0, $"{channel.Name}: مفيش علامات تسجيل على الفيلم");
            signatures.Add($"{outside}");
        }

        Assert.Single(signatures.Distinct());
    }
}
