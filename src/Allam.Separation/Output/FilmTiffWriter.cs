namespace Allam.Separation.Output;

/// <summary>
/// كاتب TIFF رمادي (٨ بت، PackBits) لفيلم واحد — بيحمل الـDPI في وسوم
/// XResolution/YResolution/ResolutionUnit، فمطبعة أو ريك بيقرا «الحجم الفعلي» صح.
/// السطور بتتكتب وهي بتتولّد (مفيش صورة كاملة في الذاكرة).
/// الترتيب: هيدر ← بيانات ← IFD في الآخر، عشان StripByteCounts يبقى معروف
/// والملف يتكتب مرة واحدة على القرص.
/// </summary>
public static class FilmTiffWriter
{
    private const int TagImageWidth = 256;
    private const int TagImageLength = 257;
    private const int TagBitsPerSample = 258;
    private const int TagCompression = 259;
    private const int TagPhotometric = 262;
    private const int TagStripOffsets = 273;
    private const int TagSamplesPerPixel = 277;
    private const int TagRowsPerStrip = 278;
    private const int TagStripByteCounts = 279;
    private const int TagXResolution = 282;
    private const int TagYResolution = 283;
    private const int TagPlanarConfig = 284;
    private const int TagResolutionUnit = 296;

    public static void Write(string path, int width, int height, double dpi, IEnumerable<byte[]> rows)
    {
        using var file = File.Create(path);
        var writer = new BinaryWriter(file);

        // هيدر: II = little endian، ٤٢ = TIFF، وعنوان الـIFD بيتكتب بعدين.
        writer.Write((byte)'I');
        writer.Write((byte)'I');
        writer.Write((ushort)42);
        writer.Write((uint)0);

        const long dataOffset = 8;
        long dataBytes = 0;
        var packBits = new PackBitsEncoder();
        var count = 0;
        foreach (var row in rows)
        {
            if (row.Length != width) throw new ArgumentException("عرض السطر مش مطابق");
            var encoded = packBits.Encode(row);
            writer.Write(encoded);
            dataBytes += encoded.Length;
            count++;
        }

        if (count != height) throw new InvalidOperationException("عدد السطور مش مطابق للارتفاع");

        var ifdOffset = file.Position;
        var entries = new List<(ushort Tag, ushort Type, uint Count, uint Value)>
        {
            (TagImageWidth, 4, 1, (uint)width),
            (TagImageLength, 4, 1, (uint)height),
            (TagBitsPerSample, 3, 1, 8),
            (TagCompression, 3, 1, 32773), // PackBits
            (TagPhotometric, 3, 1, 1),      // ٠ = أسود
            (TagStripOffsets, 4, 1, (uint)dataOffset),
            (TagSamplesPerPixel, 3, 1, 1),
            (TagRowsPerStrip, 4, 1, (uint)height),
            (TagStripByteCounts, 4, 1, (uint)dataBytes),
            (TagXResolution, 5, 1, 0),      // بيتحسب تحت (RATIONAL)
            (TagYResolution, 5, 1, 0),
            (TagPlanarConfig, 3, 1, 1),
            (TagResolutionUnit, 3, 1, 2),   // بوصة
        };
        entries.Sort((a, b) => a.Tag.CompareTo(b.Tag));

        // قيمتين RATIONAL (٨ بايت لكل واحدة) بيتكتبوا بعد الـIFD.
        var ifdSize = 2 + entries.Count * 12 + 4;
        var rationalOffset = (uint)(ifdOffset + ifdSize);
        var resolution = (uint)Math.Round(Math.Max(1, dpi));

        writer.Write((ushort)entries.Count);
        foreach (var (tag, type, entryCount, value) in entries)
        {
            writer.Write(tag);
            writer.Write(type);
            writer.Write(entryCount);
            if (tag == TagXResolution)
            {
                writer.Write(rationalOffset);
            }
            else if (tag == TagYResolution)
            {
                writer.Write(rationalOffset + 8);
            }
            else
            {
                writer.Write(value);
            }
        }

        writer.Write((uint)0); // مفيش IFD تاني
        writer.Write(resolution);
        writer.Write(1u);
        writer.Write(resolution);
        writer.Write(1u);
        writer.Flush();

        file.Position = 4;
        writer.Write((uint)ifdOffset);
        writer.Flush();
    }

    /// <summary>PackBits: التكرار ٣+ بيتكتب (٢٥٧−العدد) والباقي حرفي في كتل ≤١٢٨.</summary>
    private sealed class PackBitsEncoder
    {
        private readonly List<byte> _output = new(4096);

        public byte[] Encode(byte[] row)
        {
            _output.Clear();
            var i = 0;
            while (i < row.Length)
            {
                var run = 1;
                while (i + run < row.Length && run < 128 && row[i + run] == row[i]) run++;
                if (run >= 3)
                {
                    _output.Add((byte)(257 - run));
                    _output.Add(row[i]);
                    i += run;
                    continue;
                }

                var start = i;
                var literal = 0;
                while (i < row.Length && literal < 128)
                {
                    if (i + 2 < row.Length && row[i] == row[i + 1] && row[i] == row[i + 2]) break;
                    i++;
                    literal++;
                }

                if (literal == 0)
                {
                    literal = 1;
                    i = start + 1;
                }

                _output.Add((byte)(literal - 1));
                for (var k = 0; k < literal; k++) _output.Add(row[start + k]);
            }

            return _output.ToArray();
        }
    }
}
