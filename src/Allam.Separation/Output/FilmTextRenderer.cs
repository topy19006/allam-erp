using Allam.Separation.Core;
using AllamErp.Shared;
using SkiaSharp;
using SkiaSharp.HarfBuzz;

namespace Allam.Separation.Output;

/// <summary>
/// كتابة نص على الفيلم بخط حقيقي مع تشكيل عربي (الحروف بتتوصل).
/// الخط بيتحمّل من ملف — التطبيق بيشحن خط عربي مرخّص، ولو الملف مش موجود
/// بيرجع للخط النقطي المدمج اللي بيعرف لاتيني وأرقام بس.
/// </summary>
public sealed class FilmTextRenderer : IDisposable
{
    private readonly SKTypeface? _typeface;
    private readonly SKTypeface? _latinTypeface;
    private readonly SKFont? _font;

    public FilmTextRenderer(string? fontPath, double dpi, string? latinFontPath = null)
    {
        Dpi = dpi;
        if (!string.IsNullOrWhiteSpace(fontPath) && File.Exists(fontPath))
            _typeface = SKTypeface.FromFile(fontPath);
        if (!string.IsNullOrWhiteSpace(latinFontPath) && File.Exists(latinFontPath))
            _latinTypeface = SKTypeface.FromFile(latinFontPath);
        if (_typeface is null) return;
        _font = new SKFont(_typeface, 100) { Subpixel = true, Edging = SKFontEdging.Antialias };
    }

    public double Dpi { get; }
    public bool HasFont => _font is not null;

    /// <summary>
    /// يرسم النص بحيث ارتفاع الحرف = heightMm.
    /// الاسم العربي والكود اللاتيني بيتكتبوا كتشكيلتين منفصلتين: العربي من اليمين
    /// للشمال، والكود من الشمال لليمين — وإلا الترتيب بيتقلب والأرقام تطلع مربعات.
    /// </summary>
    public int Draw(PixelBuffer target, string text, int x, int y, double heightMm)
    {
        if (_font is null) return 0;
        text = BidiText.Clean(text);
        var size = (float)(heightMm / 25.4 * Dpi);
        using var sized = new SKFont(_typeface, size) { Subpixel = false, Edging = SKFontEdging.Antialias };
        using var shaper = new SKShaper(_typeface);
        var width = DrawRun(target, shaper, sized, text, x, y, size);
        return width;
    }

    /// <summary>اسم الحبر عربي، والكود لاتيني — كل واحد بيتشكّل في اتجاهه.</summary>
    public int DrawInkLabel(PixelBuffer target, string inkName, string hexCode, int x, int y, double heightMm)
    {
        if (_font is null) return 0;
        // علامات الاتجاه المخفية بتتشال قبل التشكيل — الاسم اللي على الفيلم مايعتمدش على
        // سلوك مكتبة التشكيل مع حروف مش بترسم.
        inkName = BidiText.Clean(inkName);
        hexCode = BidiText.Clean(hexCode);
        var size = (float)(heightMm / 25.4 * Dpi);
        using var sized = new SKFont(_typeface, size) { Subpixel = false, Edging = SKFontEdging.Antialias };
        using var shaper = new SKShaper(_typeface);

        var nameWidth = DrawRun(target, shaper, sized, inkName, x, y, size);
        var gap = (int)Math.Round(size * 0.6);
        var codeX = x + nameWidth + gap;
        // الكود اللاتيني بيتكتب بخط لاتيني: الخط العربي مفيهوش # ولا حروف A-F.
        var code = hexCode.TrimStart('#').ToUpperInvariant();
        var codeWidth = _latinTypeface is null
            ? DrawRun(target, shaper, sized, code, codeX, y, size)
            : DrawLatinRun(target, code, codeX, y, size);
        return nameWidth + gap + codeWidth;
    }

    private int DrawLatinRun(PixelBuffer target, string run, int x, int y, float size)
    {
        using var font = new SKFont(_latinTypeface, size) { Subpixel = false, Edging = SKFontEdging.Antialias };
        using var shaper = new SKShaper(_latinTypeface!);
        return DrawRun(target, shaper, font, run, x, y, size);
    }

    private int DrawRun(PixelBuffer target, SKShaper shaper, SKFont font, string run, int x, int y, float size)
    {
        var result = shaper.Shape(run, font);
        var width = (int)Math.Ceiling(result.Width);
        var height = (int)Math.Ceiling(size * 1.6);

        var info = new SKImageInfo(Math.Max(1, width + 8), Math.Max(1, height + 8), SKColorType.Bgra8888,
            SKAlphaType.Premul);
        using var bitmap = new SKBitmap(info);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Transparent);
            using var paint = new SKPaint { Color = SKColors.Black, IsAntialias = true };
            canvas.DrawShapedText(shaper, run, 4, size * 1.15f, SKTextAlign.Left, font, paint);
        }

        for (var py = 0; py < bitmap.Height; py++)
            for (var px = 0; px < bitmap.Width; px++)
            {
                var c = bitmap.GetPixel(px, py);
                if (c.Alpha < 128) continue;
                var tx = x + px;
                var ty = y + py;
                if (tx < 0 || ty < 0 || tx >= target.Width || ty >= target.Height) continue;
                target.SetRgb(tx, ty, Rgb.Black);
            }

        return width;
    }

    public void Dispose()
    {
        _font?.Dispose();
        _typeface?.Dispose();
        _latinTypeface?.Dispose();
    }
}
