using System.IO.Compression;
using System.Text;
using Allam.Separation.Core;
using Allam.Separation.Halftone;
using Allam.Separation.Import;
using Xunit;

namespace Allam.Separation.Tests;

/// <summary>
/// قياس محرك الهافتون بالأرقام: التغطية اللي داخلة لازم تطلع زيها على الفيلم،
/// والزوايا والتردد زي ما اتطلبوا، والمدخلات الغلط ما تطلعش فيلم فاضي.
/// الأرقام دي هي نفسها اللي في تقرير الجولة (قبل/بعد).
/// </summary>
public sealed class HalftoneEngineTests
{
    private static Mask Flat(int w, int h, double coverage)
    {
        var mask = new Mask(w, h);
        var value = (byte)Math.Clamp(Math.Round(coverage * 255), 0, 255);
        for (var i = 0; i < mask.Data.Length; i++) mask.Data[i] = value;
        return mask;
    }

    private static double InkPercent(Mask mask)
    {
        long ink = 0;
        foreach (var b in mask.Data) if (b >= 128) ink++;
        return mask.Data.Length == 0 ? 0 : ink * 100.0 / mask.Data.Length;
    }

    [Theory]
    [InlineData(10)]
    [InlineData(30)]
    [InlineData(50)]
    [InlineData(70)]
    [InlineData(90)]
    public void التغطية_الداخلة_بتطلع_زيها_على_الفيلم(int coverage)
    {
        var plate = Flat(512, 512, coverage / 100.0);
        var screen = HalftoneScreen.Screen(plate, 720, 45, 15, 0, 0, 100);
        Assert.InRange(InkPercent(screen), coverage - 0.5, coverage + 0.5);
    }

    [Theory]
    [InlineData(90)]
    [InlineData(95)]
    [InlineData(99)]
    public void التدرّجات_الغامقة_ماتنقصش_وما_تقفزش(int coverage)
    {
        // قبل كده: ٩٠٪ كانت بتطلع ٨٦٫٥٪، و٩٦٪ كانت بتقفز لـ٩٩٪ (النقط الكبيرة كانت بتتلامس).
        var plate = Flat(512, 512, coverage / 100.0);
        var screen = HalftoneScreen.Screen(plate, 720, 45, 15, 0, 0, 100);
        Assert.InRange(InkPercent(screen), coverage - 1, coverage + 1);
    }

