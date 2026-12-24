using Allam.Separation.Core;

namespace Allam.Separation.Masks;

/// <summary>
/// إكمال الأقواس بـcircle fitting: كل جزء كبير من الماسك بيتعمله fit دايرة بأقل المربعات،
/// والأجزاء اللي دايرتها متقاربة بتتجمّع، والزوايا الناقصة بتترسم <b>بمعادلة الدايرة</b>
/// بنفس السُمك — فالحلقة بتكمّل قوس واحد مقفول من غير نقط ولا أمشاط.
/// </summary>
public static class CircleArcBridge
{
    public sealed class Circle
    {
        public double Cx { get; init; }
        public double Cy { get; init; }
        public double R { get; init; }
        public double RmsError { get; init; }
        public long Area { get; init; }
        public List<int> Pixels { get; } = new();
    }

    public sealed record Result(Mask Mask, Mask Drawn, int ComponentsBefore, int ComponentsAfter, int Circles,
        double CoveredPercent, int GapsClosed, IReadOnlyList<Circle> Fitted);

    /// <summary>أقل مساحة جزء يتحسب (مم²) — أقل من كده نويز.</summary>
    public const double DefaultMinAreaMm2 = 0.5;

    /// <summary>أقل عرض للقوس المرسوم (مم).</summary>
    public const double DefaultMinStrokeMm = 0.3;

    public static Result Close(Mask mask, double dpi, double maxGapDegrees = 75,
        double minAreaMm2 = DefaultMinAreaMm2, double minStrokeMm = DefaultMinStrokeMm,
        double radiusToleranceMm = 2.0)
    {
        ArgumentNullException.ThrowIfNull(mask);
        int w = mask.Width, h = mask.Height;
        double pxPerMm = dpi > 0 ? dpi / 25.4 : 300 / 25.4;
        double minAreaPx = minAreaMm2 * pxPerMm * pxPerMm;
        double tolPx = radiusToleranceMm * pxPerMm;
        double minStrokePx = Math.Max(1.0, minStrokeMm * pxPerMm);

        var components = FindComponents(mask);
        int before = components.Count;

        var circles = new List<Circle>();
        foreach (var comp in components)
        {
            if (comp.Count < minAreaPx) continue;
            if (!TryFitCircle(comp, w, out double cx, out double cy, out double r, out double rms)) continue;
            if (r < 3) continue;
            var circle = new Circle { Cx = cx, Cy = cy, R = r, RmsError = rms, Area = comp.Count };
            circle.Pixels.AddRange(comp);
            circles.Add(circle);
        }

        // تجميع الدواير المتقاربة
        var groups = new List<List<Circle>>();
        foreach (var circle in circles.OrderByDescending(c => c.Area))
        {
            var group = groups.FirstOrDefault(g =>
                Math.Abs(g[0].Cx - circle.Cx) < tolPx &&
                Math.Abs(g[0].Cy - circle.Cy) < tolPx &&
                Math.Abs(g[0].R - circle.R) < tolPx);
            if (group is null) groups.Add(new List<Circle> { circle });
            else group.Add(circle);
        }

        var drawn = new Mask(w, h);
        const int angleBins = 1440;
        int gapsClosed = 0;

        foreach (var group in groups)
        {
            double cx = group.Average(c => c.Cx);
            double cy = group.Average(c => c.Cy);
            double r = group.Average(c => c.R);
            if (r < 3) continue;

            // سُمك الحلقة = المساحة / طول القوس
            double coveredAngle = 0;
            var covered = new bool[angleBins];
            foreach (var c in group)
                foreach (int p in c.Pixels)
                {
                    int x = p % w, y = p / w;
                    double dx = x - cx, dy = y - cy;
                    if (Math.Abs(Math.Sqrt(dx * dx + dy * dy) - r) > tolPx) continue;
                    double deg = Math.Atan2(dy, dx) * 180 / Math.PI;
                    if (deg < 0) deg += 360;
                    int bin = (int)(deg / (360.0 / angleBins)) % angleBins;
                    covered[bin] = true;
                }
            for (int i = 0; i < angleBins; i++) if (covered[i]) coveredAngle += 360.0 / angleBins;

            // نقفل الثقوب الصغيرة في تغطية الزوايا (بكسل واحد مش محسوب) قبل ما ندوّر
            // على فتحات حقيقية — وإلا كل بكسل ناقص يتحسب فتحة ويتحول لأمشاط.
            covered = SmoothCircular(covered, 3);

            coveredAngle = 0;
            for (int i = 0; i < angleBins; i++) if (covered[i]) coveredAngle += 360.0 / angleBins;
            if (coveredAngle <= 0) continue;
            double area = group.Sum(c => (double)c.Area);
            double arcLengthPx = Math.Max(1, r * coveredAngle * Math.PI / 180.0);
            double strokePx = Math.Max(minStrokePx, area / arcLengthPx);
            double half = strokePx / 2.0;

            // الزوايا الناقصة
            int start = -1;
            for (int i = 0; i < angleBins * 2; i++)
            {
                bool isCovered = covered[i % angleBins];
                if (!isCovered && start < 0) start = i;
                if ((isCovered || i == angleBins * 2 - 1) && start >= 0)
                {
                    int end = i - 1;
                    double gapDeg = (end - start + 1) * 360.0 / angleBins;
                    bool wraps = start >= angleBins;
                    // فتحة حقيقية: أطول من ٢° (أقل من كده اختلاف بكسل) وأقصر من الحد
                    if (!wraps && gapDeg <= maxGapDegrees && gapDeg >= 2.0)
                    {
                        gapsClosed++;
                        DrawArc(drawn, cx, cy, r, half, start * 360.0 / angleBins, end * 360.0 / angleBins);
                    }
                    start = -1;
                }
            }
        }

        // نركّب القوس المرسوم على الماسك (أعلى تغطية)
        for (int i = 0; i < mask.Data.Length; i++)
            if (drawn.Data[i] > mask.Data[i]) mask.Data[i] = drawn.Data[i];

        var after = FindComponents(mask);
        double bestCovered = 0;
        foreach (var group in groups)
        {
            double cx = group.Average(c => c.Cx), cy = group.Average(c => c.Cy), r = group.Average(c => c.R);
            double hit = 0;
            for (int a = 0; a < 720; a++)
            {
                double t = a * Math.PI / 360.0;
                bool found = false;
                for (double rr = r - tolPx; rr <= r + tolPx; rr += 1)
                {
                    int x = (int)Math.Round(cx + rr * Math.Cos(t)), y = (int)Math.Round(cy + rr * Math.Sin(t));
                    if ((uint)x >= (uint)w || (uint)y >= (uint)h) continue;
                    if (mask.Data[y * w + x] > 0) { found = true; break; }
                }
                if (found) hit++;
            }
            bestCovered = Math.Max(bestCovered, 100.0 * hit / 720);
        }

        var fitted = groups.Select(g => new Circle
        {
            Cx = g.Average(c => c.Cx),
            Cy = g.Average(c => c.Cy),
            R = g.Average(c => c.R),
            RmsError = g.Average(c => c.RmsError),
            Area = g.Sum(c => c.Area),
        }).ToList();
        return new Result(mask, drawn, before, after.Count, groups.Count, bestCovered, gapsClosed, fitted);
    }

