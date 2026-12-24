namespace Allam.Separation.Halftone;

/// <summary>حدود وإعدادات سكرين AM المعتمدة في الورشة.</summary>
public static class HalftoneSettings
{
    /// <summary>أقل LPI مقبول (شبكة خشنة للحبر التقيل).</summary>
    public const double MinLpi = 35;
    /// <summary>أعلى LPI مقبول (شبكة ناعمة تحتاج شبكة حرير عالية).</summary>
    public const double MaxLpi = 65;
    /// <summary>LPI الافتراضي في الورشة.</summary>
    public const double DefaultLpi = 45;

    /// <summary>أقل نقطة افتراضية: تحتها النقطة مش هتحمل على الشبلونة.</summary>
    public const double DefaultMinDotPercent = 2;
    /// <summary>أكبر نقطة افتراضية: فوقها النقطة بتتقفل وتبقى مساحة سودة.</summary>
    public const double DefaultMaxDotPercent = 95;
    /// <summary>تضخيم النقطة الافتراضي على القماش (٪) — ٢٠ هو اللي الورشة بتحسب بيه.</summary>
    public const double DefaultDotGainPercent = 20;
    /// <summary>قوة النقطة الافتراضية (١٠٠ = تعويض المنحنى بالظبط).</summary>
    public const double DefaultDotStrengthPercent = 100;

    /// <summary>الزوايا القياسية: ١٥ / ٤٥ / ٧٥، والأسود دايمًا ٤٥.</summary>
    public static readonly double[] StandardAngles = { 15, 45, 75 };

    /// <summary>زاوية الأسود القياسية.</summary>
    public const double BlackAngle = 45;

    /// <summary>أشكال النقط المتاحة في الواجهة، بترتيب العرض.</summary>
    public static readonly DotShape[] Shapes =
    {
        DotShape.Round, DotShape.Ellipse, DotShape.Square, DotShape.Diamond, DotShape.Line,
    };

    /// <summary>اسم الشكل بالعربي للعرض في الواجهة والتقارير.</summary>
    public static string ShapeName(DotShape shape) => shape switch
    {
        DotShape.Round => "دائري",
        DotShape.Ellipse => "بيضاوي",
        DotShape.Square => "مربع",
        DotShape.Diamond => "معيّن",
        DotShape.Line => "خطوط",
        _ => shape.ToString(),
    };

    /// <summary>
    /// منحنيات الدرجات الجاهزة: المفتاح اللي بيتحط في <c>ToneCurvePreset</c> والاسم اللي
    /// بيتعرض في الواجهة. الواجهة تقرا من هنا مش تكتب النصوص بإيدها، عشان مفيش مفتاح
    /// يتغيّر في المحرك والواجهة تفضل بتحط مفتاح قديم.
    /// </summary>
    public static readonly (string Key, string Label)[] ToneCurvePresets =
    {
        ("fabric-20", "٢٠٪ انتشار على القماش (افتراضي)"),
        ("fabric-15", "١٥٪ انتشار"),
        ("fabric-25", "٢٥٪ انتشار"),
        ("linear", "من غير تعويض"),
    };

    /// <summary>حدود تضخيم النقطة المعقولة (٪).</summary>
    public const double MinDotGainPercent = -30;
    public const double MaxDotGainPercent = 30;

    public static double ClampLpi(double lpi)
        => double.IsNaN(lpi) || lpi <= 0 ? DefaultLpi : Math.Clamp(lpi, MinLpi, MaxLpi);

    /// <summary>يتأكد إن LPI والشكل والزاوية في المدى المقبول قبل بناء السكرين.</summary>
    public static (double Lpi, double Angle, DotShape Shape) Normalize(double lpi, double angle, DotShape shape)
        => (ClampLpi(lpi), ((angle % 180) + 180) % 180, shape);
}
