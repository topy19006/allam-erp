using Allam.Separation.Colors;
using Allam.Separation.Core;
using Allam.Separation.Trace;

namespace Allam.Separation.Pipeline;

/// <summary>إعدادات إزالة الخلفية على مستوى الفيكتور (بعد التتبع، قبل عدّ الألوان).</summary>
public sealed class VectorBackgroundOptions
{
    public bool Enabled { get; set; } = true;

    /// <summary>إعدادات إزالة الخلفية على الراستر — بتُستخدم هنا لمعرفة لون الخلفية وماسك المقدمة بس.</summary>
    public BackgroundOptions Raster { get; set; } = new();

    /// <summary>تسامح مطابقة لون الشكل للون الخلفية (DeltaE2000).</summary>
    public double ColorToleranceDeltaE { get; set; } = 14;

    /// <summary>تسامح «الشكل لامس حدود الصفحة» بالملّيمتر.</summary>
    public double BorderToleranceMm { get; set; } = 0.8;

    /// <summary>أقل نسبة من نقاط حد الشكل لازم تكون بره ماسك المقدمة عشان الشكل يتحسب خلفية.</summary>
    public double OutsideForegroundShare { get; set; } = 0.9;

    public VectorBackgroundOptions Clone() => new()
    {
        Enabled = Enabled,
        Raster = Raster.Clone(),
        ColorToleranceDeltaE = ColorToleranceDeltaE,
        BorderToleranceMm = BorderToleranceMm,
        OutsideForegroundShare = OutsideForegroundShare,
    };
}

public sealed class VectorBackgroundResult
{
    public required VectorDocument Document { get; init; }
    public Rgb? BackgroundColor { get; init; }
    public int ShapesRemoved { get; init; }
    public double RemovedAreaMm2 { get; init; }
    public double RemovedShare { get; init; }
    /// <summary>ماسك المقدمة بدقة الصورة الأصلية (255 = يتطبع) — بوابة أمان لقنوات الألوان.</summary>
    public Mask? Foreground { get; init; }
    public IReadOnlyList<string> Notes { get; init; } = Array.Empty<string>();
    public bool Ran => true;
}

