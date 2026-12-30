using System.IO.Compression;
using System.Text;
using SkiaSharp;

namespace AllamErp.Infrastructure.Reporting.Paper;

/// <summary>قطعة من التصميم جاهزة للطبع: بكسل مونوكروم + مقاسها الحقيقي بالسنتيمتر.</summary>
public sealed record ArtworkTile(byte[] Png, float WidthMm, float HeightMm, int Columns, int Rows,
    int Column, int Row, bool HasOverlapRight, bool HasOverlapBottom);

/// <summary>
/// صور التصميم للفيلم: عتبة مونوكروم صلبة (بكسل أسود أو أبيض بس — مفيش رمادي ومفيش anti-aliasing)،
/// وبتتخزّن PNG بعمق بت واحد (1-bit) زي ما الأفلام بتتصدّر للطباعة، وتقطيع ١:١ على مقاس الورق
/// من غير أي تصغير.
/// </summary>
public static class PaperArtwork
{
    /// <summary>عتبة الفيلم: كل بكسل أغمق من ٥٠٪ يبقى أسود، والفاتح يبقى أبيض.</summary>
    public const byte DefaultThreshold = 128;

    /// <summary>
    /// Nearest مقصود: الفيلم 1-bit أسود/أبيض، وأي تنعيم بيضيّع الحروف الرفيعة.
    /// </summary>
    private static readonly SKSamplingOptions FilmSampling = new(SKFilterMode.Nearest, SKMipmapMode.None);

    /// <summary>أقصى عرض بالبكسل بعد التقطيع — يحمي الذاكرة في التصاميم الكبيرة.</summary>
    private const int MaxTilePixels = 12_000;

    private static readonly uint[] CrcTable = BuildCrcTable();

    /// <summary>
    /// يقرأ ملف التصميم ويحوّله لبكسلات أسود/أبيض بعمق بت واحد. بيرجّع null لو الملف مش صورة مقروءة
    /// (PDF / AI / EPS) — ساعتها الفيلم بيطبع تنبيه بدل صورة فاضية.
    /// </summary>
    public static byte[]? Monochrome(byte[] source, byte threshold = DefaultThreshold)
    {
        using var bitmap = TryDecode(source);
        if (bitmap is null) return null;

        // بنفرد الشفافية على أبيض الأول (عشان الشفاف يبقى ورق مش أسود)، وبعدها عتبة صلبة.
        using var flat = new SKBitmap(bitmap.Width, bitmap.Height, SKColorType.Bgra8888, SKAlphaType.Opaque);
        using (var canvas = new SKCanvas(flat))
        {
            canvas.Clear(SKColors.White);
            using var paint = new SKPaint { Color = SKColors.White };
            using var image = SKImage.FromBitmap(bitmap);
            canvas.DrawImage(image, 0f, 0f, FilmSampling, paint);
        }

        var pixels = flat.Pixels;
        var width = flat.Width;
        return Png1Bit(width, flat.Height, (x, y) =>
        {
            var color = pixels[(y * width) + x];
            var luminance = (color.Red * 0.30f) + (color.Green * 0.59f) + (color.Blue * 0.11f);
            return luminance < threshold;
        });
    }

