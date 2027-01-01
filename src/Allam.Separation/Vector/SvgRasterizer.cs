using System.Globalization;
using System.Xml.Linq;
using Allam.Separation.Core;
using SkiaSharp;

namespace Allam.Separation.Vector;

/// <summary>
/// إعدادات رسم المتجه: العرض المطبوع والدقة. البكسل بيتحسب بنفس معادلة الشبلونة
/// (<see cref="Mask.PrintPixels"/>) — عرض مم × دي بي آي ÷ ٢٥٫٤ — فالرسم بيقع على شبكة
/// الفيلم نفسها من غير أي تصغير بعد كده.
/// </summary>
public sealed record SvgRenderOptions(double WidthMm, double Dpi)
{
    /// <summary>لون الأرضية لما الملف ملهوش خلفية مرسومة. أبيض = ورق، والمحرك بيشيله كلون قماش.</summary>
    public Rgb Background { get; init; } = Rgb.White;

    /// <summary>
    /// ميزانية بكسل الفيلم الواحد. فوقها الدقة بتتقلل بخطوات لحد ما تدخل، والسبب بيتكتب
    /// في الملاحظات — قرار بيتاخد هنا مش رسالة رفض على المستخدم.
    /// </summary>
    public long MaxPixels { get; init; } = 150_000_000;

    /// <summary>سلّم الدقة اللي بيتنزل عليه لما المقاس يعدّي الميزانية.</summary>
    public static readonly double[] DpiLadder = { 720, 600, 480, 360 };
}

/// <summary>
/// نتيجة الرسم: صورة عند دقة الفيلم، أو أسباب الرفض بالنص. مفيش حالة «رسم نصّه صح»:
/// إما صورة كاملة أو رفض مكتوب.
/// </summary>
public sealed record SvgRenderResult(
    bool Ok,
    PixelBuffer? Image,
    IReadOnlyList<string> Problems,
    IReadOnlyList<string> Notes,
    double EffectiveDpi = 0)
{
    public string Message => string.Join(" · ", Problems);

    public static SvgRenderResult Refused(IEnumerable<string> problems, IEnumerable<string>? notes = null)
        => new(false, null, problems.ToList(), notes?.ToList() ?? new List<string>());
}

/// <summary>
/// راسم SVG: بيحوّل المسارات والألوان المسطّحة لبكسلات عند دقة الفيلم، ويسلّمها لمحرك
/// الفصل اللي شغال على الصور (SpotSeparator ← ProcessSeparator.Vector).
///
/// القراءة والتقييم والتنظيف من <see cref="SvgVectorReader"/> و<see cref="VectorPreflight"/>؛
/// هنا بس الخطوة الناقصة: هندسة المسار ← بكسل. مسارات Skia هي اللي بتفكك بيانات المسار
/// (M/L/H/V/C/S/Q/T/A/Z) وترسمها بقاعدة التعبئة الصح — مفيش فاكّ مسار تاني في المشروع.
///
/// **اللون بيتكتب سادة مش مخلوط:** كل شكل بيترسم لوحده على أرضية شفافة، والبكسل اللي تغطيته
/// ٥٠٪ أو أكتر بياخد لون الشكل بالظبط. الرسم بـAnti-aliasing بيتحدد بيه مكان الحد بدقة،
/// لكن الصورة اللي بتوصل للمحرك لونها من لوحة الملف — عشان كده فصل متجه فيه ٣ ألوان بيطلع
/// ٣ أحبار، مش ٦ أحبار نصّهم ألوان حواف مخلوطة.
///
/// المدعوم: path/rect/circle/ellipse/polygon/polyline/line · تعبئة مسطّحة (hex/rgb/أسماء) ·
/// حد (stroke) بسُمكه ووصله · transform (translate/scale/rotate/matrix/skew) · viewBox ·
/// fill-rule (nonzero/evenodd) · <c>g</c> بالوراثة.
/// المرفوض برسالة: تدرّج، صورة نقطية، قص/قناع، فلتر، نص، نمط (pattern)، <c>use</c>،
/// شفافية جزئية، وأكتر من <see cref="VectorPreflight.TooManyColors"/> لون.
/// </summary>
public static class SvgRasterizer
{
    /// <summary>وحدة SVG الافتراضية: بكسل = ١/٩٦ بوصة.</summary>
    public const double PixelsPerInch = 96.0;