/// <summary>
/// إزالة الخلفية بعد التتبع (ترتيب محمد: فيكتور الأول، وبعدين إزالة الخلفية).
/// الراستر بيقول لون الخلفية وماسك المقدمة، والفيكتور هو اللي بيتنضّف: أي شكل لونه لون الخلفية
/// ولامس حدود الصفحة بيتشال — فالأبيض اللي جوّه التصميم (مثلًا داخل الحروف) بيفضل مكانه.
/// </summary>
public static class VectorBackgroundRemover
{
    public static VectorBackgroundResult Remove(VectorDocument document, PixelBuffer image, VectorBackgroundOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(image);
        options ??= new VectorBackgroundOptions();
        var notes = new List<string>();

        if (!options.Enabled)
        {
            return new VectorBackgroundResult
            {
                Document = document,
                Notes = new[] { "إزالة الخلفية مقفولة — التصميم اتساب زي ما هو." },
            };
        }

        var raster = BackgroundRemover.Remove(image, options.Raster);
        notes.AddRange(raster.Notes);

        Rgb? background = raster.SolidDetected || raster.ModeUsed == "solid" ? raster.DetectedColor : null;
        if (background is null)
        {
            // مش خلفية سادة: نجرب اللون الغالب على الحدود كمؤشر أخير.
            background = BackgroundRemover.DetectSolidBackground(image, options.Raster.BorderSamplePercent, 0.35);
        }

        var foreground = raster.Foreground;
        if (background is null)
        {
            notes.Add("مفيش لون خلفية واضح من حدود الصورة — التصميم اتساب كامل، وبوابة ماسك المقدمة هي اللي بتمنع تسرّب الخلفية.");
            return new VectorBackgroundResult
            {
                Document = document,
                Foreground = foreground,
                Notes = notes,
            };
        }

        var bg = background.Value;
        double tol = Math.Max(0, options.ColorToleranceDeltaE);
        double borderTol = Math.Max(0, options.BorderToleranceMm);

        var kept = new List<VectorShape>(document.Shapes.Count);
        int removed = 0;
        double removedArea = 0;

        foreach (var shape in document.Shapes)
        {
            bool sameColor = ColorMath.DeltaE(shape.Fill, bg) <= tol;
            bool isBackground = false;

            if (sameColor)
            {
                bool touchesBorder = TouchesBorder(shape, document.WidthMm, document.HeightMm, borderTol);
                bool mostlyOutside = OutsideForegroundShare(shape, foreground, document.WidthMm, document.HeightMm) >= options.OutsideForegroundShare;
                isBackground = touchesBorder || mostlyOutside;
            }

            if (isBackground)
            {
                removed++;
                removedArea += shape.AreaMm2;
                continue;
            }

            kept.Add(shape);
        }

        double totalArea = document.Shapes.Sum(s => s.AreaMm2);
        if (kept.Count == 0)
        {
            notes.Add("إزالة الخلفية كانت هتشيل التصميم كله — اتلغت ورجّعنا المستند كامل.");
            return new VectorBackgroundResult
            {
                Document = document,
                BackgroundColor = bg,
                Foreground = foreground,
                Notes = notes,
            };
        }

        notes.Add(removed > 0
            ? $"الخلفية {bg.ToHex()} اتشالت من الفيكتور: {removed} شكل ({removedArea:0.#} مم²)."
            : $"لون الخلفية {bg.ToHex()} متطابق، بس مفيش شكل فيكتور لامس الحدود — مفيش حاجة اتشالت.");

        return new VectorBackgroundResult
        {
            Document = new VectorDocument
            {
                WidthMm = document.WidthMm,
                HeightMm = document.HeightMm,
                Shapes = kept,
            },
            BackgroundColor = bg,
            ShapesRemoved = removed,
            RemovedAreaMm2 = removedArea,
            RemovedShare = totalArea > 0 ? removedArea / totalArea : 0,
            Foreground = foreground,
            Notes = notes,
        };
    }

    /// <summary>هل الحد الخارجي للشكل لامس أي حد من حدود الصفحة (بتسامح بالمليمتر)؟</summary>
    public static bool TouchesBorder(VectorShape shape, double widthMm, double heightMm, double toleranceMm)
    {
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        foreach (var p in shape.Outer.Points)
        {
            if (p.X < minX) minX = p.X;
            if (p.Y < minY) minY = p.Y;
            if (p.X > maxX) maxX = p.X;
            if (p.Y > maxY) maxY = p.Y;
        }
        if (minX == double.MaxValue) return false;
        return minX <= toleranceMm || minY <= toleranceMm
            || maxX >= widthMm - toleranceMm || maxY >= heightMm - toleranceMm;
    }

    /// <summary>نسبة نقاط حد الشكل اللي بتقع بره ماسك المقدمة (٠..١).</summary>
    public static double OutsideForegroundShare(VectorShape shape, Mask? foreground, double widthMm, double heightMm)
    {
        if (foreground is null || foreground.Width == 0 || foreground.Height == 0) return 0;
        if (widthMm <= 0 || heightMm <= 0) return 0;

        var points = shape.Outer.Points;
        if (points.Count == 0) return 0;
        int step = Math.Max(1, points.Count / 96);
        int sampled = 0, outside = 0;
        for (int i = 0; i < points.Count; i += step)
        {
            var p = points[i];
            int x = (int)Math.Clamp(p.X / widthMm * foreground.Width, 0, foreground.Width - 1);
            int y = (int)Math.Clamp(p.Y / heightMm * foreground.Height, 0, foreground.Height - 1);
            sampled++;
            if (foreground.Data[y * foreground.Width + x] == 0) outside++;
        }
        return sampled == 0 ? 0 : (double)outside / sampled;
    }
}
