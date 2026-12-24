namespace Allam.Separation.Halftone;

/// <summary>
/// Rational-tangent (supercell) amplitude-modulated screen. The screen vectors are whole
/// pixel vectors that best approximate the requested angle and line frequency, so the
/// pattern is exactly periodic and the angle is exact on the pixel grid.
/// </summary>
public sealed class HalftoneScreen
{
    public HalftoneScreen(double dpi, double lpi, double angleDegrees, DotShape shape)
        : this(dpi, lpi, angleDegrees, shape, 0)
    {
    }

    /// <param name="dotGainPercent">تضخيم النقطة (٪): ٢٠ معناه النقطة بتكبر ٢٠٪ في أنصاف الدرجات.
    /// ٠ = من غير تعديل، وسالب بيقلّل النقطة (تعويض زيادة الحبر على الشبلونة).</param>
    public HalftoneScreen(double dpi, double lpi, double angleDegrees, DotShape shape, double dotGainPercent)
    {
        if (dpi <= 0) throw new ArgumentOutOfRangeException(nameof(dpi));
        if (lpi <= 0) throw new ArgumentOutOfRangeException(nameof(lpi));
        Dpi = dpi;
        Lpi = lpi;
        DotGainPercent = dotGainPercent;
        AngleDegrees = Normalize(angleDegrees);
        Shape = shape;

        double cellArea = Math.Pow(dpi / lpi, 2);
        double targetRad = AngleDegrees * Math.PI / 180.0;

        int bestA = 1, bestB = 0;
        double bestCost = double.MaxValue;
        int maxA = Math.Max(2, (int)Math.Ceiling(Math.Sqrt(cellArea)) * 4 + 8);
        for (int a = 1; a <= maxA; a++)
        {
            for (int b = 0; b <= maxA; b++)
            {
                double len2 = a * a + b * b;
                if (len2 < 4) continue;
                double angle = Math.Atan2(b, a);
                double angleErr = Math.Abs(AngleDiff(angle, targetRad));
                if (angleErr > 0.02) continue; // keep the angle tight; area is secondary
                double areaErr = Math.Abs(len2 - cellArea) / cellArea;
                double cost = angleErr * 20 + areaErr;
                if (cost < bestCost) { bestCost = cost; bestA = a; bestB = b; }
            }
        }

        if (bestCost == double.MaxValue)
        {
            // No pixel-exact vector near this angle: fall back to the nearest direction.
            double bestAngleErr = double.MaxValue;
            for (int a = 1; a <= maxA; a++)
                for (int b = 0; b <= maxA; b++)
                {
                    double len2 = a * a + b * b;
                    if (len2 < 4) continue;
                    double angle = Math.Atan2(b, a);
                    double angleErr = Math.Abs(AngleDiff(angle, targetRad)) + Math.Abs(len2 - cellArea) / cellArea * 0.5;
                    if (angleErr < bestAngleErr) { bestAngleErr = angleErr; bestA = a; bestB = b; }
                }
        }

        VectorA = bestA;
        VectorB = bestB;
        CellLengthPx = Math.Sqrt(bestA * (double)bestA + bestB * (double)bestB);
        EffectiveLpi = dpi / CellLengthPx;
        EffectiveAngleDegrees = Math.Atan2(bestB, bestA) * 180.0 / Math.PI;
    }

    public double Dpi { get; }
    public double Lpi { get; }
    /// <summary>تضخيم النقطة بالنسبة المئوية (٠ = من غير تعديل).</summary>
    public double DotGainPercent { get; }
    public double AngleDegrees { get; }
    public DotShape Shape { get; }
    public int VectorA { get; }
    public int VectorB { get; }
    public double CellLengthPx { get; }
    public double EffectiveLpi { get; }
    public double EffectiveAngleDegrees { get; }

    /// <summary>Threshold (0..1) at a device pixel; ink lands where threshold &lt; coverage.</summary>
    public double Threshold(int x, int y)
    {
        int len2 = VectorA * VectorA + VectorB * VectorB;
        double alpha = (VectorA * x + VectorB * y) / (double)len2;
        double beta = (-VectorB * x + VectorA * y) / (double)len2;
        double fx = alpha - Math.Floor(alpha);
        double fy = beta - Math.Floor(beta);
        return SpotValue(fx, fy);
    }

    /// <summary>
    /// تعديل التغطية بتضخيم النقطة قبل السكرين. النقطة على الشبلونة بتكبر عن المطلوب
    /// (الحبر بيمتد على القماش)، فالتضخيم بيزوّد التغطية في أنصاف الدرجات وبيسيب
    /// المساحات السادة (٠٪ و١٠٠٪) زي ما هي.
    /// </summary>
    public byte Transfer(byte coverage)
    {
        if (DotGainPercent == 0 || coverage == 0 || coverage == 255) return coverage;
        double c = coverage / 255.0;
        double exponent = 1.0 / (1.0 + DotGainPercent / 100.0);
        double adjusted = Math.Pow(c, exponent);
        return (byte)Math.Round(Math.Clamp(adjusted, 0, 1) * 255);
    }

    /// <summary>Coverage (0..255) becomes an on/off ink pixel (with dot gain applied).</summary>
    public bool IsInk(int x, int y, byte coverage)
    {
        if (coverage == 0) return false;
        if (coverage == 255) return true;
        return Threshold(x, y) * 255.0 <= Transfer(coverage);
    }

    /// <summary>نسبة التغطية الفعلية بعد تضخيم النقطة (٠–١) — للتقارير والتحقق.</summary>
    public double EffectiveCoverage(byte coverage) => Transfer(coverage) / 255.0;

    /// <summary>
    /// Spot function returns the fraction of the cell that is inked at this position, so a
    /// threshold equal to the requested coverage reproduces that coverage exactly.
    /// </summary>
    private double SpotValue(double fx, double fy)
    {
        double dx = fx - 0.5;
        double dy = fy - 0.5;
        double v = Shape switch
        {
            DotShape.Round => Math.PI * (dx * dx + dy * dy),
            DotShape.Square => 4.0 * Math.Max(Math.Abs(dx), Math.Abs(dy)) * Math.Max(Math.Abs(dx), Math.Abs(dy)),
            DotShape.Diamond => 2.0 * Math.Pow(Math.Abs(dx) + Math.Abs(dy), 2),
            DotShape.Ellipse => Math.PI * 0.62 * 0.40 * (Math.Pow(dx / 0.62, 2) + Math.Pow(dy / 0.40, 2)),
            DotShape.Line => 2.0 * Math.Abs(dy),
            _ => Math.PI * (dx * dx + dy * dy),
        };
        return Math.Clamp(v, 0, 1);
    }

    private static double Normalize(double deg)
    {
        double d = deg % 180.0;
        if (d < 0) d += 180.0;
        return d;
    }

    private static double AngleDiff(double a, double b)
    {
        double d = a - b;
        while (d > Math.PI / 2) d -= Math.PI;
        while (d < -Math.PI / 2) d += Math.PI;
        return d;
    }
}
