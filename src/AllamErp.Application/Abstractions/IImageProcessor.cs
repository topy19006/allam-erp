namespace AllamErp.Application.Abstractions;

/// <summary>نتيجة ضغط صورة مرفق (بند ٨٧).</summary>
public sealed record ImageCompressionResult(long OriginalBytes, long CompressedBytes, string? ThumbnailPath)
{
    public double SavedPercent => OriginalBytes <= 0
        ? 0
        : Math.Round((OriginalBytes - CompressedBytes) * 100d / OriginalBytes, 1);
}

/// <summary>
/// ضغط الصور والمرفقات: أقصى عرض ١٦٠٠px + مصغّر للعرض السريع.
/// التنفيذ في طبقة الواجهة لأن معالجة الصور بتعتمد على ويندوز.
/// </summary>
public interface IImageProcessor
{
    bool IsImage(string path);

    /// <summary>بيضغط الصورة في مكانها (أو بجانبها لو الملف مقفول) ويرجّع المقاسات + مسار المصغّر.</summary>
    ImageCompressionResult Compress(string path, int maxWidth = 1600);
}
