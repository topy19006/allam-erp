using System.IO.Compression;
using System.Text;

namespace Allam.Separation.Output;

/// <summary>
/// كاتب PDF للأفلام (بند ٤٧): صفحة لكل فيلم بمقاس الورقة الحقيقي بالمليمتر،
/// والصورة جوّاها بكسل ببكسل — يعني «الحجم الفعلي» في أي ريك أو حوار طباعة
/// بيطلع مقاس الورقة بالظبط، من غير أي fit-to-page.
/// الصورة رمادي ٨ بت مضغوطة Flate، والسطور بتتكتب وهي بتتولد (مفيش صورة كاملة في الذاكرة).
/// </summary>
public sealed class FilmPdfWriter : IDisposable
{
    private const double PointsPerMm = 72.0 / 25.4;

    private readonly FileStream _file;
    private readonly Dictionary<int, long> _offsets = new();
    private readonly List<int> _pageObjects = new();
    private int _nextObject = 1;
    private int _catalogObject;
    private int _pagesObject;
    private bool _finished;

    public FilmPdfWriter(string path)
    {
        _file = File.Create(path);
        // %PDF-1.4 + تعليق بايتات عالية عشان الأدوات تعرف إنه ملف ثنائي.
        Write("%PDF-1.4\n");
        _file.Write(new byte[] { 0x25, 0xE2, 0xE3, 0xCF, 0xD3, 0x0A });
        // ١ = الكتالوج و٢ = فهرس الصفحات: أرقامهم محجوزة من الأول لأن كل صفحة بتشاور عليهم،
        // ومحتواهم بيتكتب في الآخر لما عدد الصفحات يبقى معروف.
        _catalogObject = _nextObject++;
        _pagesObject = _nextObject++;
    }

    public int PageCount => _pageObjects.Count;

    /// <summary>
    /// صفحة واحدة: ورقة بالمليمتر + صورة رمادية بنفس بكسل الفيلم (٠ = حبر أسود).
    /// </summary>
    public void AddPage(double sheetWidthMm, double sheetHeightMm, int imageWidth, int imageHeight,
        IEnumerable<byte[]> rows, string? title = null)
    {
        if (_finished) throw new InvalidOperationException("الملف اتقفل خلاص");

        var pageObject = _nextObject++;
        var contentObject = _nextObject++;
        var imageObject = _nextObject++;
        var lengthObject = _nextObject++;

        var widthPt = sheetWidthMm * PointsPerMm;
        var heightPt = sheetHeightMm * PointsPerMm;

        // 1) الصفحة: MediaBox بالمليمتر الحقيقي، ومحتواها بيحط الصورة على الصفحة كلها.
        BeginObject(pageObject);
        Write($"<< /Type /Page /Parent {_pagesObject} 0 R /MediaBox [0 0 {Num(widthPt)} {Num(heightPt)}] " +
              $"/Resources << /XObject << /Im0 {imageObject} 0 R >> >> /Contents {contentObject} 0 R >>\n");
        EndObject();

        // 2) المحتوى: cm بيحوّل وحدة الصورة لمقاس الصفحة بالظبط (w_pt × h_pt).
        var content = $"q\n{Num(widthPt)} 0 0 {Num(heightPt)} 0 0 cm\n/Im0 Do\nQ\n";
        BeginObject(contentObject);
        Write($"<< /Length {Encoding.ASCII.GetByteCount(content)} >>\nstream\n{content}endstream\n");
        EndObject();

        // 3) الصورة: الطول في object منفصل عشان نقدر نكتبها وهي بتتضغط.
        BeginObject(imageObject);
        Write($"<< /Type /XObject /Subtype /Image /Width {imageWidth} /Height {imageHeight} " +
              "/ColorSpace /DeviceGray /BitsPerComponent 8 /Filter /FlateDecode " +
              $"/Length {lengthObject} 0 R >>\nstream\n");
        var written = WriteFlate(rows, imageWidth, imageHeight);
        Write("\nendstream\n");
        EndObject();

        BeginObject(lengthObject);
        Write($"{written}\n");
        EndObject();

        _pageObjects.Add(pageObject);
    }

    public void Finish()
    {
        if (_finished) return;
        _finished = true;

        BeginObject(_pagesObject);
        var kids = string.Join(" ", _pageObjects.Select(p => $"{p} 0 R"));
        Write($"<< /Type /Pages /Count {_pageObjects.Count} /Kids [{kids}] >>\n");
        EndObject();

        BeginObject(_catalogObject);
        Write($"<< /Type /Catalog /Pages {_pagesObject} 0 R >>\n");
        EndObject();

        var xrefPosition = _file.Position;
        var total = _nextObject;
        Write($"xref\n0 {total}\n");
        Write("0000000000 65535 f \n");
        for (var obj = 1; obj < total; obj++)
            Write($"{(_offsets.TryGetValue(obj, out var off) ? off : 0):D10} 00000 n \n");
        Write($"trailer\n<< /Size {total} /Root {_catalogObject} 0 R >>\nstartxref\n{xrefPosition}\n%%EOF\n");
        _file.Flush();
    }

    public void Dispose()
    {
        if (!_finished) Finish();
        _file.Dispose();
    }

    private void BeginObject(int number)
    {
        _offsets[number] = _file.Position;
        Write($"{number} 0 obj\n");
    }

    private void EndObject() => Write("endobj\n");

    /// <summary>zlib (هيدر + Adler-32) زي ما PNG بيعمل — ده اللي FlateDecode بيستنى.</summary>
    private long WriteFlate(IEnumerable<byte[]> rows, int width, int height)
    {
        var start = _file.Position;
        _file.WriteByte(0x78);
        _file.WriteByte(0x9C);

        uint adlerA = 1, adlerB = 0;
        using (var deflate = new DeflateStream(_file, CompressionLevel.Optimal, true))
        {
            var count = 0;
            foreach (var row in rows)
            {
                if (row.Length != width) throw new ArgumentException("عرض السطر مش مطابق");
                for (var i = 0; i < row.Length; i++)
                {
                    adlerA = (adlerA + row[i]) % 65521;
                    adlerB = (adlerB + adlerA) % 65521;
                }

                deflate.Write(row, 0, row.Length);
                count++;
            }

            if (count != height) throw new InvalidOperationException("عدد السطور مش مطابق للارتفاع");
        }

        var adler = (adlerB << 16) | adlerA;
        _file.WriteByte((byte)(adler >> 24));
        _file.WriteByte((byte)(adler >> 16));
        _file.WriteByte((byte)(adler >> 8));
        _file.WriteByte((byte)adler);
        return _file.Position - start;
    }

    private void Write(string ascii)
    {
        var bytes = Encoding.ASCII.GetBytes(ascii);
        _file.Write(bytes, 0, bytes.Length);
    }

    private static string Num(double value) =>
        value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
}
