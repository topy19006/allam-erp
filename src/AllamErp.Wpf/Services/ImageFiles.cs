using System.IO;
using System.Windows.Media.Imaging;
using AllamErp.Infrastructure.Services;
using AllamErp.Shared;

namespace AllamErp.Wpf.Services;

/// <summary>
/// بند ٦٢: تحضير المرفق قبل الحفظ — تحقق من النوع والحجم، وضغط الصور لعرض ١٦٠٠px
/// (وبند ١٧ في قسم الأداء: الصور مش بتتخزن بحجمها الأصلي).
/// </summary>
public static class ImageFiles
{
    private static readonly string[] ImageExtensions = { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff" };

    public static string AttachmentsFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "AllamERP", "attachments");

    /// <summary>بيرجّع المسار اللي يتحفظ في القاعدة: نسخة مضغوطة داخل مجلد المرفقات.</summary>
    public static Result<string> Prepare(string sourcePath, int maxSizeMb = AttachmentPolicy.DefaultMaxSizeMb)
    {
        var validation = AttachmentPolicy.Validate(sourcePath, maxSizeMb: maxSizeMb);
        if (validation.IsFailure) return Result.Failure<string>(validation.Error);

        try
        {
            Directory.CreateDirectory(AttachmentsFolder);
            var extension = Path.GetExtension(sourcePath).ToLowerInvariant();
            if (!ImageExtensions.Contains(extension))
                return AttachmentPolicy.Import(sourcePath, AttachmentsFolder, maxSizeMb);   // PDF زي ما هو

            var destination = Path.Combine(AttachmentsFolder,
                $"{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid():N}.jpg");

            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.UriSource = new Uri(sourcePath, UriKind.Absolute);
            image.EndInit();

            var scale = image.PixelWidth > AttachmentPolicy.MaxImageWidth
                ? (double)AttachmentPolicy.MaxImageWidth / image.PixelWidth
                : 1.0;

            BitmapSource output = image;
            if (scale < 1.0)
            {
                output = new TransformedBitmap(image, new System.Windows.Media.ScaleTransform(scale, scale));
            }

            var encoder = new JpegBitmapEncoder { QualityLevel = 82 };
            encoder.Frames.Add(BitmapFrame.Create(output));
            using (var stream = File.Create(destination)) encoder.Save(stream);

            // لو الضغط طلّع ملف أكبر من الأصل (صورة صغيرة أصلًا)، بنحتفظ بالأصل المنسوخ.
            if (new FileInfo(destination).Length >= new FileInfo(sourcePath).Length && scale >= 1.0)
            {
                File.Delete(destination);
                return AttachmentPolicy.Import(sourcePath, AttachmentsFolder, maxSizeMb);
            }

            return Result.Success(destination);
        }
        catch (Exception ex)
        {
            return Result.Failure<string>(new Error("attachment.prepare", "تعذر تجهيز المرفق: " + AllamErp.Application.Services.FriendlyErrors.Message(ex)));
        }
    }
}
