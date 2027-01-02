using System.Security.Cryptography;
using System.Text;
using SkiaSharp;

namespace Allam.Separation.Output;

/// <summary>
/// مصغّرة التصميم لقائمة «الملفات الأخيرة» (البند ٤٩ في جرد Color Sep Pro: الرئيسية عندهم
/// شبكة كروت بصورة مصغّرة، مش سطور نص).
///
/// المصغّرة بتتولد مرة واحدة وبتتخزن في مجلد كاش باسم مشتق من مسار الملف وتاريخ تعديله،
/// فإعادة فتح نفس التصميم مابتكلّفش فك ترميز تاني، وتعديل الملف بيعمل نسخة جديدة لوحده.
/// أي ملف مش صورة نقطية (SVG/PSD/PDF) بيرجع null — الشاشة بتعرض مكانها مربع فاضي،
/// ومش بنحاول نفكّه هنا لأن ده مسار مختلف لكل صيغة.
/// </summary>
public static class DesignThumbnail
{
    /// <summary>أقصى ضلع للمصغّرة بالبكسل — كفاية لكارت في القائمة وملف صغير على القرص.</summary>
    public const int DefaultMaxEdge = 160;

    /// <summary>
    /// مسار المصغّرة، وبيتولد لو مش موجود. بيرجع null لو الملف مش صورة مقروءة.
    /// </summary>
    public static string? GetOrCreate(string designPath, string cacheDirectory, int maxEdge = DefaultMaxEdge)
    {
        if (string.IsNullOrWhiteSpace(designPath) || !File.Exists(designPath)) return null;
        if (maxEdge < 16) maxEdge = 16;

        var cachePath = Path.Combine(cacheDirectory, CacheName(designPath));
        if (File.Exists(cachePath) && new FileInfo(cachePath).Length > 0) return cachePath;

        try
        {
            Directory.CreateDirectory(cacheDirectory);
            var bytes = Render(designPath, maxEdge);
            if (bytes is null) return null;
            // الكتابة على ملف مؤقت وبعدين نقل: مصغّرة نصها مكتوب أسوأ من مفيش مصغّرة.
            var temp = cachePath + ".tmp";
            File.WriteAllBytes(temp, bytes);
            File.Move(temp, cachePath, overwrite: true);
            return cachePath;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            throw new InvalidOperationException("thumb: " + ex.GetType().Name + " " + ex.Message, ex);
        }
    }

    /// <summary>اسم الملف في الكاش: المسار الكامل + وقت التعديل، من غير حروف ممنوعة.</summary>
    public static string CacheName(string designPath)
    {
        var full = Path.GetFullPath(designPath);
        var stamp = File.Exists(designPath) ? File.GetLastWriteTimeUtc(designPath).Ticks : 0;
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{full}|{stamp}"));
        return Convert.ToHexString(hash)[..24].ToLowerInvariant() + ".png";
    }

    /// <summary>
    /// بيفك الصورة ويصغّرها على كانفس بمقاس المصغّرة. الرسم بـ`DrawImage` على مستطيل
    /// (مش `Resize`) عشان ده API ثابت مش بيتغيّر بين إصدارات Skia.
    /// </summary>
    private static byte[]? Render(string designPath, int maxEdge)
    {
        using var full = SKBitmap.Decode(designPath);
        if (full is null || full.Width <= 0 || full.Height <= 0) return null;

        var scale = Math.Min(1.0, maxEdge / (double)Math.Max(full.Width, full.Height));
        var width = Math.Max(1, (int)Math.Round(full.Width * scale));
        var height = Math.Max(1, (int)Math.Round(full.Height * scale));

        using var target = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(target))
        {
            canvas.Clear(SKColors.Transparent);
            using var source = SKImage.FromBitmap(full);
            canvas.DrawImage(source, new SKRect(0, 0, width, height));
        }

        using var thumb = SKImage.FromBitmap(target);
        using var data = thumb.Encode(SKEncodedImageFormat.Png, 90);
        return data?.ToArray();
    }
}