    /// <summary>
    /// بيقطّع التصميم لأجزاء بمقاس الطبع الحقيقي (١:١). الجزء بيتكرر بتداخل بالمليمتر،
    /// وكل جزء بيرجّع موضعه عشان الورقة تكتب «الجزء ١ من ٢» وعلامات الريجستري.
    /// </summary>
    public static IReadOnlyList<ArtworkTile> Tiles(byte[] monochromePng, float widthMm, float heightMm,
        float pageWidthMm, float pageHeightMm, float overlapMm)
    {
        using var bitmap = TryDecode(monochromePng);
        if (bitmap is null) return Array.Empty<ArtworkTile>();

        var mmPerPixelX = widthMm / bitmap.Width;
        var mmPerPixelY = heightMm / bitmap.Height;

        // كم بكسل يساوي عرض/ارتفاع الجزء، والتداخل بين الأجزاء.
        var tileWidthPx = Math.Min(bitmap.Width, Math.Max(1, (int)Math.Round(pageWidthMm / mmPerPixelX)));
        var tileHeightPx = Math.Min(bitmap.Height, Math.Max(1, (int)Math.Round(pageHeightMm / mmPerPixelY)));
        var overlapX = Math.Max(0, (int)Math.Round(overlapMm / mmPerPixelX));
        var overlapY = Math.Max(0, (int)Math.Round(overlapMm / mmPerPixelY));

        var stepX = Math.Max(1, tileWidthPx - overlapX);
        var stepY = Math.Max(1, tileHeightPx - overlapY);
        var columns = Math.Max(1, (int)Math.Ceiling((double)(bitmap.Width - overlapX) / stepX));
        var rows = Math.Max(1, (int)Math.Ceiling((double)(bitmap.Height - overlapY) / stepY));

        // SKImage مرة واحدة للصورة كلها — DrawImage هي الـAPI البديل لـDrawBitmap.
        using var sourceImage = SKImage.FromBitmap(bitmap);
        var tiles = new List<ArtworkTile>();
        for (var row = 0; row < rows; row++)
        {
            for (var column = 0; column < columns; column++)
            {
                var x = column * stepX;
                var y = row * stepY;
                var width = Math.Min(tileWidthPx, bitmap.Width - x);
                var height = Math.Min(tileHeightPx, bitmap.Height - y);
                if (width <= 0 || height <= 0) continue;

                using var tile = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque);
                using (var canvas = new SKCanvas(tile))
                {
                    canvas.Clear(SKColors.White);
                    canvas.DrawImage(sourceImage, new SKRect(x, y, x + width, y + height),
                        new SKRect(0, 0, width, height), FilmSampling);
                }

                // الجزء كمان بيتصدّر 1-bit — الفيلم بيفضل أسود/أبيض من الأول للآخر.
                var tilePixels = tile.Pixels;
                var bytes = Png1Bit(width, height, (px, py) => tilePixels[(py * width) + px].Red < 128);

                tiles.Add(new ArtworkTile(bytes, width * mmPerPixelX, height * mmPerPixelY,
                    columns, rows, column + 1, row + 1,
                    HasOverlapRight: column < columns - 1,
                    HasOverlapBottom: row < rows - 1));
            }
        }

