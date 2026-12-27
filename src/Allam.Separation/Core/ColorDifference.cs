namespace Allam.Separation.Core;

/// <summary>
/// فرق اللون بين لونين: CIEDE2000 (الفرق اللي العين بتشوفه، ومعيار الصناعة لـΔE)،
/// ومعاه CIE76 السريع للمقارنات الداخلية. الرقم اللي بيطلع من هنا هو اللي بيتقاس بيه
/// «دمج الألوان المتقاربة» و«أقرب Pantone».
/// </summary>
public static class ColorDifference
{
    /// <summary>ΔE76 — مسافة Lab العادية. سريعة، ومناسبة للفرز الداخلي.</summary>
    public static double DeltaE76(Rgb a, Rgb b)
    {
        var (l1, a1, b1) = Rgb.ToLab(a);
        var (l2, a2, b2) = Rgb.ToLab(b);
        var dl = l1 - l2;
        var da = a1 - a2;
        var db = b1 - b2;
        return Math.Sqrt(dl * dl + da * da + db * db);
    }

    /// <summary>
    /// ΔE2000 — الفرق المدرك بين اللونين. ١ = أقل فرق يتشاف، ٢–٣ = فرق بسيط،
    /// فوق ٥ = لونين مختلفين فعلاً.
    /// </summary>
    public static double DeltaE2000(Rgb first, Rgb second)
    {
        var (l1, a1, b1) = Rgb.ToLab(first);
        var (l2, a2, b2) = Rgb.ToLab(second);
        return DeltaE2000(l1, a1, b1, l2, a2, b2);
    }

    public static double DeltaE2000(double l1, double a1, double b1, double l2, double a2, double b2)
    {
        const double pow25To7 = 6103515625.0; // 25^7

        var c1 = Math.Sqrt(a1 * a1 + b1 * b1);
        var c2 = Math.Sqrt(a2 * a2 + b2 * b2);
        var cBar = (c1 + c2) / 2;
        var cBar7 = Math.Pow(cBar, 7);
        var g = 0.5 * (1 - Math.Sqrt(cBar7 / (cBar7 + pow25To7)));

        var a1p = (1 + g) * a1;
        var a2p = (1 + g) * a2;
        var c1p = Math.Sqrt(a1p * a1p + b1 * b1);
        var c2p = Math.Sqrt(a2p * a2p + b2 * b2);

        var h1p = HueAngle(b1, a1p);
        var h2p = HueAngle(b2, a2p);

        var dLp = l2 - l1;
        var dCp = c2p - c1p;

        double dhp;
        if (c1p * c2p == 0)
        {
            dhp = 0;
        }
        else
        {
            dhp = h2p - h1p;
            if (dhp > 180) dhp -= 360;
            else if (dhp < -180) dhp += 360;
        }

        var dHp = 2 * Math.Sqrt(c1p * c2p) * Math.Sin(Radians(dhp / 2));

        var lBarP = (l1 + l2) / 2;
        var cBarP = (c1p + c2p) / 2;

        double hBarP;
        if (c1p * c2p == 0)
        {
            hBarP = h1p + h2p;
        }
        else if (Math.Abs(h1p - h2p) <= 180)
        {
            hBarP = (h1p + h2p) / 2;
        }
        else if (h1p + h2p < 360)
        {
            hBarP = (h1p + h2p + 360) / 2;
        }
        else
        {
            hBarP = (h1p + h2p - 360) / 2;
        }

        var t = 1
                - 0.17 * Math.Cos(Radians(hBarP - 30))
                + 0.24 * Math.Cos(Radians(2 * hBarP))
                + 0.32 * Math.Cos(Radians(3 * hBarP + 6))
                - 0.20 * Math.Cos(Radians(4 * hBarP - 63));

        var dTheta = 30 * Math.Exp(-Math.Pow((hBarP - 275) / 25, 2));
        var cBarP7 = Math.Pow(cBarP, 7);
        var rC = 2 * Math.Sqrt(cBarP7 / (cBarP7 + pow25To7));
        var lBarP50 = (lBarP - 50) * (lBarP - 50);
        var sL = 1 + 0.015 * lBarP50 / Math.Sqrt(20 + lBarP50);
        var sC = 1 + 0.045 * cBarP;
        var sH = 1 + 0.015 * cBarP * t;
        var rT = -Math.Sin(Radians(2 * dTheta)) * rC;

        var termL = dLp / sL;
        var termC = dCp / sC;
        var termH = dHp / sH;

        return Math.Sqrt(termL * termL + termC * termC + termH * termH + rT * termC * termH);
    }

    private static double HueAngle(double b, double a)
    {
        if (Math.Abs(a) < 1e-9 && Math.Abs(b) < 1e-9) return 0;
        var angle = Math.Atan2(b, a) * 180 / Math.PI;
        return angle < 0 ? angle + 360 : angle;
    }

    private static double Radians(double degrees) => degrees * Math.PI / 180;
}
