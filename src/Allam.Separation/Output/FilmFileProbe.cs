using System.Globalization;
using System.Text;

namespace Allam.Separation.Output;

/// <summary>
/// بيقرا مقاس الفيلم من الملف المكتوب نفسه — مش من إعدادات التشغيل.
/// PNG: عرض/طول الـIHDR والـDPI من pHYs. TIFF: الوسوم 256/257 والـ282/283 مع 296.
/// PDF: الـMediaBox بالمليمتر (الـPDF مالوش DPI، مقاس الصفحة هو المقاس الفعلي).
/// </summary>
public static class FilmFileProbe
{
    public sealed record Probe(
        int WidthPx,
        int HeightPx,
        double? DpiX,
        double? DpiY,
        double? SheetWidthMm,
        double? SheetHeightMm,
        string Source);

    public static Probe ReadPng(string path)
    {
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length < 8 || bytes[0] != 0x89 || bytes[1] != 0x50)
            throw new InvalidDataException("مش PNG");

        var width = 0;
        var height = 0;
        double? dpiX = null;
        double? dpiY = null;
        var offset = 8;
        while (offset + 8 <= bytes.Length)
        {
            var length = (bytes[offset] << 24) | (bytes[offset + 1] << 16) | (bytes[offset + 2] << 8) | bytes[offset + 3];
            var type = Encoding.ASCII.GetString(bytes, offset + 4, 4);
            var data = offset + 8;
            if (type == "IHDR")
            {
                width = Int(bytes, data);
                height = Int(bytes, data + 4);
            }
            else if (type == "pHYs" && length >= 9 && bytes[data + 8] == 1)
            {
                // وحدة ١ = متر. البكسل/متر × ٠٫٠٢٥٤ = DPI.
                dpiX = Int(bytes, data) * 0.0254;
                dpiY = Int(bytes, data + 4) * 0.0254;
            }

            if (type == "IEND") break;
            offset = data + length + 4;
        }

        if (width <= 0 || height <= 0) throw new InvalidDataException("مفيش مقاس في IHDR");
        return new Probe(width, height, dpiX, dpiY, null, null, "PNG IHDR/pHYs");
    }

    public static Probe ReadTiff(string path)
    {
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length < 8 || bytes[0] != (byte)'I' || bytes[1] != (byte)'I' || bytes[2] != 42)
            throw new InvalidDataException("مش TIFF صغير-إنديان");

        var ifdOffset = (int)UInt(bytes, 4);
        var entries = UShort(bytes, ifdOffset);
        int width = 0, height = 0;
        double? dpiX = null;
        double? dpiY = null;
        var unit = 2; // بوصة افتراضيًا لو الوسم مش موجود (حسب مواصفة TIFF)
        var hasResolutionTag = false;
        for (var i = 0; i < entries; i++)
        {
            var at = ifdOffset + 2 + i * 12;
            var tag = UShort(bytes, at);
            var value = (int)UInt(bytes, at + 8);
            switch (tag)
            {
                case 256: width = value; break;
                case 257: height = value; break;
                case 282: dpiX = Rational(bytes, value); hasResolutionTag = true; break;
                case 283: dpiY = Rational(bytes, value); hasResolutionTag = true; break;
                case 296: unit = UShort(bytes, at + 8); break;
            }
        }

        if (width <= 0 || height <= 0) throw new InvalidDataException("مفيش مقاس في وسوم TIFF");
        if (!hasResolutionTag) return new Probe(width, height, null, null, null, null, "TIFF من غير وسوم 282/283");
        // وحدة ٣ = سنتيمتر. بنحوّل للبوصة.
        if (unit == 3)
        {
            if (dpiX is not null) dpiX *= 2.54;
            if (dpiY is not null) dpiY *= 2.54;
        }

        return new Probe(width, height, dpiX, dpiY, null, null, "TIFF tags 282/283/296");
    }

    public static Probe ReadPdf(string path)
    {
        var text = Encoding.Latin1.GetString(File.ReadAllBytes(path));
        var at = text.IndexOf("/MediaBox [", StringComparison.Ordinal);
        if (at < 0) throw new InvalidDataException("مفيش MediaBox في الـPDF");
        var close = text.IndexOf(']', at);
        if (close < 0) throw new InvalidDataException("MediaBox مقطوع");
        var parts = text[(at + "/MediaBox [".Length)..close]
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 4) throw new InvalidDataException("MediaBox مش 4 أرقام");
        var w = double.Parse(parts[2], CultureInfo.InvariantCulture);
        var h = double.Parse(parts[3], CultureInfo.InvariantCulture);
        // الـPDF بوينت (١/٧٢ بوصة) — بنحوّل لمليمتر.
        return new Probe(0, 0, null, null, w * 25.4 / 72.0, h * 25.4 / 72.0, "PDF MediaBox (pt→mm)");
    }

    private static int Int(byte[] b, int at) => (b[at] << 24) | (b[at + 1] << 16) | (b[at + 2] << 8) | b[at + 3];
    private static ushort UShort(byte[] b, int at) => (ushort)(b[at] | (b[at + 1] << 8));
    private static uint UInt(byte[] b, int at) => (uint)(b[at] | (b[at + 1] << 8) | (b[at + 2] << 16) | (b[at + 3] << 24));

    private static double Rational(byte[] b, int at)
    {
        var numerator = UInt(b, at);
        var denominator = UInt(b, at + 4);
        return denominator == 0 ? 0 : (double)numerator / denominator;
    }
}