        return tiles;
    }

    /// <summary>دقة الصورة الفعلية عند الطبع بالمقاس الحقيقي — بتتكتب على ورقة الفيلم.</summary>
    public static int EffectiveDpi(byte[] monochromePng, float widthMm)
    {
        using var bitmap = TryDecode(monochromePng);
        if (bitmap is null || widthMm <= 0) return 0;
        return (int)Math.Round(bitmap.Width / (widthMm / 25.4f));
    }

    /// <summary>هل الصورة فيها أي بكسل أسود؟ (عشان نتأكد إن الفيلم مش ورقة بيضاء).</summary>
    public static bool HasInk(byte[] monochromePng, out double coveragePercent)
    {
        coveragePercent = 0;
        using var bitmap = TryDecode(monochromePng);
        if (bitmap is null) return false;

        var pixels = bitmap.Pixels;
        var dark = 0;
        foreach (var color in pixels)
        {
            if (color.Red < 128) dark++;
        }

        var total = pixels.Length;

        coveragePercent = total == 0 ? 0 : dark * 100.0 / total;
        return dark > 0;
    }

    /// <summary>حماية من التصاميم الضخمة: هل أبعاد الصورة أكبر من الحد الآمن للتقطيع؟</summary>
    public static bool IsTooLarge(byte[] source)
    {
        using var bitmap = TryDecode(source);
        return bitmap is not null && (bitmap.Width > MaxTilePixels || bitmap.Height > MaxTilePixels);
    }

    /// <summary>
    /// خطوط حرف بس: الصورة تتصغّر لمقاس معقول، وكل بكسل على حافة مساحة الحبر يبقى أسود
    /// والباقي أبيض. الورقة دي للمراجعة (ورقة المحضر) مش للحرق، فتعبئة الشكل الكاملة
    /// بتشرب حبر على الفاضي — الخطوط بتورّي نفس الشكل بورقة أنضف.
    /// </summary>
    public static byte[]? Outline(byte[] source, int maxEdge = 900)
    {
        using var bitmap = TryDecode(source);
        if (bitmap is null) return null;

        if (maxEdge < 32) maxEdge = 32;
        var scale = Math.Min(1.0, maxEdge / (double)Math.Max(1, Math.Max(bitmap.Width, bitmap.Height)));
        var width = Math.Max(1, (int)Math.Round(bitmap.Width * scale));
        var height = Math.Max(1, (int)Math.Round(bitmap.Height * scale));

        // مساحة الحبر: أي بكسل أغمق من الورق (الأرضية الفاتحة بتتحسب حبر برضه).
        var ink = new bool[width * height];
        for (var y = 0; y < height; y++)
        {
            var sourceY = Math.Min(bitmap.Height - 1, (int)(y / scale));
            for (var x = 0; x < width; x++)
            {
                var sourceX = Math.Min(bitmap.Width - 1, (int)(x / scale));
                var color = bitmap.GetPixel(sourceX, sourceY);
                var luminance = (color.Red * 0.30f) + (color.Green * 0.59f) + (color.Blue * 0.11f);
                ink[y * width + x] = luminance < 232f;
            }
        }

        using var result = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque);
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var index = y * width + x;
                var edge = ink[index] && (
                    x == 0 || y == 0 || x == width - 1 || y == height - 1 ||
                    !ink[index - 1] || !ink[index + 1] ||
                    !ink[index - width] || !ink[index + width]);
                result.SetPixel(x, y, edge ? SKColors.Black : SKColors.White);
            }
        }

        using var image = SKImage.FromBitmap(result);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();
    }

    /// <summary>
    /// قراءة صورة بأمان: Skia بترمي استثناء لو الملف مش صورة معروفة (PDF / AI / EPS / ملف بايظ)،
    /// وإحنا عايزين null — الورقة ساعتها بتطبع تنبيه بدل ما الطبع كله يقع.
    /// </summary>
    private static SKBitmap? TryDecode(byte[] source)
    {
        if (source is not { Length: > 0 }) return null;
        try
        {
            return SKBitmap.Decode(source);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// PNG بعمق بت واحد: ٠ = أسود، ١ = أبيض — مفيش رمادي ولا شفافية في الملف نفسه.
    /// ده اللي بيخلي الفيلم 1-bit حقيقي وقت التصدير، مش صورة رمادية بتبان أسود.
    /// </summary>
    public static byte[] Png1Bit(int width, int height, Func<int, int, bool> isBlack)
    {
        var stride = (width + 7) / 8;
        var raw = new byte[(stride + 1) * height];
        for (var y = 0; y < height; y++)
        {
            var row = y * (stride + 1);
            raw[row] = 0; // فلتر السطر: مفيش
            for (var i = 0; i < stride; i++) raw[row + 1 + i] = 0xFF; // أبيض، والبِتّات الزايدة كمان
            for (var x = 0; x < width; x++)
            {
                if (isBlack(x, y)) raw[row + 1 + (x >> 3)] &= (byte)~(0x80 >> (x & 7));
            }
        }

        byte[] compressed;
        using (var buffer = new MemoryStream())
        {
            using (var zlib = new ZLibStream(buffer, CompressionLevel.Optimal, leaveOpen: true))
                zlib.Write(raw, 0, raw.Length);
            compressed = buffer.ToArray();
        }

        using var png = new MemoryStream();
        png.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });

        var header = new byte[13];
        WriteBigEndian(header, 0, width);
        WriteBigEndian(header, 4, height);
        header[8] = 1;  // عمق البت
        header[9] = 0;  // رمادي — مش ألوان
        header[10] = 0; // ضغط zlib
        header[11] = 0; // فلترة
        header[12] = 0; // مش متشابك

        WriteChunk(png, "IHDR", header);
        WriteChunk(png, "IDAT", compressed);
        WriteChunk(png, "IEND", Array.Empty<byte>());
        return png.ToArray();
    }

    /// <summary>هل الملف PNG بعمق بت واحد ورمادي (فيلم حقيقي)؟</summary>
    public static bool IsOneBit(byte[] png, out int bitDepth)
    {
        bitDepth = 0;
        if (png.Length < 26) return false;
        if (png[0] != 0x89 || png[1] != 0x50 || png[2] != 0x4E || png[3] != 0x47) return false;
        bitDepth = png[24];
        return bitDepth == 1 && png[25] == 0;
    }

    private static void WriteBigEndian(byte[] target, int offset, int value)
    {
        target[offset] = (byte)(value >> 24);
        target[offset + 1] = (byte)(value >> 16);
        target[offset + 2] = (byte)(value >> 8);
        target[offset + 3] = (byte)value;
    }

    private static void WriteChunk(Stream stream, string type, byte[] data)
    {
        var length = new byte[4];
        WriteBigEndian(length, 0, data.Length);
        stream.Write(length);

        var typeBytes = Encoding.ASCII.GetBytes(type);
        stream.Write(typeBytes);
        stream.Write(data);

        var crc = new byte[4];
        WriteBigEndian(crc, 0, unchecked((int)Crc32(typeBytes, data)));
        stream.Write(crc);
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[n] = c;
        }

        return table;
    }

    private static uint Crc32(byte[] first, byte[] second)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in first) crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        foreach (var b in second) crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return crc ^ 0xFFFFFFFFu;
    }
}