    [Fact]
    public void التغطية_الكاملة_بتطلع_سادة_من_غير_حفر()
    {
        foreach (var angle in new[] { 0.0, 15, 45, 75 })
        {
            var plate = Flat(256, 256, 1);
            var screen = HalftoneScreen.Screen(plate, 720, 45, angle);
            Assert.Equal(100.0, InkPercent(screen), 2);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(15)]
    [InlineData(22.5)]
    [InlineData(45)]
    [InlineData(75)]
    public void الزاوية_ما_بتغيّرش_كمية_الحبر(double angle)
    {
        var plate = Flat(512, 512, 0.4);
        var screen = HalftoneScreen.Screen(plate, 720, 45, angle, 0, 0, 100);
        Assert.InRange(InkPercent(screen), 39.0, 41.0);
    }

    [Fact]
    public void الحافة_بتفضل_في_مكانها()
    {
        // نص الصورة حبر: الفيلم لازم يطلع ٥٠٪ بالظبط، والحافة مش بتزحف أكتر من نصف خلية.
        foreach (var angle in new[] { 0.0, 15, 45, 75 })
        {
            var plate = new Mask(512, 512);
            for (var y = 0; y < 512; y++)
            for (var x = 0; x < 256; x++) plate[x, y] = 255;
            var screen = HalftoneScreen.Screen(plate, 720, 45, angle, 0, 0, 100);
            Assert.InRange(InkPercent(screen), 49.0, 51.0);

            var edgeSum = 0.0;
            for (var y = 0; y < 512; y++)
            {
                var last = -1;
                for (var x = 0; x < 512; x++) if (screen[x, y] >= 128) last = x;
                if (last >= 0) edgeSum += last;
            }

            Assert.InRange(edgeSum / 512, 254.0, 262.0);
        }
    }

    [Fact]
    public void الخطوط_الرفيعة_ما_بتتمسحش_والتدرّجات_ما_بتختفيش()
    {
        // التدرّج اللي تحت ٥٠٪ كان بيتمسح بالكامل في PreserveThinLines، واللي فوقه بيتحوّل سادة.
        foreach (var coverage in new[] { 5, 20, 40, 45, 50, 52, 60, 80 })
        {
            var plate = Flat(512, 512, coverage / 100.0);
            var screen = HalftoneScreen.Screen(plate, 720, 45, 15, 0, 0, 100);
            HalftoneScreen.PreserveThinLines(plate, screen, 720.0 / 45);
            Assert.InRange(InkPercent(screen), coverage - 1, coverage + 1);
        }
    }

    [Fact]
    public void الخط_الرفيع_بيطلع_صلب_والنقط_اللي_بره_بتتشال()
    {
        // خط ٢ بكسل في نص منطقة فاضية: لازم يطلع متصل، ومفيش نقط حواليه.
        var plate = new Mask(400, 400);
        for (var y = 0; y < 400; y++)
        for (var x = 0; x < 2; x++) plate[200 + x, y] = 255;
        var screen = HalftoneScreen.Screen(plate, 720, 45, 15, 0, 0, 100);
        HalftoneScreen.PreserveThinLines(plate, screen, 720.0 / 45);

        for (var y = 0; y < 400; y++)
        {
            Assert.Equal(255, screen[200, y]);
            Assert.Equal(255, screen[201, y]);
            Assert.Equal(0, screen[198, y]);
            Assert.Equal(0, screen[203, y]);
        }
    }

    [Fact]
    public void المدخلات_الغلط_ما_بتطلعش_فيلم_فاضي()
    {
        var plate = Flat(256, 256, 0.5);
        var cases = new Func<Mask>[]
        {
            () => HalftoneScreen.Screen(plate, 720, 45, double.NaN),
            () => HalftoneScreen.Screen(plate, 720, 45, 15, double.NaN),
            () => HalftoneScreen.Screen(plate, 720, 45, 15, 0, 0, 100, "oval", double.NaN),
            () => HalftoneScreen.Screen(plate, 0, 45, 15),
            () => HalftoneScreen.Screen(plate, -720, 45, 15),
            () => HalftoneScreen.Screen(plate, 720, 0, 15),
            () => HalftoneScreen.Screen(plate, 720, 45, 15, 0, 90, 10),
            () => HalftoneScreen.Screen(plate, 720, 45, 15, 0, 0, 100, null!),
        };
        foreach (var run in cases)
        {
            var screen = run();
            Assert.InRange(InkPercent(screen), 20, 80);
        }
    }

    [Fact]
    public void الشكل_المش_معروف_بيتحوّل_دايرة_وبيتحذّر()
    {
        var plate = Flat(256, 256, 0.3);
        var round = HalftoneScreen.Screen(plate, 720, 45, 15, 0, 0, 100, "round");
        var unknown = HalftoneScreen.Screen(plate, 720, 45, 15, 0, 0, 100, "hexagon");
        Assert.Equal(round.Data, unknown.Data);
        Assert.Contains(HalftoneScreen.Validate(720, 45, 15, 20, 3, 98, "hexagon", 1.35),
            w => w.Contains("hexagon"));
    }

    [Fact]
    public void كل_شكل_بيطلع_بشكله()
    {
        var plate = Flat(256, 256, 0.25);
        var round = HalftoneScreen.Screen(plate, 720, 45, 0, 0, 0, 100, "round");
        var square = HalftoneScreen.Screen(plate, 720, 45, 0, 0, 0, 100, "square");
        var line = HalftoneScreen.Screen(plate, 720, 45, 0, 0, 0, 100, "line");

        Assert.NotEqual(round.Data, square.Data);
        Assert.NotEqual(round.Data, line.Data);
        Assert.InRange(InkPercent(square), 24.5, 25.5);
        Assert.InRange(InkPercent(line), 24.5, 25.5);

        // الشريط أعرض من النقطة بكتير في اتجاه واحد
        Assert.True(LongestRun(line, 128) > LongestRun(round, 128) * 2);
    }

    private static int LongestRun(Mask mask, int y)
    {
        var best = 0;
        var current = 0;
        for (var x = 0; x < mask.Width; x++)
        {
            if (mask[x, y] >= 128) current++;
            else
            {
                if (current > best) best = current;
                current = 0;
            }
        }

        return Math.Max(best, current);
    }

    [Fact]
    public void التردد_اللي_الفيلم_بيطلع_بيه_بيتحسب_صح()
    {
        Assert.Equal(45, HalftoneScreen.EffectiveLpi(720, 45), 2);
        // ٧٢ DPI مش كفاية لـ٦٥ خط: الخلية بتتقص على ١٫٥ بكسل، والفيلم بيطلع على ٤٨ خط.
        Assert.Equal(48, HalftoneScreen.EffectiveLpi(72, 65), 1);
        Assert.Contains(HalftoneScreen.Validate(72, 65, 45, 20, 3, 98, "round", 1.35), w => w.Contains("48"));
        Assert.Contains(HalftoneScreen.Validate(720, 100, 45, 20, 3, 98, "round", 1.35), w => w.Contains("100"));
    }

    [Fact]
    public void المونوتون_بيحوّل_اللون_لرمادي_إدراكي_مش_لأغمق()
    {
        // كحلي #000080: الحبر الصح ٨٧٪، والتحويل القديم كان بيعمل ٩٦٪ (أسود تقريبًا).
        var navy = new Rgb(0, 0, 128);
        Assert.Equal(87.0, (1 - navy.Gray) * 100, 0.3);
        // أحمر صافي: ٤٦٫٨٪ مش ٧٨٫٧٪
        var red = new Rgb(255, 0, 0);
        Assert.Equal(46.8, (1 - red.Gray) * 100, 0.3);
        // الرمادي المحايد: L* للرمادي ١٢٨ هو ٥٣٫٦٪ (مش ٥٠٪) — ده التحويل الإدراكي الصح
        Assert.Equal(136.6, new Rgb(128, 128, 128).Gray * 255, 0.5);
    }

    [Fact]
    public void تصغير_القناع_ما_بيضيّعش_الخط_الرفيع()
    {
        var line = new Mask(1000, 1000);
        for (var y = 0; y < 1000; y++) line[500, y] = 255;
        var shrunk = line.Resize(333, 333);
        var columns = 0;
        for (var x = 0; x < 333; x++) if (shrunk[x, 100] > 0) columns++;
        Assert.True(columns > 0, "الخط الرفيع اختفى في التصغير");
    }

    [Fact]
    public void إعادة_التحجيم_بتحافظ_على_الشفافية()
    {
        var source = new PixelBuffer(10, 10, 300);
        for (var y = 0; y < 10; y++)
        for (var x = 0; x < 10; x++)
        {
            source.SetRgb(x, y, new Rgb(10, 20, 30));
            source.Data[source.Offset(x, y) + 3] = 0;
        }

        var scaled = RasterImporter.Rescale(source, 600);
        for (var i = 0; i < scaled.Width * scaled.Height; i++)
            Assert.Equal(0, scaled.Data[i * 4 + 3]);
    }

    [Fact]
    public void دقة_التصميم_بتتقرأ_من_الملف()
    {
        var path = Path.Combine(Path.GetTempPath(), $"halftone-dpi-{Guid.NewGuid():N}.png");
        try
        {
            WritePngWithDpi(path, 32, 32, 720);
            Assert.Equal(720, RasterImporter.ReadDpi(path), 1);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    private static void WritePngWithDpi(string path, int width, int height, int dpi)
    {
        var raw = new byte[height * (width + 1)];
        var index = 0;
        for (var y = 0; y < height; y++)
        {
            raw[index++] = 0;
            for (var x = 0; x < width; x++) raw[index++] = 128;
        }

        var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, true)) zlib.Write(raw);

        using var stream = File.Create(path);
        stream.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
        var header = new byte[13];
        WriteBigEndian(header, 0, width);
        WriteBigEndian(header, 4, height);
        header[8] = 8;
        header[9] = 0;
        WriteChunk(stream, "IHDR", header);
        var ppm = (int)Math.Round(dpi / 0.0254);
        var phys = new byte[9];
        WriteBigEndian(phys, 0, ppm);
        WriteBigEndian(phys, 4, ppm);
        phys[8] = 1;
        WriteChunk(stream, "pHYs", phys);
        WriteChunk(stream, "IDAT", compressed.ToArray());
        WriteChunk(stream, "IEND", Array.Empty<byte>());
    }

    private static void WriteBigEndian(byte[] buffer, int offset, int value)
    {
        buffer[offset] = (byte)(value >> 24);
        buffer[offset + 1] = (byte)(value >> 16);
        buffer[offset + 2] = (byte)(value >> 8);
        buffer[offset + 3] = (byte)value;
    }

    private static void WriteChunk(Stream stream, string type, byte[] data)
    {
        var length = new byte[4];
        WriteBigEndian(length, 0, data.Length);
        stream.Write(length);
        var tag = Encoding.ASCII.GetBytes(type);
        stream.Write(tag);
        stream.Write(data);
        var crc = Crc32(tag, data);
        var crcBytes = new byte[4];
        WriteBigEndian(crcBytes, 0, unchecked((int)crc));
        stream.Write(crcBytes);
    }

    private static uint Crc32(byte[] first, byte[] second)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in first) crc = Update(crc, b);
        foreach (var b in second) crc = Update(crc, b);
        return crc ^ 0xFFFFFFFFu;

        static uint Update(uint current, byte value)
        {
            current ^= value;
            for (var k = 0; k < 8; k++) current = (current & 1) != 0 ? 0xEDB88320 ^ (current >> 1) : current >> 1;
            return current;
        }
    }
}
