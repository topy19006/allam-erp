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

    /// <summary>الزوايا القياسية: ١٥ / ٤٥ / ٧٥، والأسود دايمًا ٤٥.</summary>
    public static readonly double[] StandardAngles = { 15, 45, 75 };

    /// <summary>زاوية الأسود القياسية.</summary>
    public const double BlackAngle = 45;

    public static double ClampLpi(double lpi)
        => double.IsNaN(lpi) || lpi <= 0 ? DefaultLpi : Math.Clamp(lpi, MinLpi, MaxLpi);

    /// <summary>يتأكد إن LPI والشكل والزاوية في المدى المقبول قبل بناء السكرين.</summary>
    public static (double Lpi, double Angle, DotShape Shape) Normalize(double lpi, double angle, DotShape shape)
        => (ClampLpi(lpi), ((angle % 180) + 180) % 180, shape);
}
