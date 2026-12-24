namespace Allam.Separation.Halftone;

/// <summary>
/// خطة الهافتون النهائية لقناة واحدة: كل اللي بيتحوّل لفيلم في مكان واحد — عدد الخطوط
/// والزاوية وشكل النقطة، وأقل وأكبر نقطة، ومنحنى تعويض انتشار الحبر، وقوة النقطة.
///
/// الترتيب اللي بيشتغل بيه (مهم): التصميم بيطلب درجة ← المنحنى بيرجّع تغطية الفيلم اللي
/// بتطبع الدرجة دي ← قوة النقطة بتكبّر أو تصغّر الفيلم ← أقل/أكبر نقطة بيقصّوا الأطراف.
/// النتيجة جدول ٢٥٦ مدخل، فالسكرين بيرسم على الفيلم مباشرة من غير أي حساب لكل بكسل.
/// </summary>
public sealed class HalftonePlan
{
    public const double MinStrengthPercent = 50;
    public const double MaxStrengthPercent = 200;

    private readonly byte[] _film = new byte[256];

    private HalftonePlan(double dpi, double lpi, double angleDegrees, DotShape shape,
        double minDotPercent, double maxDotPercent, double dotGainPercent, double dotStrengthPercent,
        ToneCurve curve, bool halftone)
    {
        Dpi = dpi;
        Lpi = lpi;
        AngleDegrees = angleDegrees;
        Shape = shape;
        MinDotPercent = minDotPercent;
        MaxDotPercent = maxDotPercent;
        DotGainPercent = dotGainPercent;
        DotStrengthPercent = dotStrengthPercent;
        Curve = curve;
        IsHalftone = halftone;

        if (!halftone)
        {
            for (int v = 0; v < 256; v++) _film[v] = (byte)v;
            Screen = null;
        }
        else
        {
            for (int v = 0; v < 256; v++) _film[v] = ComputeFilm(v);
            // السكرين نفسه من غير تضخيم: التضخيم كله في الجدول، عشان ميتحسبش مرتين.
            Screen = new HalftoneScreen(dpi, lpi, angleDegrees, shape);
        }

        CutoffTonePercent = halftone ? FirstTone(v => _film[v] > 0) : 0;
        SolidTonePercent = halftone ? FirstTone(v => _film[v] == 255) : 100;
        MaxToneErrorPercent = halftone ? MeasureToneError() : 0;
    }

    public double Dpi { get; }
    public double Lpi { get; }
    public double AngleDegrees { get; }
    public DotShape Shape { get; }
    public double MinDotPercent { get; }
    public double MaxDotPercent { get; }
    /// <summary>تضخيم النقطة اللي المنحنى بيعوّضه (٪).</summary>
    public double DotGainPercent { get; }
    /// <summary>قوة النقطة اللي المستخدم بيحددها (١٠٠ = زي المنحنى بالظبط).</summary>
    public double DotStrengthPercent { get; }
    public ToneCurve Curve { get; }
    public bool IsHalftone { get; }
    public HalftoneScreen? Screen { get; }

    /// <summary>أقل درجة في التصميم هتتطبع فعلًا (٪). تحتها النقطة أصغر من الحد الأدنى فمش هتحمل.</summary>
    public double CutoffTonePercent { get; }
    /// <summary>الدرجة اللي فوقها النقطة بتتقفل وبتتطبع مساحة سادة (٪).</summary>
    public double SolidTonePercent { get; }

    /// <summary>أكبر فرق بين الدرجة المطلوبة والمطبوع المتوقع عند قوة ١٠٠٪ (نقاط مئوية).</summary>
    public double MaxToneErrorPercent { get; }

    /// <summary>المسافة بين النقطتين (مم) على الفيلم.</summary>
    public double DotPitchMm => MeshScreen.DotPitchMm(Lpi);
    /// <summary>قطر أصغر نقطة بتتحمل (مم).</summary>
    public double SmallestDotMm => MeshScreen.DotDiameterMm(Lpi, MinDotPercent);

