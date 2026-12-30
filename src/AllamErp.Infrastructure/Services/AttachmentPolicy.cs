using System.Globalization;
using AllamErp.Shared;

namespace AllamErp.Infrastructure.Services;

/// <summary>
/// بند ٦٢: حدود حجم ونوع المرفقات — صور وPDF بس، وحد أقصى للحجم، ومنع الملفات التنفيذية.
/// السياسة في مكان واحد عشان كل شاشات الرفع تستخدم نفس القواعد.
/// </summary>
public static class AttachmentPolicy
{
    public const int DefaultMaxSizeMb = 20;

    /// <summary>أقصى عرض للصورة بعد الضغط (بند ٦٢ و١٧ في قسم الأداء).</summary>
    public const int MaxImageWidth = 1600;

    public static readonly string[] AllowedExtensions =
    {
        ".pdf", ".png", ".jpg", ".jpeg", ".webp", ".bmp", ".gif", ".tif", ".tiff"
    };

    /// <summary>ملفات ممنوعة نهائيًا حتى لو اتغير الامتداد بعد كده.</summary>
    public static readonly string[] BlockedExtensions =
    {
        ".exe", ".dll", ".bat", ".cmd", ".com", ".scr", ".msi", ".ps1", ".vbs", ".js", ".jar", ".lnk", ".reg", ".hta"
    };

    public static string Filter => "صور و PDF|*.pdf;*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.gif;*.tif;*.tiff";

    public static Result Validate(string? path, long? sizeBytes = null, int maxSizeMb = DefaultMaxSizeMb)
    {
        if (string.IsNullOrWhiteSpace(path))
            return Result.Failure(new Error("attachment.path", "مفيش ملف محدد"));
        if (!File.Exists(path))
            return Result.Failure(new Error("attachment.missing", "الملف مش موجود على الجهاز"));

        var extension = Path.GetExtension(path).ToLowerInvariant();
        if (BlockedExtensions.Contains(extension))
            return Result.Failure(new Error("attachment.blocked",
                $"نوع الملف {extension} ممنوع — المرفقات صور أو PDF بس"));
        if (!AllowedExtensions.Contains(extension))
            return Result.Failure(new Error("attachment.type",
                $"نوع الملف {extension} مش مدعوم — المسموح: {string.Join(", ", AllowedExtensions)}"));

        var size = sizeBytes ?? new FileInfo(path).Length;
        var limit = (long)Math.Max(1, maxSizeMb) * 1024 * 1024;
        if (size > limit)
            return Result.Failure(new Error("attachment.size",
                $"حجم الملف {(size / (1024.0 * 1024.0)).ToString("N1", CultureInfo.InvariantCulture)} ميجا أكبر من الحد {maxSizeMb} ميجا"));

        return Result.Success();
    }

    /// <summary>نسخ المرفق لمجلد البرنامج باسم آمن وفريد بعد التحقق من النوع والحجم.</summary>
    public static Result<string> Import(string sourcePath, string targetFolder, int maxSizeMb = DefaultMaxSizeMb)
    {
        var validation = Validate(sourcePath, maxSizeMb: maxSizeMb);
        if (validation.IsFailure) return Result.Failure<string>(validation.Error);

        try
        {
            Directory.CreateDirectory(targetFolder);
            var extension = Path.GetExtension(sourcePath).ToLowerInvariant();
            var safeName = $"{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid():N}{extension}";
            var destination = Path.Combine(targetFolder, safeName);
            File.Copy(sourcePath, destination, overwrite: false);
            return Result.Success(destination);
        }
        catch (Exception ex)
        {
            return Result.Failure<string>(new Error("attachment.copy", "تعذر نسخ المرفق: " + ex.Message));
        }
    }
}