    /// <summary>سقف أحبار المحرك الافتراضي (SeparationOptions.MaxColors) — فوقه بيتم الدمج.</summary>
    public const int InkCap = 8;

    /// <summary>تغطية البكسل اللي فوقها بيتحسب حبر. نفس عتبة محرك الفصل.</summary>
    private const int CoverThreshold = 128;

    private static readonly HashSet<string> ShapeElements = new(StringComparer.OrdinalIgnoreCase)
    {
        "path", "rect", "circle", "ellipse", "polygon", "polyline", "line",
    };

    /// <summary>عناصر مش بترسم حاجة بنفسها — بنعديها من غير ما نعدّها رفض.</summary>
    private static readonly HashSet<string> IgnorableElements = new(StringComparer.OrdinalIgnoreCase)
    {
        "defs", "style", "title", "desc", "metadata", "symbol", "marker", "pattern",
        "lineargradient", "radialgradient", "clippath", "mask", "filter", "font", "font-face",
    };

    public static SvgRenderResult Render(string path, SvgRenderOptions options)
    {
        try
        {
            using var stream = File.OpenRead(path);
            return Render(stream, options);
        }
        catch (Exception ex)
        {
            return SvgRenderResult.Refused(new[] { $"الملف مقروءش: {ex.Message}" });
        }
    }

    public static SvgRenderResult Render(Stream stream, SvgRenderOptions options)
        => Render(XDocument.Load(stream), options);