    /// <summary>رسم قوس بمعادلة الدايرة، بعرض <paramref name="half"/> بكسل من كل ناحية، وحواف ناعمة.</summary>
    private static void DrawArc(Mask target, double cx, double cy, double r, double half, double fromDeg, double toDeg)
    {
        int w = target.Width, h = target.Height;
        int x0 = Math.Max(0, (int)Math.Floor(cx - r - half - 2));
        int x1 = Math.Min(w - 1, (int)Math.Ceiling(cx + r + half + 2));
        int y0 = Math.Max(0, (int)Math.Floor(cy - r - half - 2));
        int y1 = Math.Min(h - 1, (int)Math.Ceiling(cy + r + half + 2));

        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                double dx = x - cx, dy = y - cy;
                double dist = Math.Sqrt(dx * dx + dy * dy);
                double edge = Math.Abs(dist - r) - half;      // سالب جوه الشريط
                if (edge > 1) continue;
                double coverage = edge <= 0 ? 1 : 1 - edge;    // حواف anti-aliased
                if (coverage <= 0) continue;

                double deg = Math.Atan2(dy, dx) * 180 / Math.PI;
                if (deg < 0) deg += 360;
                if (!InArc(deg, fromDeg, toDeg)) continue;

                byte value = (byte)Math.Round(Math.Clamp(coverage, 0, 1) * 255);
                int p = y * w + x;
                if (target.Data[p] < value) target.Data[p] = value;
            }
    }

    private static bool InArc(double deg, double fromDeg, double toDeg)
    {
        double from = ((fromDeg % 360) + 360) % 360;
        double to = ((toDeg % 360) + 360) % 360;
        return from <= to ? deg >= from && deg <= to : deg >= from || deg <= to;
    }

    private static List<List<int>> FindComponents(Mask mask)
    {
        int w = mask.Width, h = mask.Height;
        var seen = new bool[mask.Data.Length];
        var result = new List<List<int>>();
        var stack = new Stack<int>();
        for (int i = 0; i < mask.Data.Length; i++)
        {
            if (seen[i] || mask.Data[i] == 0) continue;
            var comp = new List<int>();
            stack.Push(i);
            seen[i] = true;
            while (stack.Count > 0)
            {
                int p = stack.Pop();
                comp.Add(p);
                int x = p % w, y = p / w;
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dy == 0) continue;
                        int nx = x + dx, ny = y + dy;
                        if ((uint)nx >= (uint)w || (uint)ny >= (uint)h) continue;
                        int q = ny * w + nx;
                        if (seen[q] || mask.Data[q] == 0) continue;
                        seen[q] = true;
                        stack.Push(q);
                    }
            }
            result.Add(comp);
        }
        return result;
    }

    /// <summary>fit دايرة بأقل المربعات (Kasa): x²+y²+Dx+Ey+F = 0.</summary>
    private static bool TryFitCircle(List<int> pixels, int width, out double cx, out double cy, out double r, out double rms)
    {
        cx = cy = r = rms = 0;
        int n = pixels.Count;
        if (n < 3) return false;

        double sx = 0, sy = 0, sxx = 0, syy = 0, sxy = 0, sxz = 0, syz = 0, sz = 0;
        foreach (int p in pixels)
        {
            double x = p % width, y = p / width;
            double z = x * x + y * y;
            sx += x; sy += y; sxx += x * x; syy += y * y; sxy += x * y;
            sxz += x * z; syz += y * z; sz += z;
        }

        double[,] m =
        {
            { sxx, sxy, sx },
            { sxy, syy, sy },
            { sx,  sy,  n  },
        };
        double[] b = { -sxz, -syz, -sz };

        if (!Solve3(m, b, out double a, out double bb, out double c)) return false;

        cx = -a / 2;
        cy = -bb / 2;
        double r2 = cx * cx + cy * cy - c;
        if (r2 <= 0) return false;
        r = Math.Sqrt(r2);

        double sum = 0;
        foreach (int p in pixels)
        {
            double x = p % width, y = p / width;
            double d = Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy)) - r;
            sum += d * d;
        }
        rms = Math.Sqrt(sum / n);
        return true;
    }

    private static bool Solve3(double[,] m, double[] b, out double x, out double y, out double z)
    {
        x = y = z = 0;
        double det = m[0, 0] * (m[1, 1] * m[2, 2] - m[1, 2] * m[2, 1])
                   - m[0, 1] * (m[1, 0] * m[2, 2] - m[1, 2] * m[2, 0])
                   + m[0, 2] * (m[1, 0] * m[2, 1] - m[1, 1] * m[2, 0]);
        if (Math.Abs(det) < 1e-9) return false;

        double D(double[,] mm)
        {
            return mm[0, 0] * (mm[1, 1] * mm[2, 2] - mm[1, 2] * mm[2, 1])
                 - mm[0, 1] * (mm[1, 0] * mm[2, 2] - mm[1, 2] * mm[2, 0])
                 + mm[0, 2] * (mm[1, 0] * mm[2, 1] - mm[1, 1] * mm[2, 0]);
        }

        var mx = (double[,])m.Clone(); mx[0, 0] = b[0]; mx[1, 0] = b[1]; mx[2, 0] = b[2];
        var my = (double[,])m.Clone(); my[0, 1] = b[0]; my[1, 1] = b[1]; my[2, 1] = b[2];
        var mz = (double[,])m.Clone(); mz[0, 2] = b[0]; mz[1, 2] = b[1]; mz[2, 2] = b[2];

        x = D(mx) / det;
        y = D(my) / det;
        z = D(mz) / det;
        return true;
    }

    /// <summary>closing دائري على مصفوفة تغطية الزوايا (يمسح الثقوب الأقصر من نصف القطر).</summary>
    private static bool[] SmoothCircular(bool[] covered, int radius)
    {
        int n = covered.Length;
        var dilated = new bool[n];
        for (int i = 0; i < n; i++)
        {
            if (!covered[i]) continue;
            for (int d = -radius; d <= radius; d++) dilated[((i + d) % n + n) % n] = true;
        }
        var eroded = new bool[n];
        for (int i = 0; i < n; i++)
        {
            bool all = true;
            for (int d = -radius; d <= radius; d++)
                if (!dilated[((i + d) % n + n) % n]) { all = false; break; }
            eroded[i] = all;
        }
        // الأقواس الأصلية بترجع زي ما هي، والثقوب بتتقفل
        for (int i = 0; i < n; i++) if (covered[i]) eroded[i] = true;
        return eroded;
    }
}
