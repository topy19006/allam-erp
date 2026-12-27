using System.IO.Compression;

namespace Allam.Separation.Output;

/// <summary>
/// كاتب PNG رمادي (٨ بت) بيكتب سطر بسطر: مفيش صورة كاملة في الذاكرة.
/// الفيلم أبيض وأسود، فالرمادي كفاية وبيوفر ٤ أضعاف الذاكرة مقارنة بـBGRA.
/// </summary>
public static class PngGrayWriter
{
    private static readonly uint[] CrcTable = BuildCrcTable();
    private const int MaxIdatChunk = 64 * 1024;

    /// <summary>
    /// بيكتب الفيلم PNG رمادي. <paramref name="dpi"/> بيتكتب في pHYs بالبكسل/المتر،
    /// من غيره أي برنامج طباعة بيقرا الملف ٧٢ أو ٩٦ DPI و«الحجم الفعلي» بيطلع غلط.
    /// </summary>
    public static void Write(string path, int width, int height, double dpi, IEnumerable<byte[]> rows)
    {
        using var file = File.Create(path);
        file.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });

        var ihdr = new byte[13];
        WriteInt(ihdr, 0, width);
        WriteInt(ihdr, 4, height);
        ihdr[8] = 8;   // عمق ٨ بت
        ihdr[9] = 0;   // رمادي
        ihdr[10] = 0;  // ضغط
        ihdr[11] = 0;  // فلتر
        ihdr[12] = 0;  // بدون تداخل
        WriteChunk(file, "IHDR", ihdr);

        // pHYs: بكسلات/متر + وحدة ١ (متر). ٦٠٠ DPI = ٢٣٦٢٢ بكسل/متر.
        var phys = new byte[9];
        var ppm = PixelsPerMetre(dpi);
        WriteInt(phys, 0, ppm);
        WriteInt(phys, 4, ppm);
        phys[8] = 1;
        WriteChunk(file, "pHYs", phys);

        var compressed = new MemoryStream();
        // PNG محتاج zlib مش deflate خام: هيدر ٢ بايت + Adler-32 في الآخر.
        compressed.WriteByte(0x78);
        compressed.WriteByte(0x9C);
        uint adlerA = 1, adlerB = 0;
        void Track(byte[] data, int count)
        {
            for (var i = 0; i < count; i++)
            {
                adlerA = (adlerA + data[i]) % 65521;
                adlerB = (adlerB + adlerA) % 65521;
            }
        }

        // Fastest بدل Optimal: الفيلم الرمادي بيتضغط بنسبة كويسة على أي حال، والفرق في
        // الوقت على ٦٠٠٠×٦٠٠٠ بيفرق ثواني — والملف الأكبر شوية مش مشكلة على المكبس.
        using (var deflate = new DeflateStream(compressed, CompressionLevel.Fastest, true))
        {
            var filtered = new byte[width + 1];
            var rowCount = 0;
            foreach (var row in rows)
            {
                if (row.Length != width) throw new ArgumentException("عرض السطر مش مطابق");
                filtered[0] = 0; // فلتر بلا تعديل
                Buffer.BlockCopy(row, 0, filtered, 1, width);
                Track(filtered, filtered.Length);
                deflate.Write(filtered, 0, filtered.Length);
                rowCount++;
            }

            if (rowCount != height) throw new InvalidOperationException("عدد السطور مش مطابق للارتفاع");
        }

        var adler = (adlerB << 16) | adlerA;
        compressed.WriteByte((byte)(adler >> 24));
        compressed.WriteByte((byte)(adler >> 16));
        compressed.WriteByte((byte)(adler >> 8));
        compressed.WriteByte((byte)adler);

        var data = compressed.ToArray();
        for (var offset = 0; offset < data.Length; offset += MaxIdatChunk)
        {
            var size = Math.Min(MaxIdatChunk, data.Length - offset);
            var chunk = new byte[size];
            Buffer.BlockCopy(data, offset, chunk, 0, size);
            WriteChunk(file, "IDAT", chunk);
        }

        WriteChunk(file, "IEND", Array.Empty<byte>());
    }

    /// <summary>البكسل في المتر لـpHYs — dpi / 0.0254 (٦٠٠ ← ٢٣٦٢٢).</summary>
    public static int PixelsPerMetre(double dpi) => (int)Math.Round(Math.Max(1, dpi) / 0.0254);

    private static void WriteChunk(Stream stream, string type, byte[] data)
    {
        var header = new byte[4];
        WriteInt(header, 0, data.Length);
        stream.Write(header);

        var typeBytes = new byte[4];
        for (var i = 0; i < 4; i++) typeBytes[i] = (byte)type[i];
        stream.Write(typeBytes);
        stream.Write(data);

        var crc = Crc(typeBytes, 0xFFFFFFFFu);
        crc = Crc(data, crc) ^ 0xFFFFFFFFu;
        var crcBytes = new byte[4];
        WriteInt(crcBytes, 0, (int)crc);
        stream.Write(crcBytes);
    }

    private static uint Crc(byte[] data, uint crc)
    {
        foreach (var b in data) crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return crc;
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

    private static void WriteInt(byte[] target, int offset, int value)
    {
        target[offset] = (byte)(value >> 24);
        target[offset + 1] = (byte)(value >> 16);
        target[offset + 2] = (byte)(value >> 8);
        target[offset + 3] = (byte)value;
    }
}
