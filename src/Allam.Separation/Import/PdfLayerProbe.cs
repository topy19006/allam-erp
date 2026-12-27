using System.Text;

namespace Allam.Separation.Import;

/// <summary>
/// فحص طبقات PDF/إليستريتور: بيدوّر على مجموعات المحتوى الاختيارية (OCG) اللي
/// إليستريتور بيحفظها بخيار «Create Acrobat Layers»، ويرجّع أسماءها.
/// الأسماء بسيطة (قاموس الطبقة نص عادي في الملف) — إنما محتوى كل طبقة لوحده
/// محتاج قارئ PDF كامل، فده مش بندلّه هنا.
/// </summary>
public static class PdfLayerProbe
{
    public sealed record PdfLayers(bool IsPdf, bool HasLayers, IReadOnlyList<string> Names, string Note);

    public static PdfLayers Probe(string path)
    {
        if (!File.Exists(path))
            return new PdfLayers(false, false, Array.Empty<string>(), "الملف مش موجود.");

        var bytes = File.ReadAllBytes(path);
        var isPdf = bytes.Length > 4 && bytes[0] == '%' && bytes[1] == 'P' && bytes[2] == 'D' && bytes[3] == 'F';
        if (!isPdf)
            return new PdfLayers(false, false, Array.Empty<string>(), "الملف مش PDF.");

        var names = new List<string>();
        var text = Encoding.Latin1.GetString(bytes);
        var index = 0;
        while (true)
        {
            var typeAt = text.IndexOf("/Type", index, StringComparison.Ordinal);
            if (typeAt < 0) break;
            index = typeAt + 5;
            // قاموس الطبقة: /Type /OCG وبعده /Name
            var afterType = SkipWhitespace(text, index);
            if (!text.AsSpan(afterType).StartsWith("/OCG")) continue;
            var nameAt = text.IndexOf("/Name", afterType, StringComparison.Ordinal);
            if (nameAt < 0) continue;
            var valueAt = SkipWhitespace(text, nameAt + 5);
            if (valueAt >= text.Length) continue;
            if (text[valueAt] == '(')
            {
                var close = text.IndexOf(')', valueAt + 1);
                if (close < 0) continue;
                names.Add(DecodePdfText(text[(valueAt + 1)..close]));
            }
            else if (text[valueAt] == '<')
            {
                var close = text.IndexOf('>', valueAt + 1);
                if (close < 0) continue;
                names.Add(DecodeHex(text[(valueAt + 1)..close]));
            }
        }

        names = names.Where(n => !string.IsNullOrWhiteSpace(n)).Distinct().ToList();
        var note = names.Count > 0
            ? $"الملف فيه {names.Count} طبقة: {string.Join("، ", names)} — بس محتوى كل طبقة مش مقروء هنا."
            : "الملف مش مقروء بطبقات.";
        return new PdfLayers(true, names.Count > 0, names, note);
    }

    /// <summary>ملف PDF تجريبي فيه طبقتين (OCG) — بيستخدمه الالتقاط والاختبارات.</summary>
    public static string WriteDemo(string path)
    {
        var objects = new[]
        {
            "<< /Type /Catalog /Pages 2 0 R /OCProperties << /OCGs [4 0 R 5 0 R] /D << /Order [4 0 R 5 0 R] >> >> >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Contents 6 0 R /Resources << >> >>",
            "<< /Type /OCG /Name (أحمر) >>",
            "<< /Type /OCG /Name (أزرق) >>",
        };
        var content = "/OC /OC1 BDC 1 0 0 rg 10 10 80 80 re f EMC /OC /OC2 BDC 0 0 1 rg 100 100 80 80 re f EMC";
        var stream = $"<< /Length {content.Length} >>\nstream\n{content}\nendstream";
        var all = objects.Append(stream).ToArray();

        using var output = new MemoryStream();
        void Write(string text)
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            output.Write(bytes, 0, bytes.Length);
        }

        Write("%PDF-1.5\n");
        var offsets = new List<long>();
        for (var i = 0; i < all.Length; i++)
        {
            offsets.Add(output.Position);
            Write($"{i + 1} 0 obj\n{all[i]}\nendobj\n");
        }

        var xref = output.Position;
        Write($"xref\n0 {all.Length + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets) Write($"{offset:0000000000} 00000 n \n");
        Write($"trailer\n<< /Size {all.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        File.WriteAllBytes(path, output.ToArray());
        return path;
    }

    private static int SkipWhitespace(string text, int index)
    {
        while (index < text.Length && char.IsWhiteSpace(text[index])) index++;
        return index;
    }

    private static string DecodePdfText(string raw)
    {
        // نص PDF ممكن يبقى UTF-16BE (بيبدأ بـFEFF) أو UTF-8 أو ASCII.
        if (raw.Length >= 2 && raw[0] == '\u00fe' && raw[1] == '\u00ff')
            return Encoding.BigEndianUnicode.GetString(Encoding.Latin1.GetBytes(raw[2..]));
        if (raw.Any(c => c > 0x7F))
        {
            // بايتات UTF-8 اتقرت كـLatin1 — بنرجّعها بايتات وبنفكّها UTF-8.
            var decoded = Encoding.UTF8.GetString(Encoding.Latin1.GetBytes(raw));
            if (!decoded.Contains('\uFFFD')) return decoded;
        }

        return raw;
    }

    private static string DecodeHex(string hex)
    {
        var clean = new string(hex.Where(c => Uri.IsHexDigit(c)).ToArray());
        if (clean.Length < 4) return string.Empty;
        var bytes = new byte[clean.Length / 2];
        for (var i = 0; i < bytes.Length; i++)
            bytes[i] = Convert.ToByte(clean.Substring(i * 2, 2), 16);
        // FEFF = UTF-16BE
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        return Encoding.Latin1.GetString(bytes);
    }
}
