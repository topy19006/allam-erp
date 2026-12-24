namespace Allam.Separation.Colors;

public static class ColorMath
{
    private const double WhiteX = 0.95047;
    private const double WhiteY = 1.00000;
    private const double WhiteZ = 1.08883;

    public static double SrgbToLinear(double c)
    {
        c /= 255.0;
        return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
    }

    public static double LinearToSrgb(double c)
    {
        double v = c <= 0.0031308 ? c * 12.92 : 1.055 * Math.Pow(c, 1 / 2.4) - 0.055;
        return Math.Clamp(v * 255.0, 0, 255);
    }

    public static Lab ToLab(Rgb color)
    {
        double r = SrgbToLinear(color.R), g = SrgbToLinear(color.G), b = SrgbToLinear(color.B);
        double x = 0.4124564 * r + 0.3575761 * g + 0.1804375 * b;
        double y = 0.2126729 * r + 0.7151522 * g + 0.0721750 * b;
        double z = 0.0193339 * r + 0.1191920 * g + 0.9503041 * b;

        double fx = F(x / WhiteX), fy = F(y / WhiteY), fz = F(z / WhiteZ);
        return new Lab(116 * fy - 16, 500 * (fx - fy), 200 * (fy - fz));
    }

    private static double F(double t) => t > 0.008856 ? Math.Cbrt(t) : 7.787 * t + 16.0 / 116.0;

    private static double FInv(double t)
    {
        double t3 = t * t * t;
        return t3 > 0.008856 ? t3 : (t - 16.0 / 116.0) / 7.787;
    }

    public static Rgb FromLab(Lab lab)
    {
        double fy = (lab.L + 16) / 116.0;
        double fx = fy + lab.A / 500.0;
        double fz = fy - lab.B / 200.0;

        double x = WhiteX * FInv(fx);
        double y = WhiteY * FInv(fy);
        double z = WhiteZ * FInv(fz);

        double r = 3.2404542 * x - 1.5371385 * y - 0.4985314 * z;
        double g = -0.9692660 * x + 1.8760108 * y + 0.0415560 * z;
        double b = 0.0556434 * x - 0.2040259 * y + 1.0572252 * z;

        return new Rgb(
            (byte)Math.Round(LinearToSrgb(r)),
            (byte)Math.Round(LinearToSrgb(g)),
            (byte)Math.Round(LinearToSrgb(b)));
    }

    public static double DeltaE76(Lab a, Lab b)
    {
        double dl = a.L - b.L, da = a.A - b.A, db = a.B - b.B;
        return Math.Sqrt(dl * dl + da * da + db * db);
    }

    public static double DeltaE(Rgb a, Rgb b) => DeltaE2000(ToLab(a), ToLab(b));

    /// <summary>CIEDE2000 colour difference.</summary>
    public static double DeltaE2000(Lab c1, Lab c2)
    {
        const double pow25To7 = 6103515625.0; // 25^7
        double l1 = c1.L, a1 = c1.A, b1 = c1.B;
        double l2 = c2.L, a2 = c2.A, b2 = c2.B;

        double c1ab = Math.Sqrt(a1 * a1 + b1 * b1);
        double c2ab = Math.Sqrt(a2 * a2 + b2 * b2);
        double cab = (c1ab + c2ab) / 2.0;
        double cab7 = Math.Pow(cab, 7);
        double g = 0.5 * (1 - Math.Sqrt(cab7 / (cab7 + pow25To7)));

        double a1p = (1 + g) * a1;
        double a2p = (1 + g) * a2;
        double c1p = Math.Sqrt(a1p * a1p + b1 * b1);
        double c2p = Math.Sqrt(a2p * a2p + b2 * b2);

        double h1p = HueAngle(b1, a1p);
        double h2p = HueAngle(b2, a2p);

        double dlp = l2 - l1;
        double dcp = c2p - c1p;

        double dhp;
        if (c1p * c2p == 0) dhp = 0;
        else if (Math.Abs(h2p - h1p) <= 180) dhp = h2p - h1p;
        else if (h2p - h1p > 180) dhp = h2p - h1p - 360;
        else dhp = h2p - h1p + 360;

        double dHp = 2 * Math.Sqrt(c1p * c2p) * Math.Sin(Rad(dhp) / 2.0);

        double lp = (l1 + l2) / 2.0;
        double cp = (c1p + c2p) / 2.0;

        double hp;
        if (c1p * c2p == 0) hp = h1p + h2p;
        else if (Math.Abs(h1p - h2p) <= 180) hp = (h1p + h2p) / 2.0;
        else if (h1p + h2p < 360) hp = (h1p + h2p + 360) / 2.0;
        else hp = (h1p + h2p - 360) / 2.0;

        double t = 1
                   - 0.17 * Math.Cos(Rad(hp - 30))
                   + 0.24 * Math.Cos(Rad(2 * hp))
                   + 0.32 * Math.Cos(Rad(3 * hp + 6))
                   - 0.20 * Math.Cos(Rad(4 * hp - 63));

        double dTheta = 30 * Math.Exp(-Math.Pow((hp - 275) / 25.0, 2));
        double rc = 2 * Math.Sqrt(Math.Pow(cp, 7) / (Math.Pow(cp, 7) + pow25To7));
        double sl = 1 + 0.015 * Math.Pow(lp - 50, 2) / Math.Sqrt(20 + Math.Pow(lp - 50, 2));
        double sc = 1 + 0.045 * cp;
        double sh = 1 + 0.015 * cp * t;
        double rt = -Math.Sin(Rad(2 * dTheta)) * rc;

        double dl = dlp / sl;
        double dc = dcp / sc;
        double dh = dHp / sh;

        return Math.Sqrt(dl * dl + dc * dc + dh * dh + rt * dc * dh);
    }

    private static double HueAngle(double b, double ap)
    {
        if (b == 0 && ap == 0) return 0;
        double h = Math.Atan2(b, ap) * 180.0 / Math.PI;
        return h < 0 ? h + 360 : h;
    }

    private static double Rad(double deg) => deg * Math.PI / 180.0;

    /// <summary>Rough workshop colour name, using CIELAB hue angles (red sits near 40°,
    /// blue near 300°, magenta near 330°).</summary>
    public static string NameOf(Rgb c)
    {
        var lab = ToLab(c);
        double chroma = Math.Sqrt(lab.A * lab.A + lab.B * lab.B);
        if (chroma < 8)
        {
            if (lab.L > 92) return "White";
            if (lab.L > 70) return "Light Gray";
            if (lab.L > 35) return "Gray";
            if (lab.L > 12) return "Charcoal";
            return "Black";
        }

        double hue = HueAngle(lab.B, lab.A);
        if (hue >= 340 || hue < 20)
            return lab.L > 68 || chroma > 45 && lab.L >= 45 ? "Pink" : "Red";
        if (hue < 45) return "Red";
        if (hue < 70) return "Orange";
        if (hue < 105) return chroma < 60 && lab.L > 78 ? "Cream" : "Yellow";
        if (hue < 125) return "Yellow Green";
        if (hue < 165) return "Green";
        if (hue < 210) return "Cyan";
        if (hue < 265) return "Azure";
        if (hue < 320) return "Blue";
        if (hue < 340) return "Magenta";
        return "Pink";
    }
}
