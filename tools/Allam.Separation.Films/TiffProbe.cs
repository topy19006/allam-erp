using System.Text;

namespace Allam.Separation.Films;

/// <summary>قارئ TIFF صغير للفحص: المقاس والـDPI من الوسوم، والحبر من البيانات بعد فك PackBits.</summary>
public sealed class TiffProbe
{
    public int Width { get; private set; }
    public int Height { get; private set; }
    public double DpiX { get; private set; }
    public double DpiY { get; private set; }
    public int Compression { get; private set; }
    public byte[] Pixels { get; private set; } = Array.Empty<byte>();

    public static TiffProbe Read(string path)
    {
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length < 8 || bytes[0] != (byte)'I' || bytes[1] != (byte)'I' || bytes[2] != 42)
            throw new InvalidDataException("مش TIFF صغير-إنديان");

        var probe = new TiffProbe();
        var ifdOffset = (int)UInt(bytes, 4);
        var entries = UShort(bytes, ifdOffset);
        long stripOffset = 0;
        long stripBytes = 0;
        for (var i = 0; i < entries; i++)
        {
            var at = ifdOffset + 2 + i * 12;
            var tag = UShort(bytes, at);
            var type = UShort(bytes, at + 2);
            var value = (int)UInt(bytes, at + 8);
            switch (tag)
            {
                case 256: probe.Width = value; break;
                case 257: probe.Height = value; break;
                case 259: probe.Compression = UShort(bytes, at + 8); break;
                case 273: stripOffset = (uint)value; break;
                case 279: stripBytes = (uint)value; break;
                case 282: probe.DpiX = Rational(bytes, value); break;
                case 283: probe.DpiY = Rational(bytes, value); break;
                case 296: break; // بوصة (٢) — هو اللي بنكتبه
            }
        }

        if (probe.Width <= 0 || probe.Height <= 0) throw new InvalidDataException("مفيش مقاس في الوسوم");
        var raw = new byte[stripBytes];
        Array.Copy(bytes, stripOffset, raw, 0, raw.Length);
        probe.Pixels = probe.Compression switch
        {
            1 => raw,
            32773 => UnpackBits(raw, probe.Width * probe.Height),
            _ => throw new InvalidDataException($"ضغط غير معروف {probe.Compression}")
        };
        return probe;
    }

    /// <summary>حدود الحبر بالمليمتر من الـDPI المكتوب جوه الملف.</summary>
    public (double Left, double Top, double Width, double Height) InkBoundsMm(byte threshold = 128)
    {
        int minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1;
        for (var y = 0; y < Height; y++)
            for (var x = 0; x < Width; x++)
                if (Pixels[y * Width + x] < threshold)
                {
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }

        if (maxX < 0) return (0, 0, 0, 0);
        var dpiX = DpiX > 1 ? DpiX : 600;
        var dpiY = DpiY > 1 ? DpiY : 600;
        return (minX / dpiX * 25.4, minY / dpiY * 25.4,
            (maxX - minX + 1) / dpiX * 25.4, (maxY - minY + 1) / dpiY * 25.4);
    }

    private static byte[] UnpackBits(byte[] input, int expected)
    {
        var output = new byte[expected];
        var o = 0;
        var i = 0;
        while (i < input.Length && o < expected)
        {
            var header = (sbyte)input[i++];
            if (header >= 0)
            {
                var count = header + 1;
                for (var k = 0; k < count && o < expected && i < input.Length; k++) output[o++] = input[i++];
            }
            else if (header != -128)
            {
                var count = 1 - header;
                if (i >= input.Length) break;
                var value = input[i++];
                for (var k = 0; k < count && o < expected; k++) output[o++] = value;
            }
        }

        return output;
    }

    private static double Rational(byte[] bytes, int offset)
    {
        var numerator = (uint)UInt(bytes, offset);
        var denominator = (uint)UInt(bytes, offset + 4);
        return denominator == 0 ? 0 : numerator / (double)denominator;
    }

    private static int UShort(byte[] b, int offset) => b[offset] | (b[offset + 1] << 8);

    private static long UInt(byte[] b, int offset) =>
        (uint)(b[offset] | (b[offset + 1] << 8) | (b[offset + 2] << 16) | (b[offset + 3] << 24));
}
