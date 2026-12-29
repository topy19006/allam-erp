namespace Allam.Separation.Core;

/// <summary>لون RGB بسيط. كل الحسابات على ٠–٢٥٥.</summary>
public readonly record struct Rgb(byte R, byte G, byte B)
{
    public static readonly Rgb White = new(255, 255, 255);
    public static readonly Rgb Black = new(0, 0, 0);

    /// <summary>إضاءة ٠–١ (٠ أسود، ١ أبيض) — معاملات Rec.709 على قيم sRGB كما هي.</summary>
    public double Luminance => (0.2126 * R + 0.7152 * G + 0.0722 * B) / 255.0;

    /// <summary>
    /// رمادي إدراكي ٠–١ للتحويل لفيلم حبر واحد: sRGB ← خطي ← Y ← L* ÷ ١٠٠.
    /// الفرق مش تفصيلة: الأحمر الصافي بـLuminance بيتحول لـ٢١٪ رمادي، والصح ٥٣٪ —
    /// يعني التصميم الملوّن كان بيتطبع أغمق بكتير من اللازم (متوسط الغلط ٢٩ مستوى، وأسوأ لون ٨١).
    /// </summary>
    public double Gray => Lstar / 100.0;

    /// <summary>إضاءة L* (٠–١٠٠) — المرجع اللي بيقيس عليه التحويل لرمادي في الطباعة.</summary>
    public double Lstar
    {
        get
        {
            var y = 0.2126 * ToLinear(R) + 0.7152 * ToLinear(G) + 0.0722 * ToLinear(B);
            return y > 0.008856 ? 116 * Math.Cbrt(y) - 16 : 903.3 * y;
        }
    }

    /// <summary>قناة sRGB ← قيمة خطية (إزالة جاما).</summary>
    public static double ToLinear(byte v)
    {
        var s = v / 255.0;
        return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
    }

    public string Hex => $"#{R:X2}{G:X2}{B:X2}";

    public static Rgb FromHex(string hex)
    {
        var s = hex.Trim().TrimStart('#');
        if (s.Length == 3) s = $"{s[0]}{s[0]}{s[1]}{s[1]}{s[2]}{s[2]}";
        return new Rgb(Convert.ToByte(s.Substring(0, 2), 16), Convert.ToByte(s.Substring(2, 2), 16),
            Convert.ToByte(s.Substring(4, 2), 16));
    }

    /// <summary>مسافة لونية CIE76 مبسطة على Lab — كافية لمقارنة الألوان في الفصل.</summary>
    public static double Distance(Rgb a, Rgb b)
    {
        var (l1, a1, b1) = ToLab(a);
        var (l2, a2, b2) = ToLab(b);
        return Math.Sqrt((l1 - l2) * (l1 - l2) + (a1 - a2) * (a1 - a2) + (b1 - b2) * (b1 - b2));
    }

    public static (double L, double A, double B) ToLab(Rgb c)
    {
        static double Lin(double v)
        {
            var s = v / 255.0;
            return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        var r = Lin(c.R);
        var g = Lin(c.G);
        var b = Lin(c.B);
        var x = (0.4124 * r + 0.3576 * g + 0.1805 * b) / 0.95047;
        var y = 0.2126 * r + 0.7152 * g + 0.0722 * b;
        var z = (0.0193 * r + 0.1192 * g + 0.9505 * b) / 1.08883;

        static double F(double t) => t > 0.008856 ? Math.Cbrt(t) : 7.787 * t + 16.0 / 116.0;
        var fx = F(x);
        var fy = F(y);
        var fz = F(z);
        return (116 * fy - 16, 500 * (fx - fy), 200 * (fy - fz));
    }

    /// <summary>رجوع من Lab لـRGB (للخلط في Lab قبل الحساب).</summary>
    public static Rgb FromLab(double l, double a, double b)
    {
        var fy = (l + 16) / 116.0;
        var fx = fy + a / 500.0;
        var fz = fy - b / 200.0;

        static double Inv(double t) => t > 0.206897 ? t * t * t : (t - 16.0 / 116.0) / 7.787;
        var x = 0.95047 * Inv(fx);
        var y = Inv(fy);
        var z = 1.08883 * Inv(fz);

        var r = 3.2406 * x - 1.5372 * y - 0.4986 * z;
        var g = -0.9689 * x + 1.8758 * y + 0.0415 * z;
        var bb = 0.0557 * x - 0.2040 * y + 1.0570 * z;

        static byte Gamma(double v)
        {
            var s = v <= 0.0031308 ? 12.92 * v : 1.055 * Math.Pow(v, 1 / 2.4) - 0.055;
            return (byte)Math.Clamp(Math.Round(s * 255), 0, 255);
        }

        return new Rgb(Gamma(r), Gamma(g), Gamma(bb));
    }
}
