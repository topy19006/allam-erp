using System.Security.Cryptography;
using System.Text;
using AllamErp.Shared;

namespace AllamErp.Infrastructure.Licensing;

/// <summary>
/// كود تفعيل قصير بيتكتب بالإيد: ALAM-XXXX-XXXX-XXXX-XXXX-XXXX-XXXX.
/// بيتحقق منه أوفلاين بالكامل (مفيش إنترنت)، ومربوط ببصمة الجهاز.
/// المفتاح السرّي بيتحقن وقت البناء (ALLAM_CODE_KEY) — مش موجود في الريبو.
/// </summary>
public static class LicenseCode
{
    public const string Prefix = "ALAM";
    private const int PayloadSize = 8;
    private const int MacSize = 7;
    private const int CodeBytes = PayloadSize + MacSize;
    private const int CodeChars = 24;
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
    private const string DevKey = "ALAM-DEV-KEY-not-for-production-000000";
    private static readonly DateTime Epoch = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    public sealed record Decoded(DateTime ExpiresAt, int MaxDevices, string MachineHash);

    private static readonly Lazy<string> LazyKey = new(LoadKey);

    /// <summary>المفتاح الفعّال: ملف license-code-key.txt المدمج وقت البناء، وإلا مفتاح التطوير.</summary>
    public static string Key => LazyKey.Value;

    public static bool UsesProductionKey => LazyKey.Value != DevKey;

    private static string LoadKey()
    {
        var assembly = typeof(LicenseCode).Assembly;
        var name = assembly.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith("license-code-key.txt", StringComparison.OrdinalIgnoreCase));
        if (name is null) return DevKey;

        using var stream = assembly.GetManifestResourceStream(name)!;
        using var reader = new StreamReader(stream);
        var key = reader.ReadToEnd().Trim();
        return string.IsNullOrWhiteSpace(key) ? DevKey : key;
    }

    /// <summary>أول ٨ حروف من بصمة الجهاز = ٣٢ بت مربوطة بالكود.</summary>
    public static string MachineHash(string machineId)
    {
        var normalized = (machineId ?? string.Empty).Trim().ToUpperInvariant();
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
        return Convert.ToHexString(hash)[..8];
    }

    /// <summary>بيصدر كود لجهاز واحد ولمدة وعدد أجهزة مسموح بيهم في الورشة.</summary>
    public static string Generate(string machineId, DateTime expiresAtUtc, int maxDevices)
    {
        var payload = new byte[PayloadSize];
        payload[0] = 1;
        Convert.FromHexString(MachineHash(machineId)).CopyTo(payload, 1);

        var days = (ushort)Math.Clamp((expiresAtUtc.Date - Epoch.Date).Days, 0, ushort.MaxValue);
        payload[5] = (byte)(days & 0xFF);
        payload[6] = (byte)(days >> 8);
        payload[7] = (byte)Math.Clamp(maxDevices, 1, 255);

        var mac = ComputeMac(payload);
        var bytes = new byte[CodeBytes];
        payload.CopyTo(bytes, 0);
        mac.CopyTo(bytes, PayloadSize);

        return Format(bytes);
    }

    /// <summary>بيرجّع تاريخ الانتهاء وعدد الأجهزة لو الكود سليم ومطابق للجهاز.</summary>
    public static Result<Decoded> Verify(string code, string machineId, DateTime nowUtc)
    {
        if (!TryDecode(code, out var bytes))
            return Result.Failure<Decoded>(new Error("license.code.format", "الكود غير صالح. راجع الحروف والأرقام."));

        var payload = bytes[..PayloadSize];
        var mac = bytes[PayloadSize..];

        if (!CryptographicOperations.FixedTimeEquals(ComputeMac(payload), mac))
            return Result.Failure<Decoded>(new Error("license.code.signature", "الكود غير صحيح. راجع إنك كتبته بالكامل."));

        if (payload[0] != 1)
            return Result.Failure<Decoded>(new Error("license.code.version", "النسخة دي من الكود مش مدعومة."));

        var machineHash = Convert.ToHexString(payload[1..5]);
        if (!string.Equals(machineHash, MachineHash(machineId), StringComparison.OrdinalIgnoreCase))
            return Result.Failure<Decoded>(new Error("license.machine", "الكود ده لجهاز تاني."));

        var days = payload[5] | (payload[6] << 8);
        var expiresAt = Epoch.AddDays(days);
        if (nowUtc.Date > expiresAt.Date)
            return Result.Failure<Decoded>(new Error("license.expired", $"الكود انتهت صلاحيته في {expiresAt:yyyy-MM-dd}."));

        return Result.Success(new Decoded(expiresAt, payload[7], machineHash));
    }

    /// <summary>بيرجّع الكود بصيغة مقروءة: ALAM-XXXX-XXXX-XXXX-XXXX-XXXX-XXXX</summary>
    public static string Format(byte[] bytes)
    {
        var chars = EncodeBase32(bytes);
        var groups = new List<string>();
        for (var i = 0; i < chars.Length; i += 4)
            groups.Add(chars.Substring(i, Math.Min(4, chars.Length - i)));
        return Prefix + "-" + string.Join("-", groups);
    }

    /// <summary>بيشيل الشرطات والمسافات ويحوّل للحروف الكبيرة قبل الفحص.</summary>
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

        var values = new int[CodeChars];
        for (var i = 0; i < CodeChars; i++)
        {
            var index = Alphabet.IndexOf(NormalizeChar(text[i]));
            if (index < 0) return false;
            values[i] = index;
        }

        var result = new byte[CodeBytes];
        var bitBuffer = 0;
        var bitCount = 0;
        var outIndex = 0;
        foreach (var value in values)
        {
            bitBuffer = (bitBuffer << 5) | value;
            bitCount += 5;
            if (bitCount < 8) continue;
            bitCount -= 8;
            result[outIndex++] = (byte)((bitBuffer >> bitCount) & 0xFF);
        }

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

    private static byte[] ComputeMac(byte[] payload)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(Key));
        return hmac.ComputeHash(payload)[..MacSize];
    }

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
