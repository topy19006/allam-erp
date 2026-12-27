using System.Security.Cryptography;
using System.Text;
using AllamErp.Infrastructure.Licensing;

namespace AllamErp.Infrastructure.Backup;

/// <summary>
/// كلمة سر النسخ الاحتياطي: بتتولد مرة واحدة على الجهاز، وبتتخزن مشفّرة (DPAPI على ويندوز)،
/// وبتتعرض للمالك في شاشة الإعدادات عشان يحفظها — بيها يفتح نسخه على جهاز تاني.
/// </summary>
public static class BackupKeyStore
{
    public const int Length = 20;
    private const string Alphabet = "23456789ABCDEFGHJKMNPQRSTUVWXYZ";

    public static string PathFor(string? databasePath)
    {
        var folder = string.IsNullOrWhiteSpace(databasePath)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AllamERP")
            : Path.GetDirectoryName(databasePath)!;
        return Path.Combine(folder, "backup.key");
    }

    /// <summary>بيقرا كلمة سر النسخ، أو بيولّد واحدة جديدة لو مفيش.</summary>
    public static string LoadOrCreate(string path)
    {
        var protector = LicenseRecordStore.DefaultProtector(path);
        if (File.Exists(path))
        {
            try
            {
                var existing = Encoding.UTF8.GetString(protector.Unprotect(File.ReadAllBytes(path))).Trim();
                if (existing.Length >= 8) return existing;
            }
            catch (Exception)
            {
                // ملف تالف/منقول من جهاز تاني: بنولّد واحد جديد — النسخ القديمة بتتفتح بكلمة سرها المكتوبة.
            }
        }

        var passphrase = Generate();
        try
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);
            File.WriteAllBytes(path, protector.Protect(Encoding.UTF8.GetBytes(passphrase)));
        }
        catch (Exception)
        {
            // فشل الحفظ مايمنعش النسخ — الكلمة بتتعرض في الشاشة وبتتحفظ في المرة الجاية.
        }

        return passphrase;
    }

    public static string Generate()
    {
        var bytes = RandomNumberGenerator.GetBytes(Length);
        var builder = new StringBuilder(Length);
        for (var i = 0; i < Length; i++)
        {
            if (i > 0 && i % 5 == 0) builder.Append('-');
            builder.Append(Alphabet[bytes[i] % Alphabet.Length]);
        }

        return builder.ToString();
    }
}
