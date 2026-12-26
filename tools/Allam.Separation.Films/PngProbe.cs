using System.IO.Compression;

namespace Allam.Separation.Films;

/// <summary>
/// قارئ PNG صغير للفحص: بيقرا المقاس وpHYs والحدود اللي فيها حبر.
/// الغرض إن أي قياس للمقاس يبقى من الملف نفسه (الـPNG المرسوم)، مش من الشبلونة
/// اللي في الذاكرة — العيب اللي عدّى قبل كده كان في الرسم مش في الشبلونة.
/// </summary>
public sealed class PngProbe
{
    public int Width { get; private set; }
    public int Height { get; private set; }
    public int PixelsPerMetreX { get; private set; }
    public int PixelsPerMetreY { get; private set; }
    public int UnitSpecifier { get; private set; }
    public bool HasPhys { get; private set; }
    public byte[] Pixels { get; private set; } = Array.Empty<byte>();

    public double DpiX => PixelsPerMetreX * 0.0254;
    public double DpiY => PixelsPerMetreY * 0.0254;

    public static PngProbe Read(string path)
    {
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length < 8 || bytes[0] != 0x89 || bytes[1] != 0x50) throw new InvalidDataException("مش PNG");

        var probe = new PngProbe();
        var idat = new MemoryStream();
        var offset = 8;
        while (offset + 8 <= bytes.Length)
        {
            var length = (bytes[offset] << 24) | (bytes[offset + 1] << 16) | (bytes[offset + 2] << 8) | bytes[offset + 3];
            var type = System.Text.Encoding.ASCII.GetString(bytes, offset + 4, 4);
            var dataStart = offset + 8;
            switch (type)
            {
                case "IHDR":
                    probe.Width = Int(bytes, dataStart);
                    probe.Height = Int(bytes, dataStart + 4);
                    if (bytes[dataStart + 8] != 8 || bytes[dataStart + 9] != 0 || bytes[dataStart + 12] != 0)
                        throw new InvalidDataException("المتوقع رمادي ٨ بت بدون تداخل");
                    break;
                case "pHYs":
                    probe.HasPhys = true;
                    probe.PixelsPerMetreX = Int(bytes, dataStart);
                    probe.PixelsPerMetreY = Int(bytes, dataStart + 4);
                    probe.UnitSpecifier = bytes[dataStart + 8];
                    break;
                case "IDAT":
                    idat.Write(bytes, dataStart, length);
                    break;
            }

            offset = dataStart + length + 4;
        }

        idat.Position = 0;
        using var inflate = new ZLibStream(idat, CompressionMode.Decompress);
        var raw = new MemoryStream();
        inflate.CopyTo(raw);
        var filtered = raw.ToArray();

        var stride = probe.Width + 1;
        if (filtered.Length < stride * probe.Height) throw new InvalidDataException("البيانات أقصر من المقاس");
        probe.Pixels = Unfilter(filtered, probe.Width, probe.Height);
        return probe;
    }

    /// <summary>حدود الحبر (البكسل الأغمق من ١٢٨) بالمليمتر — من الـpHYs.</summary>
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
        var ppmX = PixelsPerMetreX > 0 ? PixelsPerMetreX : 23622;
        var ppmY = PixelsPerMetreY > 0 ? PixelsPerMetreY : 23622;
        return (minX * 1000.0 / ppmX, minY * 1000.0 / ppmY,
            (maxX - minX + 1) * 1000.0 / ppmX, (maxY - minY + 1) * 1000.0 / ppmY);
    }

    private static byte[] Unfilter(byte[] filtered, int width, int height)
    {
        var stride = width + 1;
        var result = new byte[width * height];
        var prior = new byte[width];
        for (var y = 0; y < height; y++)
        {
            var filter = filtered[y * stride];
            var row = new byte[width];
            Array.Copy(filtered, y * stride + 1, row, 0, width);
            for (var x = 0; x < width; x++)
            {
                int a = x > 0 ? row[x - 1] : 0;
                int b = prior[x];
                int c = x > 0 ? prior[x - 1] : 0;
                row[x] = filter switch
                {
                    0 => row[x],
                    1 => (byte)(row[x] + a),
                    2 => (byte)(row[x] + b),
                    3 => (byte)(row[x] + (a + b) / 2),
                    4 => (byte)(row[x] + Paeth(a, b, c)),
                    _ => throw new InvalidDataException($"فلتر غير معروف {filter}")
                };
            }

            Array.Copy(row, 0, result, y * width, width);
            prior = row;
        }

        return result;
    }

    private static int Paeth(int a, int b, int c)
    {
        var p = a + b - c;
        var pa = Math.Abs(p - a);
        var pb = Math.Abs(p - b);
        var pc = Math.Abs(p - c);
        if (pa <= pb && pa <= pc) return a;
        return pb <= pc ? b : c;
    }

    private static int Int(byte[] b, int offset) =>
        (b[offset] << 24) | (b[offset + 1] << 16) | (b[offset + 2] << 8) | b[offset + 3];
}