    public static SvgRenderResult Render(XDocument doc, SvgRenderOptions options)
    {
        var notes = new List<string>();
        var problems = new List<string>();

        var root = doc.Root;
        if (root is null || !root.Name.LocalName.Equals("svg", StringComparison.OrdinalIgnoreCase))
            return SvgRenderResult.Refused(new[] { "الملف مش SVG — مفيش عنصر <svg> في الجذر" });

        // ---- ١) الرفض قبل الرسم: رسم ناقص أسوأ من رفض مكتوب ----
        var art = SvgVectorReader.Read(doc);
        if (art.HasGradients)
            problems.Add("الملف فيه تدرّج — التدرّج بيتفصل بطريقة تانية. حوّله ألوان مسطّحة أو استخدم CMYK");
        if (art.HasRaster)
            problems.Add("فيه صورة نقطية جوه المتجه — افصلها لوحدها");
        if (art.HasClip)
            problems.Add("فيه قص أو قناع (clipPath/mask) — مش بيدخل الفصل المسطّح");
        if (art.HasFilter)
            problems.Add("فيه فلتر (ظل/تمويه) — النتيجة مش مسطّحة");
        if (art.HasText)
            problems.Add("فيه نص — حوّله مسارات الأول (Create Outlines)");
        if (art.DistinctFills > VectorPreflight.TooManyColors)
            problems.Add($"{art.DistinctFills} لون مسطّح — أكتر من {VectorPreflight.TooManyColors}. "
                         + "قلّل الألوان أو ادمج المتقارب الأول");
        else if (art.DistinctFills > InkCap)
            notes.Add($"{art.DistinctFills} لون مسطّح — المحرك بيقلّلهم لـ{InkCap} أحبار بالدمج "
                      + $"(نفس اللي بيحصل مع أي صورة نقطية)");

        foreach (var element in root.Descendants())
        {
            var name = element.Name.LocalName.ToLowerInvariant();
            if (name is "pattern" or "use")
            {
                problems.Add(name == "use"
                    ? "فيه عنصر <use> (نسخة من شكل) — بيتحوّل مسار في برنامج الرسم"
                    : "فيه نمط (pattern) بيتكرر — مش لون سادة");
            }

            if (PartialOpacity(element))
            {
                problems.Add("فيه شفافية جزئية (opacity/fill-opacity) — الحبر السادة مش بيعمل شفافية");
            }
        }

        if (problems.Count > 0) return SvgRenderResult.Refused(problems.Distinct());

        // ---- ٢) مقاس الصورة على شبكة الفيلم ----
        var frame = FrameOf(root, options, notes);
        if (frame is null)
            return SvgRenderResult.Refused(new[] { "مقاس الملف مش مفهوم — مفيش width/height ولا viewBox" });

        var (viewBox, widthPx, heightPx, effectiveDpi) = frame.Value;

        // نفس سقف الشبلونة في المحرك (Mask.MaxPlatePixels): رفض بالأرقام قبل أي حجز ذاكرة.
        if (widthPx >= Mask.MaxPlatePixels || heightPx >= Mask.MaxPlatePixels)
        {
            return SvgRenderResult.Refused(new[]
            {
                $"المقاس أكبر من سقف الشبلونة: {widthPx}×{heightPx} بكسل، والحد {Mask.MaxPlatePixels}. "
                + "قلّل عرض الطباعة أو الدقة",
            }, notes);
        }
        var image = new PixelBuffer(widthPx, heightPx, options.Dpi);
        image.Fill(options.Background);

        // بافر رسم واحد بعرض الصورة وارتفاع شريحة، بيتعاد استخدامه لكل شكل.
        // قبل كده كان كل شكل بيحجز SKBitmap بحجمه — خلفية الورقة لوحدها = ٢٧٠ ميجا على ٢٨٠مم.
        using var scratch = new ScratchBitmap(image.Width, Math.Min(BandRows, image.Height));

        var scale = widthPx / viewBox.Width;
        // (user − viewBox.min) × scale: التحويل أول بعدين التكبير.
        var device = Affine.Scale(scale, scale) * Affine.Translate(-viewBox.X, -viewBox.Y);

        // ---- ٣) الرسم بالترتيب (فوق بعض) ----
        var drawn = 0;
        var skipped = new List<string>();
        foreach (var child in root.Elements())
            drawn += Draw(child, device, scale, new Paint(), image, options, skipped, scratch, depth: 0);

        foreach (var skip in skipped.Distinct())
            notes.Add(skip);
        notes.Add($"{drawn} شكل اتّرسم على {widthPx}×{heightPx} بكسل عند {effectiveDpi:0} دي بي آي");
        if (drawn == 0)
            return SvgRenderResult.Refused(new[] { "مفيش شكل مسطّح اترسم — الملف فاضي أو كله عناصر مش مدعومة" }, notes);

        return new SvgRenderResult(true, image, Array.Empty<string>(), notes, effectiveDpi);
    }

    // ------------------------------------------------------------------ المقاس

    private readonly record struct ViewBox(double X, double Y, double Width, double Height);