    public static HalftonePlan Build(double dpi, double lpi, double angleDegrees, DotShape shape,
        double minDotPercent = HalftoneSettings.DefaultMinDotPercent,
        double maxDotPercent = HalftoneSettings.DefaultMaxDotPercent,
        double dotGainPercent = HalftoneSettings.DefaultDotGainPercent,
        double dotStrengthPercent = 100,
        ToneCurve? curve = null,
        bool halftone = true)
    {
        double min = Math.Clamp(minDotPercent, 0, 50);
        double max = Math.Clamp(maxDotPercent, 50, 100);
        if (min > max) min = max;
        return new HalftonePlan(
            dpi <= 0 ? 600 : dpi,
            HalftoneSettings.ClampLpi(lpi),
            angleDegrees,
            shape,
            min,
            max,
            Math.Clamp(dotGainPercent, -30, 30),
            Math.Clamp(dotStrengthPercent, MinStrengthPercent, MaxStrengthPercent),
            curve ?? ToneCurve.FromGain(dotGainPercent),
            halftone);
    }

    /// <summary>قناة سادة (أرضية/أبيض): مفيش سكرين، التغطية زي ما هي.</summary>
    public static HalftonePlan Solid(double dpi, double angleDegrees = 0)
        => new(dpi <= 0 ? 600 : dpi, HalftoneSettings.DefaultLpi, angleDegrees, DotShape.Round, 0, 100, 0, 100, ToneCurve.Linear, false);

    /// <summary>نفس الخطة بدقة فيلم تانية (لما الفيلم يتحسب بـDPI مختلف عن اللي اتبنت بيه).</summary>
    public HalftonePlan WithDpi(double dpi) => Math.Abs(dpi - Dpi) < 0.01
        ? this
        : new HalftonePlan(dpi, Lpi, AngleDegrees, Shape, MinDotPercent, MaxDotPercent,
            DotGainPercent, DotStrengthPercent, Curve, IsHalftone);

    /// <summary>تغطية الفيلم (٠–٢٥٥) اللي بتتحط على الشبلونة للبكسل ده.</summary>
    public byte FilmCoverage(byte coverage) => _film[coverage];

    /// <summary>الدرجة المطبوعة المتوقعة (٠–١) للبكسل ده بعد كل حاجة.</summary>
    public double PredictedPrinted(byte coverage)
    {
        byte film = _film[coverage];
        if (film == 0) return 0;
        if (film == 255) return 1;
        return Curve.Printed(film / 255.0);
    }

    /// <summary>الدرجة اللي التصميم بيطلبها (٠–١).</summary>
    public static double Requested(byte coverage) => coverage / 255.0;

    private byte ComputeFilm(int coverage)
    {
        if (coverage <= 0) return 0;

        double tone = coverage / 255.0;
        double film = Curve.Film(tone);

        double strength = DotStrengthPercent / 100.0;
        if (Math.Abs(strength - 1.0) > 1e-9)
            film = Math.Pow(Math.Clamp(film, 0, 1), 1.0 / strength);

        double percent = film * 100.0;
        if (percent < MinDotPercent) return 0;
        if (percent > MaxDotPercent) return 255;
        return (byte)Math.Clamp((int)Math.Round(film * 255.0), 0, 255);
    }

    private double FirstTone(Func<int, bool> predicate)
    {
        for (int v = 1; v < 256; v++)
            if (predicate(v)) return v * 100.0 / 255.0;
        return 100.0;
    }

    private double MeasureToneError()
    {
        double worst = 0;
        for (int v = 1; v < 255; v++)
        {
            double requested = v / 255.0;
            // الدرجات اللي بتقع تحت أقل نقطة أو فوق أكبر نقطة مقصودة (٠ أو سادة) — مش خطأ.
            if (requested * 100.0 < CutoffTonePercent || requested * 100.0 > SolidTonePercent) continue;
            worst = Math.Max(worst, Math.Abs(PredictedPrinted((byte)v) - requested) * 100.0);
        }
        return worst;
    }
}
