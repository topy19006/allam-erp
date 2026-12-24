using SkiaSharp;

namespace AllamErp.Infrastructure.Reporting.Paper;

/// <summary>قطعة من التصميم جاهزة للطبع: بكسل مونوكروم + مقاسها الحقيقي بالسنتيمتر.</summary>
public sealed record ArtworkTile(byte[] Png, float WidthMm, float HeightMm, int Columns, int Rows,
    int Column, int Row, bool HasOverlapRight, bool HasOverlapBottom);

/// <summary>
/// صور التصميم للفيلم: عتبة مونوكروم (بكسلات ٠ أو ٢٥٥ بس — مفيش رمادي ومفيش anti-aliasing)،
/// وتقطيع ١:١ على مقاس الورق من غير أي تصغير. لو التصميم أكبر من الورقة بيتقسم بجزء متداخل،
/// ولو أصغر بيتطبع بمقاسه الحقيقي في النص.
/// </summary>
public static class PaperArtwork
{
    /// <summary>عتبة الفيلم: كل بكسل أغمق من ٥٠٪ يبقى أسود، والفاتح يبقى أبيض.</summary>
    public const byte DefaultThreshold = 128;

    /// <summary>أقصى عرض بالبكسل بعد التقطيع — يحمي الذاكرة في التصاميم الكبيرة.</summary>
    private const int MaxTilePixels = 12_000;

    /// <summary>
    /// يقرأ ملف التصميم ويحوّله لبكسلات أسود/أبيض. بيرجّع null لو الملف مش صورة مقروءة
    /// (PDF / AI / EPS) — ساعتها الورقة بتطبع تنبيه بدل صورة فاضية.
    /// </summary>
    public static byte[]? Monochrome(byte[] source, byte threshold = DefaultThreshold)
    {
        using var bitmap = SKBitmap.Decode(source);
        if (bitmap is null) return null;

        using var gray = new SKBitmap(bitmap.Width, bitmap.Height, SKColorType.Bgra8888, SKAlphaType.Opaque);
        using (var canvas = new SKCanvas(gray))
        {
            canvas.Clear(SKColors.White);
            using var paint = new SKPaint { Color = SKColors.White };
            canvas.DrawBitmap(bitmap, 0, 0, paint);
        }

        using var result = new SKBitmap(gray.Width, gray.Height, SKColorType.Bgra8888, SKAlphaType.Opaque);
        var sourcePixels = gray.Pixels;
        var targetPixels = result.Pixels;

        for (var i = 0; i < sourcePixels.Length; i += 4)
        {
            // تدرّج رمادي بسيط (٣٠٪ أحمر + ٥٩٪ أخضر + ١١٪ أزرق)، وبعدها عتبة صلبة: أسود أو أبيض.
            var luminance = (sourcePixels[i + 2] * 0.30f) + (sourcePixels[i + 1] * 0.59f) + (sourcePixels[i] * 0.11f);
            var ink = luminance < threshold ? (byte)0 : (byte)255;

            // ترتيب البايتات في Skia هو BGRA.
            targetPixels[i] = ink;
            targetPixels[i + 1] = ink;
            targetPixels[i + 2] = ink;
            targetPixels[i + 3] = 255;
        }

        result.Pixels = targetPixels;

        using var image = SKImage.FromBitmap(result);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data?.ToArray();
    }

