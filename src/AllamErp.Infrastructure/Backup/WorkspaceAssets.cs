using System.IO.Compression;
using System.Security.Cryptography;

namespace AllamErp.Infrastructure.Backup;

/// <summary>
/// ملفات المستخدم اللي مش جوه قاعدة البيانات: الرسمات، المرفقات، والطبوعات.
/// نسخة قاعدة البيانات لوحدها بتحفظ الصفوف وتضيّع الملفات — فالنسخة لازم تشمل الفولدر ده،
/// والاستعادة لازم ترجّعه قبل ما أي رسمة تتفتح.
/// </summary>
public static class WorkspaceAssets
{
    /// <summary>المجلدات اللي بتتدخل في نسخة الملفات.</summary>
    public static readonly string[] SubFolders = { "designs", "attachments", "prints" };

    public static string Root
    {
        get
        {
            var root = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "AllamERP");
            Directory.CreateDirectory(root);
            return root;
        }
    }

    /// <summary>بيضغط مجلدات الملفات في ملف واحد جانب نسخة قاعدة البيانات.</summary>
    public static string ZipTo(string targetZipPath)
    {
        var root = Root;
        var temp = targetZipPath + ".tmp";
        if (File.Exists(temp)) File.Delete(temp);

        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write))
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create))
        {
            foreach (var sub in SubFolders)
            {
                var folder = Path.Combine(root, sub);
                if (!Directory.Exists(folder)) continue;

                foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
                {
                    var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
                    archive.CreateEntryFromFile(file, relative, CompressionLevel.Optimal);
                }
            }
        }

        if (File.Exists(targetZipPath)) File.Delete(targetZipPath);
        File.Move(temp, targetZipPath);
        return targetZipPath;
    }

    /// <summary>عدد ملفات المستخدم اللي بتدخل في النسخة — بيتسجل في بيان النسخة عشان نقدر نقارن.</summary>
    public static int CountFiles()
    {
        var root = Root;
        var count = 0;
        foreach (var sub in SubFolders)
        {
            var folder = Path.Combine(root, sub);
            if (Directory.Exists(folder))
                count += Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Count();
        }

        return count;
    }

    /// <summary>بيرجّع الملفات من النسخة. الملفات الموجودة بتتكتب فوقها.</summary>
    public static int Restore(string zipPath, string? targetRoot = null)
    {
        if (!File.Exists(zipPath)) throw new FileNotFoundException("نسخة الملفات مش موجودة", zipPath);

        var root = targetRoot ?? Root;
        Directory.CreateDirectory(root);

        // المقارنة بتتم على المسار الكامل + فاصل المجلد: المقارنة بـStartsWith على المسار
        // من غير الفاصل كانت بتقبل «‎...\AllamERP2\ملف» كإنه جوه «‎...\AllamERP»، فأي أرشيف
        // فيه مسار زي ده بيكتب ملفات بره مجلد الملفات (المسار ده المفروض يترفض).
        var rootFull = Path.GetFullPath(root);
        var rootPrefix = rootFull.EndsWith(Path.DirectorySeparatorChar)
            ? rootFull
            : rootFull + Path.DirectorySeparatorChar;

        var restored = 0;
        using var archive = ZipFile.OpenRead(zipPath);
        foreach (var entry in archive.Entries)
        {
            if (string.IsNullOrWhiteSpace(entry.Name)) continue;

            var target = Path.GetFullPath(Path.Combine(rootFull, entry.FullName));
            if (!target.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"مسار غير آمن في النسخة: {entry.FullName}");

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target, overwrite: true);
            restored++;
        }

        return restored;
    }

    public static string Sha256(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }
}
