using System.Text;
using System.Text.Json;

namespace AllamErp.Infrastructure.Eta;

/// <summary>
/// النسخة القانونية (Canonical) من المستند — الخطوة اللي قبل الهاش والتوقيع.
/// الخوارزمية من مواصفة ETA الرسمية:
/// https://sdk.invoicing.eta.gov.eg/document-serialization-approach/
///
/// القواعد:
/// ١) كل اسم خاصية بيتحول لكابيتال (بثقافة ثابتة) وبيتحط بين علامتي تنصيص.
/// ٢) قيمة الخاصية البسيطة بتتحط بين علامتي تنصيص زي ما هي في المستند بالظبط (0.0 مش 0 ولا 0.00).
/// ٣) المصفوفة: اسم المصفوفة مرة، وبعدها اسم المصفوفة قبل كل عنصر.
/// ٤) القيم الفارغة (null) مش جزء من المستند أصلاً، فمش بتتكتب.
/// ٥) قسم signatures خارج الحساب — التوقيع بيتحسب على المستند من غير التوقيع.
/// </summary>
public static class EtaCanonicalizer
{
    /// <summary>اسم الخاصية اللي بتتشال قبل الحساب.</summary>
    public const string SignatureProperty = "signatures";

    /// <summary>النسخة القانونية من مستند JSON (نص) — بترجع نص واحد بدون أي مسافات.</summary>
    public static string Canonicalize(string documentJson)
    {
        using var document = JsonDocument.Parse(documentJson, new JsonDocumentOptions
        {
            AllowTrailingCommas = false,
            CommentHandling = JsonCommentHandling.Disallow
        });

        var builder = new StringBuilder(documentJson.Length + 128);
        WriteObject(document.RootElement, builder, isRoot: true);
        return builder.ToString();
    }

    /// <summary>SHA-256 للنسخة القانونية بترميز UTF-8 (هو اللي بيتوقّع).</summary>
    public static byte[] Hash(string canonical) => System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(canonical));

    /// <summary>الهاش بصيغة hex صغيرة — بيتخزن في السجل للمقارنة بعدين.</summary>
    public static string HashHex(string canonical) => Convert.ToHexString(Hash(canonical)).ToLowerInvariant();

    private static void WriteObject(JsonElement element, StringBuilder builder, bool isRoot = false)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (isRoot && string.Equals(property.Name, SignatureProperty, StringComparison.OrdinalIgnoreCase)) continue;

            var name = property.Name.ToUpperInvariant();

            switch (property.Value.ValueKind)
            {
                case JsonValueKind.Object:
                    WriteQuoted(name, builder);
                    WriteObject(property.Value, builder);
                    break;

                case JsonValueKind.Array:
                    WriteQuoted(name, builder);
                    foreach (var item in property.Value.EnumerateArray())
                    {
                        WriteQuoted(name, builder);
                        WriteValue(item, builder);
                    }

                    break;

                default:
                    WriteQuoted(name, builder);
                    WriteValue(property.Value, builder);
                    break;
            }
        }
    }

    private static void WriteValue(JsonElement value, StringBuilder builder)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                WriteObject(value, builder);
                break;

            case JsonValueKind.Array:
                foreach (var item in value.EnumerateArray()) WriteValue(item, builder);
                break;

            case JsonValueKind.String:
                WriteQuoted(value.GetString() ?? string.Empty, builder);
                break;

            case JsonValueKind.Number:
                // الرقم بنصه الخام زي ما هو في المستند — ممنوع يتقرّب أو يتعاد تنسيقه.
                WriteQuoted(value.GetRawText(), builder);
                break;

            case JsonValueKind.True:
                WriteQuoted("true", builder);
                break;

            case JsonValueKind.False:
                WriteQuoted("false", builder);
                break;
        }
    }

    private static void WriteQuoted(string value, StringBuilder builder) =>
        builder.Append('"').Append(value).Append('"');
}
