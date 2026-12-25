using System.Security.Cryptography;
using System.Text;
using AllamErp.Shared;

namespace AllamErp.Infrastructure.Licensing;

/// <summary>
/// كود تفعيل موقّع بـ ECDSA P-256 بيتكتب أو بيتلزق في شاشة التفعيل:
/// ALAM-XXXX-XXXX-… (٢٩ مجموعة).
/// التطبيق معاه المفتاح العام بس؛ المفتاح الخاص عند المالك في لوحة الترخيص.
/// التحقق أوفلاين بالكامل، والكود مربوط ببصمة الجهاز.
/// </summary>
public static class LicenseCode
{
    public const string Prefix = "ALAM";
    private const int PayloadSize = 8;
    private const int SignatureSize = 64;
    private const int CodeBytes = PayloadSize + SignatureSize;
    private const int CodeChars = 116;
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
    private static readonly DateTime Epoch = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    public sealed record Decoded(DateTime ExpiresAt, int MaxDevices, string MachineHash);

    /// <summary>أول ٨ حروف من بصمة الجهاز = ٣٢ بت مربوطة بالكود.</summary>
    public static string MachineHash(string machineId)
    {
        var normalized = (machineId ?? string.Empty).Trim().ToUpperInvariant();
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
        return Convert.ToHexString(hash)[..8];
    }

    /// <summary>المالك بس: بيصدر كود لجهاز واحد بمدة وعدد أجهزة.</summary>
    public static string Generate(string machineId, DateTime expiresAtUtc, int maxDevices, ECDsa privateKey)
    {
        var payload = BuildPayload(machineId, expiresAtUtc, maxDevices);
        var signature = privateKey.SignData(payload, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);

        var bytes = new byte[CodeBytes];
        payload.CopyTo(bytes, 0);
        signature.CopyTo(bytes, PayloadSize);
        return Format(bytes);
    }

    /// <summary>التطبيق: بيتحقق من الكود بالمفتاح العام وبصمة الجهاز.</summary>
    public static Result<Decoded> Verify(string code, string machineId, DateTime nowUtc, string publicKeyPem)
        => Verify(code, new[] { machineId }, nowUtc, publicKeyPem);

    /// <summary>
    /// نفس التحقق، بس بيقبل أكتر من بصمة للجهاز الواحد (البصمة الجديدة، بصمات «٣ من ٤»، والقديمة).
    /// الترخيص بيتقبل لو طابق أي واحدة منهم، فالتراخيص اللي اتصدرت قبل التغيير لسه شغالة.
    /// </summary>
    public static Result<Decoded> Verify(string code, IReadOnlyCollection<string> machineIds, DateTime nowUtc, string publicKeyPem)
        => Verify(code, machineIds, nowUtc, new[] { publicKeyPem });

    /// <summary>
    /// نفس التحقق بمفاتيح متعددة: الكود بيتقبل لو أي مفتاح من القائمة صدّق توقيعه
    /// (مفتاح اللوحة القديم ومفتاح السيرفر الجديد)، وبيرفض لو مفيش ولا واحد منهم صدّقه.
    /// </summary>
    public static Result<Decoded> Verify(string code, IReadOnlyCollection<string> machineIds, DateTime nowUtc, IReadOnlyList<string> publicKeyPems)
    {
        if (!TryDecode(code, out var bytes))
            return Result.Failure<Decoded>(new Error("license.code.format", "الكود غير صالح. راجع إنك لزقته بالكامل."));

        var payload = bytes[..PayloadSize];
        var signature = bytes[PayloadSize..];

        var valid = false;
        var anyUsableKey = false;
        foreach (var publicKeyPem in publicKeyPems)
        {
            if (string.IsNullOrWhiteSpace(publicKeyPem)) continue;
            try
            {
                using var ecdsa = ECDsa.Create();
                ecdsa.ImportFromPem(publicKeyPem);
                anyUsableKey = true;
                if (ecdsa.VerifyData(payload, signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation))
                {
                    valid = true;
                    break;
                }
            }
            catch (Exception)
            {
                // مفتاح مش صالح — بنجرب اللي بعده، والقرار النهائي تحت.
            }
        }

        if (!anyUsableKey)
            return Result.Failure<Decoded>(new Error("license.code.key", "المفتاح العام للترخيص غير صالح."));

        if (!valid)
            return Result.Failure<Decoded>(new Error("license.code.signature", "الكود غير صحيح. راجع إنك لزقته بالكامل."));

        if (payload[0] != 1)
            return Result.Failure<Decoded>(new Error("license.code.version", "النسخة دي من الكود مش مدعومة."));

        var machineHash = Convert.ToHexString(payload[1..5]);
        if (!machineIds.Any(id => string.Equals(machineHash, MachineHash(id), StringComparison.OrdinalIgnoreCase)))
            return Result.Failure<Decoded>(new Error("license.machine", "الكود ده لجهاز تاني."));

        var days = payload[5] | (payload[6] << 8);
        var expiresAt = Epoch.AddDays(days);
        if (nowUtc.Date > expiresAt.Date)
            return Result.Failure<Decoded>(new Error("license.expired", $"الكود انتهت صلاحيته في {expiresAt:yyyy-MM-dd}."));

        return Result.Success(new Decoded(expiresAt, payload[7], machineHash));
    }

