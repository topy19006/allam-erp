namespace Allam.Separation.Halftone;

/// <summary>نقطة قياس على منحنى الدرجات: تغطية الفيلم٪ ← التغطية المطبوعة٪.</summary>
public readonly record struct TonePoint(double FilmPercent, double PrintedPercent);

/// <summary>
/// منحنى الدرجات: علاقة التغطية على الفيلم بالتغطية اللي بتطلع مطبوعة على القماش.
///
/// النقطة على الشبلونة بتكبر بعد الشد والطباعة (الحبر بيمتد في القماش)، فـ٥٠٪ على الفيلم
/// بتطلع ٦٥–٧٥٪ على القميص. المنحنى هنا بيوصف الزيادة دي، و<see cref="Film"/> بيعكسه:
/// بتديله الدرجة اللي عايزها مطبوعة، بيرجّعلك التغطية اللي لازم تتحط على الفيلم عشان
/// تطلع كده. الأساس: نموذج ناعم (G·sin(πf)) أو قياسات من طبوعة تجريبية بنقط (فيلم ← مطبوع).
/// </summary>
public sealed class ToneCurve
{
    private readonly double[] _film;
    private readonly double[] _printed;
    private readonly double[] _tangent;

    private ToneCurve(double[] film, double[] printed, double[] tangent)
    {
        _film = film;
        _printed = printed;
        _tangent = tangent;

        double peak = 0;
        for (int i = 0; i < film.Length; i++)
            peak = Math.Max(peak, printed[i] - film[i]);
        PeakGainPercent = peak * 100.0;
    }

    /// <summary>من غير أي تعويض: الفيلم زي التصميم.</summary>
    public static ToneCurve Linear { get; } = FromPoints(new[] { (0.0, 0.0), (100.0, 100.0) });

    /// <summary>أكبر فرق بين المطبوع والفيلم (٪) — ده «تضخيم النقطة» الفعلي للمنحنى.</summary>
    public double PeakGainPercent { get; }

    /// <summary>نقط المنحنى (فيلم٪ ← مطبوع٪) — للعرض في الواجهة.</summary>
    public IReadOnlyList<(double FilmPercent, double PrintedPercent)> Points
        => _film.Select((f, i) => (f * 100.0, _printed[i] * 100.0)).ToList();

    /// <summary>منحنى انتشار حبر ناعم: الزيادة بتوصل قمتها عند ٥٠٪ وبتختفي عند ٠٪ و١٠٠٪.
    /// <paramref name="gainPercent"/> = مقدار الزيادة عند ٥٠٪ (٢٠ معناها ٥٠٪ فيلم ← ٧٠٪ مطبوع).</summary>
    public static ToneCurve FromGain(double gainPercent)
    {
        double g = Math.Clamp(gainPercent, -30, 30) / 100.0;
        if (Math.Abs(g) < 1e-9) return Linear;

        var points = new List<(double, double)>(21);
        for (int i = 0; i <= 20; i++)
        {
            double f = i / 20.0;
            double p = Math.Clamp(f + g * Math.Sin(Math.PI * f), 0, 1);
            points.Add((f * 100.0, p * 100.0));
        }
        return FromPoints(points);
    }

    /// <summary>منحنى من قياسات طبوعة تجريبية: (تغطية الفيلم٪، التغطية المطبوعة٪).
    /// لازم تكون مرتبة تصاعديًا على الفيلم؛ القيم غير المتزايدة في المطبوع بتتعدّل لتصاعدية
    /// (منحنى مش ممكن ينزل — وإلا الانعكاس بتاعه مش وحيد).</summary>
    public static ToneCurve FromPoints(IEnumerable<(double FilmPercent, double PrintedPercent)> points)
    {
        var list = new List<(double F, double P)>();
        foreach (var point in points.OrderBy(p => p.FilmPercent))
        {
            double f = Math.Clamp(point.FilmPercent, 0, 100) / 100.0;
            double p = Math.Clamp(point.PrintedPercent, 0, 100) / 100.0;
            if (list.Count > 0 && Math.Abs(list[^1].F - f) < 1e-6)
            {
                list[^1] = (f, p);
                continue;
            }
            list.Add((f, p));
        }

        if (list.Count < 2)
            throw new ArgumentException("منحنى الدرجات محتاج نقطتين على الأقل بفيلم مختلف.", nameof(points));

        if (list[0].F > 0) list.Insert(0, (0, Math.Min(list[0].P, 0)));
        if (list[^1].F < 1) list.Add((1, Math.Max(list[^1].P, 1)));

        for (int i = 1; i < list.Count; i++)
            if (list[i].P < list[i - 1].P) list[i] = (list[i].F, list[i - 1].P);

        var films = list.Select(p => p.F).ToArray();
        var prints = list.Select(p => p.P).ToArray();
        var tangent = MonotoneTangents(films, prints);
        return new ToneCurve(films, prints, tangent);
    }

    /// <summary>التغطية المطبوعة المتوقعة عند تغطية فيلم معيّنة (٠–١).</summary>
    public double Printed(double film) => Interpolate(Math.Clamp(film, 0, 1));

    /// <summary>التغطية اللي لازم تتحط على الفيلم عشان تطلع الدرجة المطلوبة (عكس المنحنى).</summary>
    public double Film(double printed)
    {
        double target = Math.Clamp(printed, 0, 1);
        if (target <= 0) return 0;
        if (target >= 1) return 1;

        double lo = 0, hi = 1;
        for (int i = 0; i < 60; i++)
        {
            double mid = (lo + hi) / 2;
            if (Printed(mid) < target) lo = mid; else hi = mid;
        }
        return (lo + hi) / 2;
    }

    private double Interpolate(double x)
    {
        int n = _film.Length;
        if (x <= _film[0]) return _printed[0];
        if (x >= _film[n - 1]) return _printed[n - 1];

        int lo = 0, hi = n - 1;
        while (hi - lo > 1)
        {
            int mid = (lo + hi) / 2;
            if (_film[mid] <= x) lo = mid; else hi = mid;
        }

        double h = _film[hi] - _film[lo];
        if (h <= 0) return _printed[lo];
        double t = (x - _film[lo]) / h;
        double t2 = t * t, t3 = t2 * t;

        // Hermite cubic (Fritsch–Carlson) — منحنى ناعم ومتزايد من غير تذبذب.
        return (2 * t3 - 3 * t2 + 1) * _printed[lo]
             + (t3 - 2 * t2 + t) * h * _tangent[lo]
             + (-2 * t3 + 3 * t2) * _printed[hi]
             + (t3 - t2) * h * _tangent[hi];
    }

    private static double[] MonotoneTangents(double[] x, double[] y)
    {
        int n = x.Length;
        var d = new double[n - 1];
        for (int i = 0; i < n - 1; i++)
            d[i] = (y[i + 1] - y[i]) / (x[i + 1] - x[i]);

        var m = new double[n];
        m[0] = d[0];
        m[n - 1] = d[n - 2];
        for (int i = 1; i < n - 1; i++)
            m[i] = (d[i - 1] + d[i]) / 2.0;

        for (int i = 0; i < n - 1; i++)
        {
            if (Math.Abs(d[i]) < 1e-12)
            {
                m[i] = 0;
                m[i + 1] = 0;
                continue;
            }
            double a = m[i] / d[i];
            double b = m[i + 1] / d[i];
            double s = a * a + b * b;
            if (s > 9.0)
            {
                double tau = 3.0 / Math.Sqrt(s);
                m[i] = tau * a * d[i];
                m[i + 1] = tau * b * d[i];
            }
        }
        return m;
    }
}