    private static (ViewBox ViewBox, int WidthPx, int HeightPx, double Dpi)? FrameOf(XElement root,
        SvgRenderOptions options, List<string> notes)
    {
        var widthPx = 0.0;
        var heightPx = 0.0;
        var widthAttr = Length(root.Attribute("width"), PixelsPerInch);
        var heightAttr = Length(root.Attribute("height"), PixelsPerInch);
        if (widthAttr is > 0) widthPx = widthAttr.Value;
        if (heightAttr is > 0) heightPx = heightAttr.Value;

        ViewBox box;
        var raw = root.Attribute("viewBox")?.Value;
        if (!string.IsNullOrWhiteSpace(raw))
        {
            var parts = raw.Split(new[] { ' ', ',', '\t', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 4 &&
                double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var x) &&
                double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var y) &&
                double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var w) &&
                double.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var h) &&
                w > 0 && h > 0)
            {
                box = new ViewBox(x, y, w, h);
            }
            else
            {
                return null;
            }
        }
        else if (widthPx > 0 && heightPx > 0)
        {
            box = new ViewBox(0, 0, widthPx, heightPx);
        }
        else
        {
            return null;
        }

        // العرض المطلوب من إعداد الطباعة — نفس معادلة الشبلونة.
        var dpi = options.Dpi > 0 ? options.Dpi : 300;
        var widthMm = options.WidthMm > 0 ? options.WidthMm : 0;
        if (widthMm <= 0)
        {
            // مفيش عرض مطبوع: نستخدم مقاس الملف نفسه لو بالمليمتر، وإلا ٢٨٠ زي الافتراضي.
            widthMm = 280;
            notes.Add($"عرض الطباعة مش محدد — اترسم على {widthMm:0} مم");
        }

        var aspect = box.Height / box.Width;
        var requestedDpi = dpi;

        // ميزانية البكسل: ننزل سلّم الدقة (٧٢٠ ← ٦٠٠ ← ٤٨٠ ← ٣٦٠) لحد ما المقاس يدخل.
        // الرقم اللي المستخدم بيشوفه هو الدقة الفعلية — والمحرك بيفصل بنفس الرقم.
        foreach (var step in SvgRenderOptions.DpiLadder.Where(d => d <= requestedDpi + 0.01))
        {
            dpi = step;
            var candidateWidth = (int)Math.Clamp(Math.Round(widthMm / 25.4 * dpi), 1, int.MaxValue);
            var candidateHeight = (int)Math.Clamp(Math.Round(candidateWidth * aspect), 1, int.MaxValue);
            if ((long)candidateWidth * candidateHeight <= options.MaxPixels)
            {
                if (Math.Abs(dpi - requestedDpi) > 0.01)
                    notes.Add($"المقاس كبير، اتعمل على {dpi:0} دي بي آي بدل {requestedDpi:0}.");
                return (box, candidateWidth, candidateHeight, dpi);
            }
        }

        // ولا أضغر دقة دخلت: نرفض بالأرقام بدل ما نحجز ذاكرة أكبر من الميزانية.
        var smallestWidth = (int)Math.Round(widthMm / 25.4 * SvgRenderOptions.DpiLadder[^1]);
        var smallestHeight = (int)Math.Round(smallestWidth * aspect);
        notes.Add($"المقاس كبير حتى على {SvgRenderOptions.DpiLadder[^1]:0} دي بي آي: {smallestWidth}×{smallestHeight} بكسل.");
        return (box, smallestWidth, smallestHeight, SvgRenderOptions.DpiLadder[^1]);
    }

    // ------------------------------------------------------------------ الرسم

    private sealed class Paint
    {
        public Rgb? Fill = Rgb.Black;
        public bool HasFill = true;
        public Rgb? Stroke;
        public double StrokeWidth = 1;
        public SKStrokeJoin Join = SKStrokeJoin.Miter;
        public SKStrokeCap Cap = SKStrokeCap.Butt;
        public double MiterLimit = 4;
        public bool EvenOdd;
        public bool Visible = true;

        public Paint Clone() => (Paint)MemberwiseClone();
    }

    private static int Draw(XElement element, Affine parent, double rootScale, Paint inherited,
        PixelBuffer image, SvgRenderOptions options, List<string> skipped, ScratchBitmap scratch, int depth)
    {
        if (depth > 32) return 0;
        var name = element.Name.LocalName.ToLowerInvariant();

        var style = element.Attribute("style")?.Value;
        if (ReadStyle(style, "display") is { } display && display.Equals("none", StringComparison.OrdinalIgnoreCase))
            return 0;
        if (ReadStyle(style, "visibility") is { } visibility &&
            visibility.Equals("hidden", StringComparison.OrdinalIgnoreCase))
            return 0;

        if (name is "g" or "svg" or "a")
        {
            var paint = ApplyStyle(element, inherited);
            var local = parent * TransformOf(element.Attribute("transform")?.Value);
            var drawn = 0;
            foreach (var child in element.Elements())
                drawn += Draw(child, local, rootScale, paint, image, options, skipped, scratch, depth + 1);
            return drawn;
        }

        if (IgnorableElements.Contains(name)) return 0;
        if (!ShapeElements.Contains(name))
        {
            skipped.Add($"<{name}> مش مدعوم — اتخطى");
            return 0;
        }

        var state = ApplyStyle(element, inherited);
        if (!state.Visible) return 0;

        var matrix = parent * TransformOf(element.Attribute("transform")?.Value);
        using var path = PathOf(element, name);
        if (path is null) return 0;

        var shapeScale = Math.Sqrt(Math.Abs(matrix.Determinant));
        var painted = 0;

        if (state.HasFill && state.Fill is { } fill)
        {
            path.FillType = state.EvenOdd ? SKPathFillType.EvenOdd : SKPathFillType.Winding;
            painted += PaintShape(path, matrix, fill, null, 0, state, image, scratch);
        }

        if (state.Stroke is { } stroke && state.StrokeWidth > 0)
        {
            // خط أرفع من بكسل واحد بيتحوّل لبكسل واحد: العتبة اللي بعد الرسم كانت بتاكله.
            var deviceWidth = Math.Max(1.0, state.StrokeWidth * shapeScale);
            painted += PaintShape(path, matrix, stroke, stroke, deviceWidth, state, image, scratch);
        }

        return painted > 0 ? 1 : 0;
    }

    /// <summary>
    /// بترسم شكل واحد على أرضية شفافة بحجم حدوده، وبتاخد منه البكسلات اللي تغطيتها
    /// ٥٠٪ أو أكتر بلونه السادة. الرسم لوحده لكل شكل هو اللي بيمنع ألوان الحواف المخلوطة
    /// من إنها تبقى أحبار زيادة في الفصل.
    /// </summary>
    private static int PaintShape(SKPath userPath, Affine matrix, Rgb color, Rgb? strokeColor,
        double strokeWidth, Paint state, PixelBuffer image, ScratchBitmap scratch)
    {
        using var devicePath = new SKPath(userPath);
        devicePath.Transform(matrix.ToSkia());

        var bounds = devicePath.Bounds;
        if (strokeColor is not null)
        {
            var half = (float)(strokeWidth / 2 + 2);
            bounds.Inflate(half, half);
        }

        var left = (int)Math.Floor(bounds.Left);
        var top = (int)Math.Floor(bounds.Top);
        var right = (int)Math.Ceiling(bounds.Right);
        var bottom = (int)Math.Ceiling(bounds.Bottom);

        left = Math.Max(left, 0);
        top = Math.Max(top, 0);
        right = Math.Min(right, image.Width);
        bottom = Math.Min(bottom, image.Height);
        if (right <= left || bottom <= top) return 0;

        var width = right - left;
        var height = bottom - top;

        var covered = 0;
        var band = scratch.Rows;
        for (var bandTop = 0; bandTop < height; bandTop += band)
        {
            var rows = Math.Min(band, height - bandTop);
            var bitmap = scratch.Bitmap;
            using (var canvas = new SKCanvas(bitmap))
            {
                canvas.Clear(SKColors.Transparent);
                canvas.Translate(0, -(top + bandTop));
                using var paint = new SKPaint
                {
                    Color = SKColors.White,
                    IsAntialias = true,
                    Style = strokeColor is null ? SKPaintStyle.Fill : SKPaintStyle.Stroke,
                };
                if (strokeColor is not null)
                {
                    paint.StrokeWidth = (float)strokeWidth;
                    paint.StrokeJoin = state.Join;
                    paint.StrokeCap = state.Cap;
                    paint.StrokeMiter = (float)state.MiterLimit;
                }

                canvas.DrawPath(devicePath, paint);
            }

            // نسخ خام لبايتات BGRA في بافر واحد مُعاد استخدامه (مفيش SKColor[] لكل شريحة).
            var needed = scratch.Width * rows * 4;
            System.Runtime.InteropServices.Marshal.Copy(bitmap.GetPixels(), scratch.Bytes, 0, needed);
            var stride = scratch.Width * 4;
            for (var y = 0; y < rows; y++)
            {
                var row = y * stride;
                var targetRow = top + bandTop + y;
                for (var x = left; x < right; x++)
                {
                    if (scratch.Bytes[row + x * 4 + 3] < CoverThreshold) continue;
                    image.SetRgb(x, targetRow, color);
                    covered++;
                }
            }
        }

        return covered;
    }

    // ------------------------------------------------------------------ الهندسة

    private static SKPath? PathOf(XElement element, string name)
    {
        var path = new SKPath();
        switch (name)
        {
            case "path":
            {
                var data = element.Attribute("d")?.Value;
                if (string.IsNullOrWhiteSpace(data)) return null;
                SKPath? parsed;
                try
                {
                    parsed = SKPath.ParseSvgPathData(data);
                }
                catch (Exception)
                {
                    return null;
                }

                if (parsed is null) return null;
                path.Dispose();
                return parsed;
            }
            case "rect":
            {
                var x = Num(element, "x");
                var y = Num(element, "y");
                var w = Num(element, "width");
                var h = Num(element, "height");
                if (w <= 0 || h <= 0) return null;
                var rx = Num(element, "rx");
                var ry = Num(element, "ry");
                if (rx > 0 || ry > 0)
                {
                    if (rx <= 0) rx = ry;
                    if (ry <= 0) ry = rx;
                    using var round = new SKRoundRect(new SKRect((float)x, (float)y, (float)(x + w), (float)(y + h)),
                        (float)Math.Min(rx, w / 2), (float)Math.Min(ry, h / 2));
                    path.AddRoundRect(round);
                }
                else
                {
                    path.AddRect(new SKRect((float)x, (float)y, (float)(x + w), (float)(y + h)));
                }

                return path;
            }
            case "circle":
            {
                var r = Num(element, "r");
                if (r <= 0) return null;
                path.AddCircle((float)Num(element, "cx"), (float)Num(element, "cy"), (float)r);
                return path;
            }
            case "ellipse":
            {
                var rx = Num(element, "rx");
                var ry = Num(element, "ry");
                if (rx <= 0 || ry <= 0) return null;
                var cx = Num(element, "cx");
                var cy = Num(element, "cy");
                path.AddOval(new SKRect((float)(cx - rx), (float)(cy - ry), (float)(cx + rx), (float)(cy + ry)));
                return path;
            }
            case "polygon":
            case "polyline":
            {
                var points = Numbers(element.Attribute("points")?.Value);
                if (points.Count < 4) return null;
                path.MoveTo((float)points[0], (float)points[1]);
                for (var i = 2; i + 1 < points.Count; i += 2)
                    path.LineTo((float)points[i], (float)points[i + 1]);
                if (name == "polygon") path.Close();
                return path;
            }
            case "line":
            {
                path.MoveTo((float)Num(element, "x1"), (float)Num(element, "y1"));
                path.LineTo((float)Num(element, "x2"), (float)Num(element, "y2"));
                return path;
            }
            default:
                return null;
        }
    }

    private static Paint ApplyStyle(XElement element, Paint inherited)
    {
        var paint = inherited.Clone();
        var style = element.Attribute("style")?.Value;

        var fill = ReadStyle(style, "fill") ?? element.Attribute("fill")?.Value;
        if (fill is not null)
        {
            fill = fill.Trim();
            if (fill.Equals("none", StringComparison.OrdinalIgnoreCase))
            {
                paint.HasFill = false;
                paint.Fill = null;
            }
            else if (SvgVectorReader.TryParse(fill, out var color))
            {
                paint.HasFill = true;
                paint.Fill = color;
            }
        }

        var stroke = ReadStyle(style, "stroke") ?? element.Attribute("stroke")?.Value;
        if (stroke is not null)
        {
            stroke = stroke.Trim();
            paint.Stroke = stroke.Equals("none", StringComparison.OrdinalIgnoreCase) ? null
                : SvgVectorReader.TryParse(stroke, out var strokeColor) ? strokeColor : paint.Stroke;
        }

        var strokeWidth = ReadStyle(style, "stroke-width") ?? element.Attribute("stroke-width")?.Value;
        if (strokeWidth is not null && double.TryParse(strokeWidth.Trim().TrimEnd('p', 'x'),
                NumberStyles.Float, CultureInfo.InvariantCulture, out var width) && width >= 0)
            paint.StrokeWidth = width;

        var join = ReadStyle(style, "stroke-linejoin") ?? element.Attribute("stroke-linejoin")?.Value;
        if (join is not null)
        {
            paint.Join = join.Trim().ToLowerInvariant() switch
            {
                "round" => SKStrokeJoin.Round,
                "bevel" => SKStrokeJoin.Bevel,
                _ => SKStrokeJoin.Miter,
            };
        }

        var cap = ReadStyle(style, "stroke-linecap") ?? element.Attribute("stroke-linecap")?.Value;
        if (cap is not null)
        {
            paint.Cap = cap.Trim().ToLowerInvariant() switch
            {
                "round" => SKStrokeCap.Round,
                "square" => SKStrokeCap.Square,
                _ => SKStrokeCap.Butt,
            };
        }

        var rule = ReadStyle(style, "fill-rule") ?? element.Attribute("fill-rule")?.Value;
        if (rule is not null)
            paint.EvenOdd = rule.Trim().Equals("evenodd", StringComparison.OrdinalIgnoreCase);

        var visible = ReadStyle(style, "visibility") ?? element.Attribute("visibility")?.Value;
        if (visible is not null)
            paint.Visible = !visible.Trim().Equals("hidden", StringComparison.OrdinalIgnoreCase);

        return paint;
    }

    private static bool PartialOpacity(XElement element)
    {
        foreach (var attribute in new[] { "opacity", "fill-opacity", "stroke-opacity" })
        {
            var raw = ReadStyle(element.Attribute("style")?.Value, attribute) ?? element.Attribute(attribute)?.Value;
            if (raw is null) continue;
            if (!double.TryParse(raw.Trim().TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture,
                    out var value)) continue;
            if (raw.Contains('%')) value /= 100;
            if (value < 0.999) return true;
        }

        return false;
    }

    private static string? ReadStyle(string? style, string key)
    {
        if (string.IsNullOrWhiteSpace(style)) return null;
        foreach (var part in style.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var split = part.IndexOf(':');
            if (split <= 0) continue;
            if (part[..split].Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
                return part[(split + 1)..].Trim();
        }

        return null;
    }

    private static double Num(XElement element, string name)
    {
        var raw = element.Attribute(name)?.Value;
        return double.TryParse(raw?.Trim().TrimEnd('p', 'x'), NumberStyles.Float, CultureInfo.InvariantCulture,
            out var value)
            ? value
            : 0;
    }

    private static List<double> Numbers(string? raw)
    {
        var result = new List<double>();
        if (string.IsNullOrWhiteSpace(raw)) return result;
        foreach (var part in raw.Split(new[] { ' ', ',', '\t', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries))
            if (double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
                result.Add(value);
        return result;
    }

    /// <summary>طول بوحدة SVG ← وحدات المستخدم (px). النسبة المئوية على أساس مرجع مش معروف = مرفوضة.</summary>
    private static double? Length(XAttribute? attribute, double percentOf)
    {
        var raw = attribute?.Value?.Trim();
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var units = new (string Suffix, double Factor)[]
        {
            ("mm", PixelsPerInch / 25.4), ("cm", PixelsPerInch / 2.54), ("in", PixelsPerInch),
            ("pt", PixelsPerInch / 72.0), ("pc", PixelsPerInch / 6.0), ("px", 1.0), ("", 1.0),
        };
        foreach (var (suffix, factor) in units)
        {
            if (suffix.Length > 0 && !raw.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) continue;
            var number = suffix.Length > 0 ? raw[..^suffix.Length] : raw;
            if (!double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)) continue;
            return value * factor;
        }

        return null;
    }

    private static Affine TransformOf(string? raw)
    {
        var matrix = Affine.Identity;
        if (string.IsNullOrWhiteSpace(raw)) return matrix;
        var index = 0;
        while (index < raw.Length)
        {
            var open = raw.IndexOf('(', index);
            if (open < 0) break;
            var close = raw.IndexOf(')', open + 1);
            if (close < 0) break;
            var name = raw[index..open].Trim().Trim(',').Trim().ToLowerInvariant();
            var args = Numbers(raw[(open + 1)..close]);
            index = close + 1;

            Affine step = name switch
            {
                "translate" => Affine.Translate(args.Count > 0 ? args[0] : 0, args.Count > 1 ? args[1] : 0),
                "scale" => args.Count switch
                {
                    0 => Affine.Identity,
                    1 => Affine.Scale(args[0], args[0]),
                    _ => Affine.Scale(args[0], args[1]),
                },
                "rotate" => args.Count >= 3
                    ? Affine.Translate(args[1], args[2]) * Affine.Rotate(args[0]) * Affine.Translate(-args[1], -args[2])
                    : Affine.Rotate(args.Count > 0 ? args[0] : 0),
                "skewx" => Affine.Skew(Math.Tan((args.Count > 0 ? args[0] : 0) * Math.PI / 180), 0),
                "skewy" => Affine.Skew(0, Math.Tan((args.Count > 0 ? args[0] : 0) * Math.PI / 180)),
                "matrix" when args.Count >= 6 => new Affine(args[0], args[2], args[4], args[1], args[3], args[5]),
                _ => Affine.Identity,
            };
            matrix *= step;
        }

        return matrix;
    }

    /// <summary>ارتفاع شريحة الرسم بالصف — البافر بيتحجز مرة واحدة بالحجم ده ويتعاد استخدامه.</summary>
    private const int BandRows = 1024;

    /// <summary>
    /// بافر رسم واحد بيتعاد استخدامه لكل شكل: بعرض الصورة وارتفاع شريحة.
    /// الحجز مرة واحدة بيمنع ٢٧٠ ميجا لكل شكل (خلفية الورقة) ويمنع تقلّب الـLOH من بافر جديد لكل شريحة.
    /// </summary>
    private sealed class ScratchBitmap : IDisposable
    {
        public ScratchBitmap(int width, int rows)
        {
            Rows = Math.Max(1, rows);
            Width = Math.Max(1, width);
            Bitmap = new SKBitmap(new SKImageInfo(Width, Rows, SKColorType.Bgra8888, SKAlphaType.Premul));
            // بافر بايت واحد بيتعاد استخدامه: SKBitmap.Pixels بيعمل SKColor[] جديد لكل شريحة،
            // وده كان بيضخّم الـLOH في كل شكل (٢٨ ميجا × عدد الشرائح).
            Bytes = new byte[Width * Rows * 4];
        }

        public SKBitmap Bitmap { get; }

        public byte[] Bytes { get; }

        public int Width { get; }

        public int Rows { get; }

        public void Dispose() => Bitmap.Dispose();
    }

    /// <summary>مصفوفة ٢×٣ بسيطة — عشان ترتيب التحويلات يبقى واضح ومش معتمد على API مكتبة.</summary>
    private readonly record struct Affine(double A, double B, double C, double D, double E, double F)
    {
        // الترتيب هنا هو ترتيب SVG نفسه: (a,b,c,d,e,f) — x' = a·x + c·y + e و y' = b·x + d·y + f.
        public static readonly Affine Identity = new(1, 0, 0, 1, 0, 0);

        public static Affine Translate(double x, double y) => new(1, 0, 0, 1, x, y);

        public static Affine Scale(double x, double y) => new(x, 0, 0, y, 0, 0);

        public static Affine Rotate(double degrees)
        {
            var r = degrees * Math.PI / 180;
            return new Affine(Math.Cos(r), Math.Sin(r), -Math.Sin(r), Math.Cos(r), 0, 0);
        }

        public static Affine Skew(double x, double y) => new(1, y, x, 1, 0, 0);

        public double Determinant => A * D - B * C;

        /// <summary>تركيب: النتيجة بتطبّق <paramref name="other"/> الأول بعدين <paramref name="this"/>.</summary>
        public static Affine operator *(Affine m, Affine n) => new(
            m.A * n.A + m.C * n.B,
            m.B * n.A + m.D * n.B,
            m.A * n.C + m.C * n.D,
            m.B * n.C + m.D * n.D,
            m.A * n.E + m.C * n.F + m.E,
            m.B * n.E + m.D * n.F + m.F);

        public SKMatrix ToSkia() => new()
        {
            ScaleX = (float)A,
            SkewX = (float)C,
            TransX = (float)E,
            SkewY = (float)B,
            ScaleY = (float)D,
            TransY = (float)F,
            Persp0 = 0,
            Persp1 = 0,
            Persp2 = 1,
        };
    }
}
