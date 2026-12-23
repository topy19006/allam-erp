using System.IO;
using System.Windows.Media.Imaging;
using AllamErp.Application.Abstractions;

namespace AllamErp.Wpf.Services;

/// <summary>
/// ضغط الصور والمصغّرات (بند ٨٧): أقصى عرض ١٦٠٠px بجودة عالية، ومصغّر ٣٢٠px للعرض السريع.
/// بيستخدم مشفّر الصور بتاع ويندوز نفسه، فمفيش مكتبة زيادة.
/// </summary>
public sealed class WpfImageProcessor : IImageProcessor
{
    private static readonly string[] Extensions = { ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".tif", ".tiff", ".webp" };

    public bool IsImage(string path) =>
        Extensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    public ImageCompressionResult Compress(string path, int maxWidth = 1600)
    {
        if (!IsImage(path) || !File.Exists(path))
            return new ImageCompressionResult(0, 0, null);

        var original = new FileInfo(path).Length;

        try
        {
            var image = Load(path, out var width, out var height);
            if (image is null) return new ImageCompressionResult(original, original, null);

            if (width > maxWidth)
            {
                var scale = maxWidth / (double)width;
                var resized = new TransformedBitmap(image, new System.Windows.Media.ScaleTransform(scale, scale));
                Save(resized, path, 0.85);
            }

            var thumbnail = SaveThumbnail(image, path, 320);
            var compressed = new FileInfo(path).Length;
            return new ImageCompressionResult(original, compressed, thumbnail);
        }
        catch (Exception)
        {
            // صورة تالفة أو مشفّر مش موجود: الملف بيتسيب زي ما هو — الضغط مش وظيفة حرجة
            return new ImageCompressionResult(original, original, null);
        }
    }

    private static BitmapSource? Load(string path, out int width, out int height)
    {
        width = 0;
        height = 0;

        using var stream = File.OpenRead(path);
        var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        var frame = decoder.Frames[0];
        width = frame.PixelWidth;
        height = frame.PixelHeight;
        frame.Freeze();
        return frame;
    }

    private static void Save(BitmapSource source, string path, double quality)
    {
        BitmapEncoder encoder = Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".png" => new PngBitmapEncoder(),
            ".bmp" => new BmpBitmapEncoder(),
            ".tif" or ".tiff" => new TiffBitmapEncoder(),
            _ => new JpegBitmapEncoder { QualityLevel = (int)(quality * 100) }
        };

        encoder.Frames.Add(BitmapFrame.Create(source));

        // بنكتب في ملف مؤقت وبعدين نستبدل: لو الكتابة اتقطعت، الأصل بيفضل سليم.
        var temp = path + ".tmp";
        using (var stream = File.Create(temp)) encoder.Save(stream);
        File.Move(temp, path, overwrite: true);
    }

    private static string? SaveThumbnail(BitmapSource source, string path, int maxWidth)
    {
        try
        {
            var scale = maxWidth / (double)source.PixelWidth;
            if (scale >= 1) scale = 1;
            var thumb = new TransformedBitmap(source, new System.Windows.Media.ScaleTransform(scale, scale));

            var folder = Path.Combine(Path.GetDirectoryName(path) ?? ".", "thumbs");
            Directory.CreateDirectory(folder);
            var target = Path.Combine(folder, Path.GetFileNameWithoutExtension(path) + "-thumb.png");

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(thumb));
            using var stream = File.Create(target);
            encoder.Save(stream);
            return target;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
