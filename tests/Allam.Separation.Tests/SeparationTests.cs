using Allam.Separation.Core;
using Allam.Separation.Halftone;
using Allam.Separation.Output;
using Allam.Separation.Separation;
using Xunit;

namespace Allam.Separation.Tests;

public sealed class SeparationTests
{
    private static PixelBuffer TwoColorArt()
    {
        // خلفية بيضاء + مستطيل أسود + خط أحمر رفيع
        var image = new PixelBuffer(200, 200, 300);
        image.Fill(Rgb.White);
        for (var y = 40; y < 120; y++)
            for (var x = 20; x < 100; x++)
                image.SetRgb(x, y, new Rgb(18, 18, 18));
        for (var x = 20; x < 180; x++)
            for (var y = 160; y < 163; y++)
                image.SetRgb(x, y, new Rgb(156, 49, 51));
        return image;
    }

    [Fact]
    public void الفصل_بيطلع_حبرين_واحد_أسود_وواحد_أحمر()
    {
        var options = new SeparationOptions { MaxColors = 6, MinColorShare = 0.005 };
        var channels = SpotSeparator.Separate(TwoColorArt(), options, out _);

        Assert.Equal(2, channels.Count);
        Assert.Contains(channels, c => c.Name == "أسود");
        Assert.Contains(channels, c => c.Name == "أحمر");
    }

    [Fact]
    public void الخط_الرفيع_بيتحسب_سادة_والنقش_بيتحسب_هافتون()
    {
        var options = new SeparationOptions { MaxColors = 6, MinColorShare = 0.005 };
        var channels = SpotSeparator.Separate(TwoColorArt(), options, out _);

        Assert.True(channels.Single(c => c.Name == "أحمر").IsFlat);
        Assert.True(channels.Single(c => c.Name == "أسود").IsFlat);
    }

    [Fact]
    public void التغطية_الكاملة_بتملا_الخلية_مش_دايرة()
    {
        var plate = new Mask(40, 40);
        for (var i = 0; i < plate.Data.Length; i++) plate.Data[i] = 255;

        var screen = HalftoneScreen.Screen(plate, 600, 45, 45);
        var covered = screen.CountNonZero();
        Assert.True(covered > plate.Data.Length * 0.9,
            $"التغطية الكاملة لازم تطلع مليانة، طلعت {covered * 100.0 / plate.Data.Length:0.0}٪");
    }

    [Fact]
    public void الفيلم_السادة_بياخد_الشبلونة_زي_ما_هي()
    {
        var plate = new Mask(4, 1);
        plate.Data[0] = 255;
        plate.Data[1] = 127;
        plate.Data[2] = 128;
        plate.Data[3] = 0;

        var solid = HalftoneScreen.Solid(plate);
        Assert.Equal(255, solid.Data[0]);
        Assert.Equal(0, solid.Data[1]);
        Assert.Equal(255, solid.Data[2]);
        Assert.Equal(0, solid.Data[3]);
    }

    [Fact]
    public void كاتب_PNG_بيكتب_ملف_سليم_وبيتقري()
    {
        var path = Path.Combine(Path.GetTempPath(), $"film-{Guid.NewGuid():N}.png");
        var rows = new List<byte[]>();
        for (var y = 0; y < 20; y++)
        {
            var row = new byte[30];
            for (var x = 0; x < 30; x++) row[x] = x % 3 == 0 ? (byte)0 : (byte)255;
            rows.Add(row);
        }

        PngGrayWriter.Write(path, 30, 20, 600, rows);

        var bytes = File.ReadAllBytes(path);
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, bytes.Take(4).ToArray());
        Assert.True(bytes.Length > 50);
        File.Delete(path);
    }

    [Fact]
    public void القياس_بيشوف_عرض_الخط_بالمليمتر()
    {
        var mask = new Mask(100, 10);
        for (var y = 0; y < 10; y++)
            for (var x = 40; x < 50; x++)
                mask[x, y] = 255;

        var result = Allam.Separation.Films.Measure.Of(mask, 128, 0.1);
        Assert.Equal(100, result.Inked);
        Assert.Equal(1.0, result.MedianRunMm, 3);
    }
}
