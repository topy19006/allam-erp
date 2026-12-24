namespace Allam.Separation.Trace;

/// <summary>
/// تبسيط وتنعيم المسارات: Douglas-Peucker يشيل نقاط السلم اللي بيسيبها التتبع،
/// والتنعيم بيقوّم الحواف مع الحفاظ على الأركان الحادة (زوايا التصميم).
/// </summary>
public static class PathSimplifier
{
    /// <summary>مساحة المضلع المغلقة (صيغة الحذاء)، بالموجب.</summary>
    public static double Area(IReadOnlyList<VectorPoint> points)
    {
        if (points.Count < 3) return 0;
        double sum = 0;
        for (int i = 0; i < points.Count; i++)
        {
            var a = points[i];
            var b = points[(i + 1) % points.Count];
            sum += a.X * b.Y - b.X * a.Y;
        }
        return Math.Abs(sum) / 2.0;
    }

    /// <summary>يشيل النقط اللي على نفس الخط — ناتج التتبع بيكون سلّم بخطوات بكسل.</summary>
    public static List<VectorPoint> RemoveCollinear(IReadOnlyList<VectorPoint> points, double epsilon = 1e-9)
    {
        // نشيل أي تكرار متتالي (بما فيه نقطة البداية لو اتكررت في الآخر)
        var unique = new List<VectorPoint>(points.Count);
        foreach (var p in points)
            if (unique.Count == 0 || unique[^1] != p) unique.Add(p);
        while (unique.Count > 1 && unique[0] == unique[^1]) unique.RemoveAt(unique.Count - 1);
        points = unique;

        var result = new List<VectorPoint>(points.Count);
        int n = points.Count;
        for (int i = 0; i < n; i++)
        {
            var prev = points[(i - 1 + n) % n];
            var cur = points[i];
            var next = points[(i + 1) % n];
            double cross = (cur.X - prev.X) * (next.Y - cur.Y) - (cur.Y - prev.Y) * (next.X - cur.X);
            if (Math.Abs(cross) > epsilon) result.Add(cur);
        }
        return result.Count >= 3 ? result : new List<VectorPoint>(points);
    }

    /// <summary>Douglas-Peucker على مسار مغلق: يقسمه عند أبعد نقطة عن البداية ثم يبسّط كل نص.</summary>
    public static List<VectorPoint> Simplify(IReadOnlyList<VectorPoint> points, double tolerance)
    {
        if (points.Count < 4 || tolerance <= 0) return new List<VectorPoint>(points);

        int far = 0;
        double farDist = -1;
        for (int i = 1; i < points.Count; i++)
        {
            double dx = points[i].X - points[0].X;
            double dy = points[i].Y - points[0].Y;
            double d = dx * dx + dy * dy;
            if (d > farDist) { farDist = d; far = i; }
        }

        var first = new List<VectorPoint>();
        for (int i = 0; i <= far; i++) first.Add(points[i]);
        var second = new List<VectorPoint>();
        for (int i = far; i < points.Count; i++) second.Add(points[i]);
        second.Add(points[0]);

        var simplified = new List<VectorPoint>();
        simplified.AddRange(SimplifyChain(first, tolerance));
        var tail = SimplifyChain(second, tolerance);
        // أول نقطة في النص التاني هي آخر نقطة في الأول، وآخرها هي البداية
        simplified.AddRange(tail.Skip(1).Take(Math.Max(0, tail.Count - 2)));
        return simplified.Count >= 3 ? simplified : new List<VectorPoint>(points);
    }

    private static List<VectorPoint> SimplifyChain(IReadOnlyList<VectorPoint> chain, double tolerance)
    {
        var keep = new bool[chain.Count];
        keep[0] = true;
        keep[^1] = true;
        var stack = new Stack<(int From, int To)>();
        stack.Push((0, chain.Count - 1));
        while (stack.Count > 0)
        {
            var (from, to) = stack.Pop();
            if (to <= from + 1) continue;
            double maxDist = -1;
            int index = -1;
            for (int i = from + 1; i < to; i++)
            {
                double d = PerpendicularDistance(chain[i], chain[from], chain[to]);
                if (d > maxDist) { maxDist = d; index = i; }
            }
            if (index > 0 && maxDist > tolerance)
            {
                keep[index] = true;
                stack.Push((from, index));
                stack.Push((index, to));
            }
        }

        var result = new List<VectorPoint>();
        for (int i = 0; i < chain.Count; i++)
            if (keep[i]) result.Add(chain[i]);
        return result;
    }

    private static double PerpendicularDistance(VectorPoint p, VectorPoint a, VectorPoint b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y;
        double len = Math.Sqrt(dx * dx + dy * dy);
        if (len < 1e-12) return Math.Sqrt((p.X - a.X) * (p.X - a.X) + (p.Y - a.Y) * (p.Y - a.Y));
        return Math.Abs(dy * p.X - dx * p.Y + b.X * a.Y - b.Y * a.X) / len;
    }

    /// <summary>
    /// تنعيم لاپلاسي للنقط اللي مش أركان. الركن = زاوية داخلية أقل من
    /// <paramref name="cornerAngleDeg"/>، وبيتساب ثابت عشان الحروف والزوايا ما تدوبش.
    /// </summary>
    public static List<VectorPoint> Smooth(IReadOnlyList<VectorPoint> points, int iterations, double cornerAngleDeg = 75)
    {
        if (iterations <= 0 || points.Count < 4) return new List<VectorPoint>(points);

        int n = points.Count;
        var current = new List<VectorPoint>(points);
        var fixedPoint = new bool[n];
        double cornerCos = Math.Cos(cornerAngleDeg * Math.PI / 180.0);

        for (int i = 0; i < n; i++)
        {
            var prev = current[(i - 1 + n) % n];
            var cur = current[i];
            var next = current[(i + 1) % n];
            double ax = cur.X - prev.X, ay = cur.Y - prev.Y;
            double bx = next.X - cur.X, by = next.Y - cur.Y;
            double la = Math.Sqrt(ax * ax + ay * ay), lb = Math.Sqrt(bx * bx + by * by);
            if (la < 1e-9 || lb < 1e-9) { fixedPoint[i] = true; continue; }
            double cos = (ax * bx + ay * by) / (la * lb);
            // cos = 1 معناها مسار مستقيم، و0 معناها لف 90°. أي لف أوسع من الزاوية المحددة = ركن ثابت
            fixedPoint[i] = cos < cornerCos;
        }

        for (int pass = 0; pass < iterations; pass++)
        {
            var nextPoints = new List<VectorPoint>(n);
            for (int i = 0; i < n; i++)
            {
                if (fixedPoint[i]) { nextPoints.Add(current[i]); continue; }
                var prev = current[(i - 1 + n) % n];
                var cur = current[i];
                var next = current[(i + 1) % n];
                nextPoints.Add(new VectorPoint(
                    0.5 * cur.X + 0.25 * (prev.X + next.X),
                    0.5 * cur.Y + 0.25 * (prev.Y + next.Y)));
            }
            current = nextPoints;
        }

        return current;
    }
}