    public static byte[] BuildPayload(string machineId, DateTime expiresAtUtc, int maxDevices)
    {
        var payload = new byte[PayloadSize];
        payload[0] = 1;
        Convert.FromHexString(MachineHash(machineId)).CopyTo(payload, 1);

        var days = (ushort)Math.Clamp((expiresAtUtc.Date - Epoch.Date).Days, 0, ushort.MaxValue);
        payload[5] = (byte)(days & 0xFF);
        payload[6] = (byte)(days >> 8);
        payload[7] = (byte)Math.Clamp(maxDevices, 1, 255);
        return payload;
    }

    public static string Format(byte[] bytes)
    {
        var chars = EncodeBase32(bytes);
        var groups = new List<string>();
        for (var i = 0; i < chars.Length; i += 4)
            groups.Add(chars.Substring(i, Math.Min(4, chars.Length - i)));
        return Prefix + "-" + string.Join("-", groups);
    }

    public static string Normalize(string code)
    {
        var builder = new StringBuilder();
        foreach (var ch in (code ?? string.Empty).ToUpperInvariant())
        {
            if (char.IsLetterOrDigit(ch)) builder.Append(ch);
        }

        var text = builder.ToString();
        return text.StartsWith(Prefix, StringComparison.Ordinal) ? text[Prefix.Length..] : text;
    }

    public static bool TryDecode(string code, out byte[] bytes)
    {
        bytes = Array.Empty<byte>();
        var text = Normalize(code);
        if (text.Length != CodeChars) return false;

        var result = new byte[CodeBytes];
        var bitBuffer = 0;
        var bitCount = 0;
        var outIndex = 0;
        foreach (var ch in text)
        {
            var index = Alphabet.IndexOf(NormalizeChar(ch));
            if (index < 0) return false;

            bitBuffer = (bitBuffer << 5) | index;
            bitCount += 5;
            if (bitCount < 8) continue;
            bitCount -= 8;
            result[outIndex++] = (byte)((bitBuffer >> bitCount) & 0xFF);
        }

        // آخر حرف بيشيل بتات زيادة: لازم تكون أصفار، وإلا يبقى الكود مش الصيغة القياسية
        if (bitCount > 0 && (bitBuffer & ((1 << bitCount) - 1)) != 0) return false;

        if (outIndex != CodeBytes) return false;
        bytes = result;
        return true;
    }

    private static char NormalizeChar(char ch) => ch switch
    {
        'I' or 'L' => '1',
        'O' => '0',
        _ => ch
    };

    private static string EncodeBase32(byte[] bytes)
    {
        var builder = new StringBuilder();
        var bitBuffer = 0;
        var bitCount = 0;
        foreach (var b in bytes)
        {
            bitBuffer = (bitBuffer << 8) | b;
            bitCount += 8;
            while (bitCount >= 5)
            {
                bitCount -= 5;
                builder.Append(Alphabet[(bitBuffer >> bitCount) & 0x1F]);
            }
        }

        if (bitCount > 0) builder.Append(Alphabet[(bitBuffer << (5 - bitCount)) & 0x1F]);
        return builder.ToString();
    }
}
