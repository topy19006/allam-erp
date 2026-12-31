using System.IO.Compression;
using System.Text;

namespace AllamErp.InvoiceBench;

/// <summary>
/// فحص ملف PDF من الملف نفسه: عدد الصفحات ومقاس كل صفحة من الـMediaBox.
/// الفحص من الملف مش من الخطة اللي في الذاكرة — عشان أي قياس يبقى على الورق اللي اطبع فعلًا.
/// </summary>
public static class PdfProbe
{
    public sealed record Page(double WidthMm, double HeightMm);

    public static (int Pages, List<Page> Sizes) Read(string path)
    {
        var text = Encoding.Latin1.GetString(File.ReadAllBytes(path));
        var sizes = new List<Page>();
        var index = 0;
        while (true)
        {
            var at = text.IndexOf("/MediaBox [", index, StringComparison.Ordinal);
            if (at < 0) break;
            var close = text.IndexOf(']', at);
            if (close < 0) break;
            var parts = text[(at + "/MediaBox [".Length)..close]
                .Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 4 &&
                double.TryParse(parts[2], System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var w) &&
                double.TryParse(parts[3], System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var h))
                sizes.Add(new Page(w * 25.4 / 72.0, h * 25.4 / 72.0));
            index = close;
        }

        return (sizes.Count, sizes);
    }
}

/// <summary>
/// قارئ PNG صغير: المقاس والقنوات والبكسلات. بيفك ضغط الـIDAT ويفك فلاتر الصفوف،
/// فالتقدير بيرجع من البكسلات اللي اتطبعت فعلًا مش من التصميم.
/// </summary>
public sealed class PngImage
{
    public int Width { get; private set; }
    public int Height { get; private set; }
    /// <summary>عدد قنوات اللون: ١ رمادي، ٣ RGB، ٤ RGBA.</summary>
    public int Channels { get; private set; }
    public byte[] Pixels { get; private set; } = Array.Empty<byte>();

    public static PngImage Read(byte[] bytes)
    {
        if (bytes.Length < 8 || bytes[0] != 0x89 || bytes[1] != 0x50) throw new InvalidDataException("مش PNG");
        var image = new PngImage();
        var idat = new MemoryStream();
        var offset = 8;
        while (offset + 8 <= bytes.Length)
        {
            var length = (bytes[offset] << 24) | (bytes[offset + 1] << 16) | (bytes[offset + 2] << 8) | bytes[offset + 3];
            var type = Encoding.ASCII.GetString(bytes, offset + 4, 4);
            var dataStart = offset + 8;
            if (type == "IHDR")
            {
                image.Width = Int(bytes, dataStart);
                image.Height = Int(bytes, dataStart + 4);
                var depth = bytes[dataStart + 8];
                var colorType = bytes[dataStart + 9];
                if (depth != 8) throw new InvalidDataException($"عمق لون غير مدعوم {depth}");
                image.Channels = colorType switch
                {
                    0 => 1,
                    2 => 3,
                    4 => 2,
                    6 => 4,
                    _ => throw new InvalidDataException($"نوع لون غير مدعوم {colorType}")
                };
            }
            else if (type == "IDAT") idat.Write(bytes, dataStart, length);

            offset = dataStart + length + 4;
        }

        idat.Position = 0;
        using var inflate = new ZLibStream(idat, CompressionMode.Decompress);
        var raw = new MemoryStream();
        inflate.CopyTo(raw);
        image.Pixels = Unfilter(raw.ToArray(), image.Width, image.Height, image.Channels);
        return image;
    }

    /// <summary>نسبة البكسلات اللي فيها حبر (أغمق من ٢٤٠) — مقياس استهلاك الحبر.</summary>
    public double InkFraction(byte threshold = 240)
    {
        long ink = 0;
        for (var i = 0; i < Pixels.Length; i += Channels)
        {
            int r = Pixels[i], g = Channels >= 3 ? Pixels[i + 1] : r, b = Channels >= 3 ? Pixels[i + 2] : r;
            if ((r + g + b) / 3 < threshold) ink++;
        }

        return Width * Height == 0 ? 0 : ink / (double)(Width * Height);
    }

    /// <summary>عدد البكسلات الملوّنة (فرق قنوات أكبر من ١٢) — لازم يبقى صفر في طباعة أسود فقط.</summary>
    public long ColorPixels(int tolerance = 12)
    {
        if (Channels < 3) return 0;
        long colored = 0;
        for (var i = 0; i < Pixels.Length; i += Channels)
        {
            int r = Pixels[i], g = Pixels[i + 1], b = Pixels[i + 2];
            var max = Math.Max(r, Math.Max(g, b));
            var min = Math.Min(r, Math.Min(g, b));
            if (max - min > tolerance) colored++;
        }

        return colored;
    }

    private static byte[] Unfilter(byte[] filtered, int width, int height, int channels)
    {
        var stride = width * channels + 1;
        var result = new byte[width * height * channels];
        var prior = new byte[width * channels];
        for (var y = 0; y < height; y++)
        {
            var filter = filtered[y * stride];
            var row = new byte[width * channels];
            Array.Copy(filtered, y * stride + 1, row, 0, row.Length);
            for (var x = 0; x < row.Length; x++)
            {
                int a = x >= channels ? row[x - channels] : 0;
                int b = prior[x];
                int c = x >= channels ? prior[x - channels] : 0;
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

            Array.Copy(row, 0, result, y * width * channels, row.Length);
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