    /// <summary>
    /// بيقطّع التصميم لأجزاء بمقاس الطبع الحقيقي (١:١). الجزء بيتكرر بتداخل بالمليمتر،
    /// وكل جزء بيرجّع موضعه عشان الورقة تكتب «الجزء ١ من ٢» وعلامات الريجستري.
    /// </summary>
    public static IReadOnlyList<ArtworkTile> Tiles(byte[] monochromePng, float widthMm, float heightMm,
        float pageWidthMm, float pageHeightMm, float overlapMm)
    {
        using var bitmap = SKBitmap.Decode(monochromePng);
        if (bitmap is null) return Array.Empty<ArtworkTile>();

        var mmPerPixelX = widthMm / bitmap.Width;
        var mmPerPixelY = heightMm / bitmap.Height;

        // كم بكسل يساوي عرض/ارتفاع الجزء، والتداخل بين الأجزاء.
        var tileWidthPx = Math.Min(bitmap.Width, (int)Math.Round(pageWidthMm / mmPerPixelX));
        var tileHeightPx = Math.Min(bitmap.Height, (int)Math.Round(pageHeightMm / mmPerPixelY));
        var overlapX = Math.Max(0, (int)Math.Round(overlapMm / mmPerPixelX));
        var overlapY = Math.Max(0, (int)Math.Round(overlapMm / mmPerPixelY));

        var stepX = Math.Max(1, tileWidthPx - overlapX);
        var stepY = Math.Max(1, tileHeightPx - overlapY);
        var columns = (int)Math.Ceiling((double)(bitmap.Width - overlapX) / stepX);
        var rows = (int)Math.Ceiling((double)(bitmap.Height - overlapY) / stepY);
        if (columns <= 0) columns = 1;
        if (rows <= 0) rows = 1;

        var tiles = new List<ArtworkTile>();
        for (var row = 0; row < rows; row++)
        {
            for (var column = 0; column < columns; column++)
            {
                var x = column * stepX;
                var y = row * stepY;
                var width = Math.Min(tileWidthPx, bitmap.Width - x);
                var height = Math.Min(tileHeightPx, bitmap.Height - y);
                if (width <= 0 || height <= 0) continue;

                using var tile = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque);
                using (var canvas = new SKCanvas(tile))
                {
                    canvas.Clear(SKColors.White);
                    canvas.DrawBitmap(bitmap, new SKRect(x, y, x + width, y + height),
                        new SKRect(0, 0, width, height));
                }

                using var image = SKImage.FromBitmap(tile);
                using var data = image.Encode(SKEncodedImageFormat.Png, 100);
                if (data is null) continue;

                tiles.Add(new ArtworkTile(data.ToArray(), width * mmPerPixelX, height * mmPerPixelY,
                    columns, rows, column + 1, row + 1,
                    HasOverlapRight: column < columns - 1,
                    HasOverlapBottom: row < rows - 1));
            }
        }

        return tiles;
    }

    /// <summary>دقة الصورة الفعلية عند الطبع بالمقاس الحقيقي — بتتكتب على ورقة الفيلم.</summary>
    public static int EffectiveDpi(byte[] monochromePng, float widthMm)
    {
        using var bitmap = SKBitmap.Decode(monochromePng);
        if (bitmap is null || widthMm <= 0) return 0;
        return (int)Math.Round(bitmap.Width / (widthMm / 25.4f));
    }

    /// <summary>هل الصورة فيها أي بكسل أسود؟ (عشان نتأكد إن الفيلم مش ورقة بيضاء).</summary>
    public static bool HasInk(byte[] monochromePng, out double coveragePercent)
    {
        coveragePercent = 0;
        using var bitmap = SKBitmap.Decode(monochromePng);
        if (bitmap is null) return false;

        var pixels = bitmap.Pixels;
        var dark = 0;
        var total = 0;
        for (var i = 0; i < pixels.Length; i += 4)
        {
            total++;
            if (pixels[i] < 128) dark++;
        }

        coveragePercent = total == 0 ? 0 : dark * 100.0 / total;
        return dark > 0;
    }

    /// <summary>حماية من التصاميم الضخمة: هل أبعاد الصورة أكبر من الحد الآمن للتقطيع؟</summary>
    public static bool IsTooLarge(byte[] source) =>
        SKBitmap.Decode(source) is { } bitmap && (bitmap.Width > MaxTilePixels || bitmap.Height > MaxTilePixels);
}
