namespace Allam.Separation.Halftone;

/// <summary>
/// Rational-tangent (supercell) amplitude-modulated screen. The screen vectors are whole
/// pixel vectors that best approximate the requested angle and line frequency, so the
/// pattern is exactly periodic and the angle is exact on the pixel grid.
///
/// السكرين ده هو اللي بيرسم النقطة على الفيلم. شكل النقطة جاي من <see cref="DotShapeMath"/>
/// (مساحة دقيقة، فالتغطية المطلوبة = المطبوعة)، والتكرار بيتحسب مرة واحدة في جدول
/// (tile) فكل بكسل بيبقى لوك-أب واحد بدل حساب مثلثات — نفس النتيجة، أسرع كتير على A3.
/// </summary>
public sealed class HalftoneScreen
{
    /// <summary>أكبر خلية تتخزّن كـtile جاهز (بايت لكل بكسل). أكبر من كده بنحسب الـthreshold
    /// لكل بكسل — نفس النتيجة، أبطأ، والذاكرة تفضل معقولة.</summary>
    private const long MaxTileCells = 4_194_304;

    private readonly byte[] _transfer;
    private readonly Lazy<byte[]?> _tile;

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

        // البحث لازم يغطي دايرة الزوايا كلها: a من صفر (عشان ٩٠° = (٠,ب)) وb بالسالب
        // (عشان ١٦٥° = ‎-١٥°). قبل كده كان بيبدأ من a=1 وb≥0، فـ٩٠° كانت بتتحل بـ(١,٥٠)
        // = ٨٨٫٨° و٢٤ LPI بدل ٤٥، و١٦٥° كانت بترجع ٠°.
        for (int a = 0; a <= maxA; a++)
        {
            for (int b = -maxA; b <= maxA; b++)
            {
                int len2 = a * a + b * b;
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
            for (int a = 0; a <= maxA; a++)
                for (int b = -maxA; b <= maxA; b++)
                {
                    int len2 = a * a + b * b;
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
        EffectiveAngleDegrees = Normalize(Math.Atan2(bestB, bestA) * 180.0 / Math.PI);

        _transfer = new byte[256];
        for (int v = 0; v < 256; v++) _transfer[v] = Transfer((byte)v);
        PeriodPx = ComputePeriod();
        _tile = new Lazy<byte[]?>(BuildTile);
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

    /// <summary>دورة السكرين بالبكسل: النمط بيتكرر كل كده في x وy بالظبط.</summary>
    public int PeriodPx { get; }

    /// <summary>Threshold (0..1) at a device pixel; ink lands where threshold &lt; coverage.</summary>
    public double Threshold(int x, int y) => ThresholdByte(x, y) / 255.0;

    /// <summary>
    /// الـthreshold كبايت. القيمة دي بتيجي من ترتيب نقاط الشبكة نفسها (rank) مش من تقريب
    /// هندسي، عشان مساحة الحبر عند أي درجة تطلع الدرجة المطلوبة بالظبط مهما كان الشكل.
    /// </summary>
    public byte ThresholdByte(int x, int y)
    {
        var tile = _tile.Value;
        if (tile is null) return AnalyticThresholdByte(x, y);

        int n = PeriodPx;
        int ix = x % n; if (ix < 0) ix += n;
        int iy = y % n; if (iy < 0) iy += n;
        return tile[iy * n + ix];
    }

    /// <summary>الحساب المباشر (من غير tile) — للشبكات الكبيرة وللخطوط.</summary>
    private byte AnalyticThresholdByte(int x, int y)
    {
        int len2 = VectorA * VectorA + VectorB * VectorB;
        int i = VectorA * x + VectorB * y;
        int j = -VectorB * x + VectorA * y;
        int fi = i % len2; if (fi < 0) fi += len2;
        int fj = j % len2; if (fj < 0) fj += len2;
        return DotShapeMath.ThresholdByte(Shape, fi / (double)len2, fj / (double)len2);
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
        byte threshold = _transfer[coverage];
        if (threshold == 255) return true;

        return ThresholdByte(x, y) <= threshold;
    }

    /// <summary>نسبة التغطية الفعلية بعد تضخيم النقطة (٠–١) — للتقارير والتحقق.</summary>
    public double EffectiveCoverage(byte coverage) => _transfer[coverage] / 255.0;

    /// <summary>
    /// بيبني جدول الـthreshold لكل نقاط الدورة. الفكرة: كل بكسل في الشبلونة بيقع على نقطة
    /// معيّنة داخل الخلية، والترتيب (rank) بين النقط هو اللي بيحدد إمتى الحبر ييجي عليها.
    /// لما نرتّب النقط الحقيقية (بأوزانها) بدل ما نقدّر منحنى متصل، نسبة المساحة المطبوعة
    /// عند أي درجة = الدرجة نفسها بالظبط. التقدير المتصل كان بيزوّد/ينقص لحد ٢٪ في الأطراف
    /// لأن الخلية فيها ١٥٠–٣٠٠ نقطة بس، مش منحنى لا نهائي.
    /// الخطوط مستثناة: عرض الخط لازم يفضل متصل، فبتتحسب بالمعادلة الهندسية.
    /// </summary>
    private byte[]? BuildTile()
    {
        long n = PeriodPx;
        if (n * n > MaxTileCells) return null;
        if (Shape == DotShape.Line) return null;

        int len2 = VectorA * VectorA + VectorB * VectorB;
        int count = (int)(n * n);
        var slots = new Dictionary<long, int>(count);
        var field = new List<double>(count);
        var weight = new List<int>(count);
        var cellSlot = new int[count];

        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                int i = VectorA * x + VectorB * y;
                int j = -VectorB * x + VectorA * y;
                int fi = i % len2; if (fi < 0) fi += len2;
                int fj = j % len2; if (fj < 0) fj += len2;
                long key = (long)fi * len2 + fj;

                if (!slots.TryGetValue(key, out int slot))
                {
                    slot = field.Count;
                    slots[key] = slot;
                    field.Add(DotShapeMath.Field(Shape, fi / (double)len2, fj / (double)len2));
                    weight.Add(0);
                }
                weight[slot]++;
                cellSlot[y * (int)n + x] = slot;
            }

        int total = field.Count;
        var order = new int[total];
        for (int k = 0; k < total; k++) order[k] = k;
        Array.Sort(order, (a, b) =>
        {
            int c = field[a].CompareTo(field[b]);
            return c != 0 ? c : a.CompareTo(b);
        });

        var slotThreshold = new byte[total];
        long cumulative = 0;
        foreach (int slot in order)
        {
            long before = cumulative;
            cumulative += weight[slot];
            double share = (before + cumulative) / 2.0 / count;
            slotThreshold[slot] = (byte)Math.Clamp((int)Math.Round(share * 255.0), 0, 255);
        }

        var tile = new byte[count];
        for (int k = 0; k < count; k++) tile[k] = slotThreshold[cellSlot[k]];
        return tile;
    }

    private int ComputePeriod()
    {
        int len2 = VectorA * VectorA + VectorB * VectorB;
        int px = VectorA == 0 ? 1 : len2 / Gcd(VectorA, len2);
        int py = VectorB == 0 ? 1 : len2 / Gcd(VectorB, len2);
        long period = (long)px / Gcd(px, py) * py;
        return (int)Math.Min(period, int.MaxValue);
    }

    private static int Gcd(int a, int b)
    {
        a = Math.Abs(a);
        b = Math.Abs(b);
        while (b != 0) { int t = a % b; a = b; b = t; }
        return a == 0 ? 1 : a;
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
