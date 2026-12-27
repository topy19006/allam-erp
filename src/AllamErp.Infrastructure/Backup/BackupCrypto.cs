using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using AllamErp.Infrastructure.Licensing;

namespace AllamErp.Infrastructure.Backup;

/// <summary>
/// تشفير النسخ الاحتياطية (بند ١٠): ملف النسخة بيتكتب مشفّر بمفتاح AES-256-GCM
/// مشتق من بصمة الجهاز + كلمة سر اختيارية، فلو الفلاشة أو فولدر النسخ وقع في إيد حد
/// مايقدرش يفتح الرواتب والأرصدة.
///
/// الصيغة: رأس (ALAMBK01 + ملح ١٦ بايت + nonce أساسي ٨ بايت + حجم البلوك ٤ بايت)،
/// وبعدها بلوكات كل واحد ciphertext + tag ١٦ بايت. التشفير بالبلوكات عشان النسخة تكبر من غير ما تتملى الذاكرة.
/// </summary>
public static class BackupCrypto
{
    private static readonly byte[] Magic = "ALAMBK01"u8.ToArray();
    private const int SaltSize = 16;
    private const int NonceSize = 8;
    private const int TagSize = 16;
    private const int ChunkSize = 1024 * 1024;
    private const int KeyIterations = 200_000;
    public const string Extension = ".enc";

    /// <summary>
    /// سر إضافي بيتحدد عند التشغيل (كلمة سر قاعدة البيانات) عشان النسخة الاحتياطية
    /// ماتتفتحش من غير نفس السر — حتى على نفس الجهاز.
    /// </summary>
    public static string? ExtraSecret { get; set; }

    /// <summary>
    /// كلمة سر النسخ الاحتياطي — مستقلة عن الجهاز وعن كلمة سر قاعدة البيانات،
    /// فالنسخة بتتفتح على جهاز تاني أو بعد تغيير كلمة سر القاعدة.
    /// </summary>
    public static string? Passphrase { get; set; }

    /// <summary>مفتاح النسخ الحالي: كلمة سر النسخ بس (مش بصمة الجهاز ومش كلمة سر القاعدة).</summary>
    public static string DefaultKeyMaterial() => "backup:" + EffectivePassphrase();

    private static string EffectivePassphrase()
    {
        if (!string.IsNullOrWhiteSpace(Passphrase)) return Passphrase!;
        var fromEnvironment = Environment.GetEnvironmentVariable("ALLAM_BACKUP_PASSPHRASE");
        if (!string.IsNullOrWhiteSpace(fromEnvironment)) return fromEnvironment!;
        // توافق: أدوات/اختبارات قديمة كانت بتستخدم كلمة سر القاعدة كسر إضافي.
        return ExtraSecret ?? "no-passphrase";
    }

    /// <summary>
    /// مفتاح النسخ القديم (بصمة الجهاز + كلمة سر القاعدة): بنجرّبه كمان عند الاستعادة
    /// عشان النسخ اللي اتاخدت قبل ما كلمة سر النسخ تبقى مستقلة تفضل قابلة للاسترجاع.
    /// </summary>
    public static string LegacyKeyMaterial()
    {
        var machine = MachineFingerprint.Compute();
        var passphrase = Environment.GetEnvironmentVariable("ALLAM_BACKUP_PASSPHRASE");
        var parts = new List<string> { machine };
        if (!string.IsNullOrWhiteSpace(ExtraSecret)) parts.Add(ExtraSecret);
        if (!string.IsNullOrWhiteSpace(passphrase)) parts.Add(passphrase);
        return string.Join("|", parts);
    }

    /// <summary>مفتاح مبني على كلمة سر نسخ يكتبها المستخدم (للاستعادة على جهاز تاني).</summary>
    public static string KeyMaterialFor(string passphrase) => "backup:" + passphrase;

