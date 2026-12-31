using System.Globalization;
using System.IO;
using AllamErp.Application.Abstractions;
using AllamErp.Shared;

namespace AllamErp.Wpf.Services;

/// <summary>
/// حفظ المرفقات (بند ٨٧ و٦٢): حد أقصى للحجم، أنواع مسموحة (صور وPDF)، منع الملفات التنفيذية،
/// وضغط الصور لأقصى عرض ١٦٠٠px مع مصغّر للعرض السريع.
/// </summary>
public sealed class AttachmentStore
{
    /// <summary>حد أقصى ١٠ ميجا للمرفق الواحد.</summary>
    public const long MaxBytes = 10L * 1024 * 1024;

    private static readonly string[] AllowedExtensions =
    {
        ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".tif", ".tiff", ".webp", ".pdf"
    };

    private static readonly string[] BlockedExtensions =
    {
        ".exe", ".dll", ".bat", ".cmd", ".ps1", ".vbs", ".js", ".msi", ".scr", ".com", ".jar"
    };

    private readonly IImageProcessor _images;

    public AttachmentStore(IImageProcessor images) => _images = images;

    public static string Folder
    {
        get
        {
            var folder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "AllamERP", "attachments");
            Directory.CreateDirectory(folder);
            return folder;
        }
    }

    /// <summary>بينسخ الملف لمجلد المرفقات باسم فريد، ويضغطه لو صورة، ويرجّع المسار النهائي.</summary>
    public Result<string> Import(string sourcePath)
    {
        if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
            return Result.Failure<string>(new Error("attachment.missing", "الملف مش موجود في المسار ده"));

        var extension = Path.GetExtension(sourcePath).ToLowerInvariant();
        if (BlockedExtensions.Contains(extension))
            return Result.Failure<string>(new Error("attachment.blocked", "الملفات التنفيذية ممنوعة كمرفق"));
        if (!AllowedExtensions.Contains(extension))
            return Result.Failure<string>(new Error("attachment.type",
                $"النوع {extension} مش مسموح — المسموح صور وPDF"));

        var size = new FileInfo(sourcePath).Length;
        if (size > MaxBytes)
            return Result.Failure<string>(new Error("attachment.size",
                $"حجم الملف {(size / (1024.0 * 1024.0)).ToString("N1", CultureInfo.InvariantCulture)} ميجا — الحد الأقصى 10 ميجا"));

        try
        {
            var target = Path.Combine(Folder,
                $"{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}"[..32] + extension);
            File.Copy(sourcePath, target, overwrite: false);

            if (_images.IsImage(target)) _images.Compress(target);

            return Result.Success(target);
        }
        catch (Exception ex)
        {
            return Result.Failure<string>(new Error("attachment.copy", $"تعذر نسخ الملف: {AllamErp.Application.Services.FriendlyErrors.Message(ex)}"));
        }
    }

    /// <summary>مسارات المصغّرات لمرفق — للعرض السريع في القوائم.</summary>
    public static string? ThumbnailFor(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        var thumb = Path.Combine(Path.GetDirectoryName(path) ?? ".", "thumbs",
            Path.GetFileNameWithoutExtension(path) + "-thumb.png");
        return File.Exists(thumb) ? thumb : null;
    }
}
