using System.Globalization;
using System.Text;
using AllamErp.Shared;

namespace AllamErp.Infrastructure.Services;

/// <summary>
/// قراءة وكتابة CSV بالعربي من غير ما الأرقام أو الحروف تتلخبط:
/// - الكتابة UTF-8 مع BOM: من غير BOM إكسل بيفتح الملف بترميز النظام فيطلع العربي رموز.
/// - الفواصل والأسطر زي ما إكسل بيتوقعها (CRLF)، والاقتباس لما الخلية فيها فاصلة أو سطر.
/// - القراءة بتفهم الأرقام العربية-الهندية (٠١٢٣) والفارسية (۰۱۲۳)، والفاصلة العشرية العربية «٫»،
///   والفواصل الألفية، والأرقام السالبة بين قوسين — كل دي كانت بتتقرأ صفر في الاستيراد.
/// </summary>
public static class CsvCodec
{
    /// <summary>BOM — لازم أول بايت في الملف عشان إكسل يفتحه UTF-8.</summary>
    public static readonly byte[] Bom = { 0xEF, 0xBB, 0xBF };

    public static readonly Encoding Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);

    /// <summary>بيكتب ملف CSV كامل: عناوين + صفوف، كل خلية بتتقتبس لو محتاجة.</summary>
    public static async Task WriteAsync(string path, IReadOnlyList<string> headers,
        IEnumerable<IReadOnlyList<string>> rows, CancellationToken cancellationToken = default)
    {
        await using var stream = new FileStream(path, FileMode.Create, FileAccess.Write);
        await stream.WriteAsync(Bom, cancellationToken);
        await using var writer = new StreamWriter(stream, new UTF8Encoding(false));

        await writer.WriteAsync(string.Join(",", headers.Select(Escape)));
        await writer.WriteAsync("\r\n");

        foreach (var row in rows)
        {
            await writer.WriteAsync(string.Join(",", row.Select(Escape)));
            await writer.WriteAsync("\r\n");
        }
    }

    /// <summary>خلية واحدة: الاقتباس لو فيها فاصلة أو علامة تنصيص أو سطر جديد.</summary>
    public static string Escape(string? value)
    {
        var text = StripBidiMarks(value);
        if (text.IndexOfAny(new[] { ',', '"', '\r', '\n' }) < 0) return text;
        return "\"" + text.Replace("\"", "\"\"") + "\"";
    }

    /// <summary>
    /// بيشيل علامات الاتجاه المخفية (U+200E/U+200F وعلامات العزل U+202A–U+202E وU+2066–U+2069).
    /// صيغة التاريخ العربية-المصرية (d/M/yyyy) بتحقن U+200F بين اليوم والشهر والسنة، فالنص بيبان
    /// متساوي وهو مش متساوي — وده بيكسر أي مقارنة نصية وبيلخبط إكسل وأي أداة بتقرا الملف.
    /// <para>
    /// <b>نسخة مشتركة — لو فيه <c>BidiText.Clean</c> في <c>AllamErp.Shared</c>، استخدمها وشيل دي.</b>
    /// الدالة مكرّرة في أكتر من مشروع، والتكرار معناه إن واحدة هتتعدّل والتانية لأ.
    /// </para>
    /// </summary>
    public static string StripBidiMarks(string? value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;

        var clean = new StringBuilder(value.Length);
        foreach (var c in value)
        {
            if (c is '\u200E' or '\u200F' or '\u202A' or '\u202B' or '\u202C' or '\u202D' or '\u202E'
                or '\u2066' or '\u2067' or '\u2068' or '\u2069') continue;
            clean.Append(c);
        }

        return clean.ToString();
    }

    /// <summary>
    /// قراءة الملف لصفوف نصية. بيدعم علامة التنصيص، الأسطر اللي جوه خلية،
    /// وBOM في أول الملف، والفاصل «,» أو «;» أو tab حسب أول سطر.
    /// </summary>
    public static async Task<List<string[]>> ReadAsync(string path, CancellationToken cancellationToken = default)
    {
        var text = await File.ReadAllTextAsync(path, Encoding.UTF8, cancellationToken);
        return Parse(text);
    }

    public static List<string[]> Parse(string text)
    {
        if (text.Length > 0 && text[0] == '\uFEFF') text = text[1..];

        var delimiter = DetectDelimiter(text);
        var rows = new List<string[]>();
        var row = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;

        for (var index = 0; index < text.Length; index++)
        {
            var ch = text[index];

            if (quoted)
            {
                if (ch == '"')
                {
                    if (index + 1 < text.Length && text[index + 1] == '"')
                    {
                        cell.Append('"');
                        index++;
                    }
                    else
                    {
                        quoted = false;
                    }
                }
                else
                {
                    cell.Append(ch);
                }

                continue;
            }

            if (ch == '"' && cell.Length == 0)
            {
                quoted = true;
                continue;
            }

            if (ch == delimiter)
            {
                row.Add(cell.ToString());
                cell.Clear();
                continue;
            }

            if (ch is '\r' or '\n')
            {
                if (ch == '\r' && index + 1 < text.Length && text[index + 1] == '\n') index++;
                row.Add(cell.ToString());
                cell.Clear();
                if (row.Any(v => !string.IsNullOrWhiteSpace(v))) rows.Add(row.ToArray());
                row = new List<string>();
                continue;
            }

            cell.Append(ch);
        }

        if (cell.Length > 0 || row.Count > 0)
        {
            row.Add(cell.ToString());
            if (row.Any(v => !string.IsNullOrWhiteSpace(v))) rows.Add(row.ToArray());
        }

        return rows;
    }

    private static char DetectDelimiter(string text)
    {
        var line = text.Split('\n').FirstOrDefault(l => !string.IsNullOrWhiteSpace(l)) ?? string.Empty;
        var commas = line.Count(c => c == ',');
        var semicolons = line.Count(c => c == ';');
        var tabs = line.Count(c => c == '\t');
        if (tabs > commas && tabs > semicolons) return '\t';
        return semicolons > commas ? ';' : ',';
    }

    /// <summary>
    /// بيحوّل الأرقام العربية-الهندية والفارسية لأرقام عادية، والفاصلة العشرية العربية لنقطة.
    /// </summary>
    public static string NormalizeDigits(string? text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;

        var builder = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            builder.Append(ch switch
            {
                >= '\u0660' and <= '\u0669' => (char)('0' + (ch - '\u0660')),   // ٠١٢٣٤٥٦٧٨٩
                >= '\u06F0' and <= '\u06F9' => (char)('0' + (ch - '\u06F0')),   // ۰۱۲۳۴۵۶۷۸۹
                '\u066B' => '.',                                                // ٫ الفاصلة العشرية العربية
                '\u066C' => ',',                                                // ٬ الفاصلة الألفية العربية
                '\u00A0' => ' ',                                                // مسافة غير فاصلة
                '\u200F' or '\u200E' => '\0',                                   // علامات الاتجاه
                _ => ch
            });
        }

        return builder.Replace("\0", string.Empty).ToString();
    }

    /// <summary>
    /// رقم من خلية CSV: بيتقبل العربي والإنجليزي، الفاصلة الألفية، والسالبة بين قوسين.
    /// بيرجّع false لو الخلية فيها حاجة مش رقم — الاستيراد بيبلّغ عنها بدل ما يحطها صفر.
    ///
    /// التحليل نفسه مش هنا: الأرقام العربية والأقواس وحروف العزل بقت في
    /// <see cref="ArabicInput.TryNumber"/> (١ يناير ٢٠٢٧) — كان في تلات نسخ من نفس المنطق
    /// والفرق بينهم هو اللي خلّى «(8,352.50)» تتحوّل رقم في الـCSV ونص في إكسل.
    /// اللي فاضل هنا حاجة واحدة خاصة بالـCSV ومش موجودة في المشترك: الخلية الأوروبية
    /// «1.234,50» — الفاصل اللي على اليمين هو العشري.
    /// </summary>
    public static bool TryParseDecimal(string? text, out decimal value)
    {
        value = 0m;
        var normalized = NormalizeDigits(text).Trim();
        if (normalized.Length == 0) return true;   // فاضي = صفر (اختياري في القوالب)

        var resolved = ResolveDecimalSeparator(normalized);
        if (ArabicInput.TryNumber(resolved, out value)) return true;

        // آخر محاولة: ثقافة الجهاز (لو المستخدم كتب بفواصل غريبة)
        return decimal.TryParse(resolved, NumberStyles.Number, CultureInfo.CurrentCulture, out value);
    }

    /// <summary>
    /// الفاصل اللي على اليمين هو العشري: «1.234,50» أوروبي و«1,234.50» إنجليزي،
    /// وفاصلة واحدة وبعدها رقمين أو أقل = عشرية عربية «1234,50».
    /// </summary>
    private static string ResolveDecimalSeparator(string normalized)
    {
        var lastComma = normalized.LastIndexOf(',');
        var lastDot = normalized.LastIndexOf('.');
        if (lastComma >= 0 && lastDot >= 0)
        {
            return lastComma > lastDot
                ? normalized.Replace(".", string.Empty).Replace(',', '.')
                : normalized.Replace(",", string.Empty);
        }

        if (lastComma >= 0)
        {
            var parts = normalized.Split(',');
            return parts.Length == 2 && parts[1].Length is > 0 and <= 2
                ? parts[0] + "." + parts[1]
                : normalized.Replace(",", string.Empty);
        }

        return normalized;
    }

    /// <summary>نص الخلية لرقم في التصدير: نقطة عشرية، من غير فواصل ألفية.</summary>
    public static string Format(decimal value) => value.ToString(CultureInfo.InvariantCulture);
}