    public static bool IsEncryptedFile(string path) =>
        path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase);

    public static async Task<string> EncryptFileAsync(string path, string keyMaterial,
        CancellationToken cancellationToken = default)
    {
        var target = path + Extension;
        await using (var input = File.OpenRead(path))
        await using (var output = File.Create(target))
        {
            await EncryptAsync(input, output, keyMaterial, cancellationToken);
        }

        // الملف المشفّر بيتأكد قبل ما نمسح الأصلي.
        var encrypted = new FileInfo(target);
        if (!encrypted.Exists || encrypted.Length <= Magic.Length + SaltSize + NonceSize + 4)
            throw new InvalidOperationException("فشل تشفير النسخة الاحتياطية");

        File.Delete(path);
        return target;
    }

    public static async Task EncryptAsync(Stream input, Stream output, string keyMaterial,
        CancellationToken cancellationToken = default)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var nonceBase = RandomNumberGenerator.GetBytes(NonceSize);

        await output.WriteAsync(Magic, cancellationToken);
        await output.WriteAsync(salt, cancellationToken);
        await output.WriteAsync(nonceBase, cancellationToken);
        var sizeHeader = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(sizeHeader, ChunkSize);
        await output.WriteAsync(sizeHeader, cancellationToken);

        var key = DeriveKey(keyMaterial, salt);
        var buffer = new byte[ChunkSize];
        var counter = 0;

        while (true)
        {
            var read = await ReadFullAsync(input, buffer, cancellationToken);
            if (read == 0) break;

            var nonce = BuildNonce(nonceBase, counter++);
            var plain = new byte[read];
            Array.Copy(buffer, plain, read);
            var cipher = new byte[read];
            var tag = new byte[TagSize];
            using (var aes = new AesGcm(key, TagSize))
            {
                aes.Encrypt(nonce, plain, cipher, tag);
            }

            await output.WriteAsync(cipher, cancellationToken);
            await output.WriteAsync(tag, cancellationToken);
            if (read < ChunkSize) break;
        }
    }

    public static async Task DecryptAsync(Stream input, Stream output, string keyMaterial,
        CancellationToken cancellationToken = default)
    {
        var header = new byte[Magic.Length + SaltSize + NonceSize + 4];
        var read = await ReadFullAsync(input, header, cancellationToken);
        if (read != header.Length)
            throw new InvalidDataException("ملف النسخة الاحتياطية غير مكتمل");

        if (!header.AsSpan(0, Magic.Length).SequenceEqual(Magic))
            throw new InvalidDataException("الملف ده مش نسخة مشفّرة بصيغة علام ERP");

        var salt = header.AsSpan(Magic.Length, SaltSize).ToArray();
        var nonceBase = header.AsSpan(Magic.Length + SaltSize, NonceSize).ToArray();
        var chunkSize = BinaryPrimitives.ReadInt32LittleEndian(
            header.AsSpan(Magic.Length + SaltSize + NonceSize, 4));
        if (chunkSize is <= 0 or > 64 * 1024 * 1024)
            throw new InvalidDataException("حجم بلوك النسخة غير صالح");

        var key = DeriveKey(keyMaterial, salt);
        var buffer = new byte[chunkSize + TagSize];
        var counter = 0;

        while (true)
        {
            var count = await ReadFullAsync(input, buffer, cancellationToken);
            if (count == 0) break;
            if (count < TagSize) throw new InvalidDataException("آخر بلوك في النسخة ناقص");

            // البلوك = ciphertext بعدد البايتات اللي اتكتبت، وبعده tag ١٦ بايت.
            var cipherLength = count - TagSize;
            var cipher = new byte[cipherLength];
            Array.Copy(buffer, 0, cipher, 0, cipherLength);
            var tag = new byte[TagSize];
            Array.Copy(buffer, cipherLength, tag, 0, TagSize);
            var plain = new byte[cipherLength];
            using (var aes = new AesGcm(key, TagSize))
            {
                aes.Decrypt(BuildNonce(nonceBase, counter++), cipher, tag, plain);
            }

            await output.WriteAsync(plain, cancellationToken);
            if (cipherLength < chunkSize) break;
        }
    }

    /// <summary>بيرجّع محتوى النسخة: بيفك التشفير لو مشفّرة، أو بيقراها زي ما هي لو قديمة.</summary>
    public static async Task<byte[]> ReadDecryptedAsync(string path, string keyMaterial,
        CancellationToken cancellationToken = default)
    {
        await using var input = File.OpenRead(path);
        if (!IsEncryptedFile(path))
        {
            using var memory = new MemoryStream();
            await input.CopyToAsync(memory, cancellationToken);
            return memory.ToArray();
        }

        using var output = new MemoryStream();
        await DecryptAsync(input, output, keyMaterial, cancellationToken);
        return output.ToArray();
    }

    /// <summary>يفك التشفير لملف مؤقت ويرجّع مساره (للنسخ فوق قاعدة البيانات).</summary>
    public static async Task<string> DecryptToFileAsync(string path, string keyMaterial,
        CancellationToken cancellationToken = default)
    {
        var target = Path.Combine(Path.GetTempPath(), $"allam-restore-{Guid.NewGuid():N}.db");
        await using var input = File.OpenRead(path);
        await using var output = File.Create(target);
        await DecryptAsync(input, output, keyMaterial, cancellationToken);
        return target;
    }

    public static byte[] DeriveKey(string keyMaterial, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(keyMaterial), salt, KeyIterations,
            HashAlgorithmName.SHA256, 32);

    private static byte[] BuildNonce(byte[] nonceBase, int counter)
    {
        var nonce = new byte[12];
        nonceBase.CopyTo(nonce, 0);
        BinaryPrimitives.WriteInt32LittleEndian(nonce.AsSpan(8), counter);
        return nonce;
    }

    private static async Task<int> ReadFullAsync(Stream stream, Memory<byte> buffer,
        CancellationToken cancellationToken)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer[total..], cancellationToken);
            if (read == 0) break;
            total += read;
        }

        return total;
    }
}
