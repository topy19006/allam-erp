using Allam.Separation.Trace;

namespace Allam.Separation.Trace;

/// <summary>قطعة منحنى بيزيه تكعيبية بأربع نقاط تحكّم (مليمتر).</summary>
public readonly record struct CubicSegment(VectorPoint P0, VectorPoint C1, VectorPoint C2, VectorPoint P1);

/// <summary>
/// تركيب منحنيات بيزيه على حد متتبَّع (زي Potrace / Image Trace): بنقسم الحدّ لقطع، كل قطعة
/// بتتركب بمنحنى تكعيبي بأقل مربعات، ولو الخطأ أكبر من المسموح بنقسّمها ونعيد. النتيجة بتطلع
/// حروف ناعمة بحواف متصلة بدل خطوط مضلعة فيها زوايا مكسّرة.
/// </summary>
public static class BezierFitter
{
    /// <summary>أقصى عدد نقاط في القطعة الواحدة قبل ما نعتبرها مستقيمة.</summary>
    private const int MaxRecursionDepth = 24;

    /// <summary>بيركب منحنيات على حد مقفول أو مفتوح، ويرجّع القطع.</summary>
    public static List<CubicSegment> Fit(IReadOnlyList<VectorPoint> points, double tolerance, bool closed = true)
    {
        ArgumentNullException.ThrowIfNull(points);
        var segments = new List<CubicSegment>();
        if (points.Count < 3) return segments;

        var pts = new List<VectorPoint>(points);
        if (closed && !Near(pts[0], pts[^1])) pts.Add(pts[0]);

        var (t1, t2) = Tangents(pts, 0, pts.Count - 1);
        FitCubic(pts, 0, pts.Count - 1, t1, t2, tolerance, segments, 0);
        return segments;
    }

    /// <summary>
    /// بيركب المنحنيات ويفردها لنقاط كثيفة بخطوة صغيرة — ده اللي بيتخزن في
    /// <see cref="VectorSubPath.Points"/> عشان الموديل يفضل خطوط مضلعة لكن ناعمة.
    /// </summary>
    public static List<VectorPoint> FitToPolyline(
        IReadOnlyList<VectorPoint> points, double tolerance, double flattenStepMm, bool closed = true)
    {
        var segments = Fit(points, tolerance, closed);
        if (segments.Count == 0) return new List<VectorPoint>(points);

        var result = new List<VectorPoint>(segments.Count * 8);
        double step = flattenStepMm > 0 ? flattenStepMm : Math.Max(tolerance * 0.5, 0.01);

        foreach (var segment in segments)
        {
            double length = ApproxLength(segment);
            int steps = Math.Clamp((int)Math.Ceiling(length / step), 2, 24);
            for (int i = 0; i < steps; i++)
            {
                double t = (double)i / steps;
                result.Add(Evaluate(segment, t));
            }
        }
        return RemoveDuplicates(result);
    }

    public static VectorPoint Evaluate(CubicSegment s, double t)
    {
        double u = 1 - t;
        double b0 = u * u * u, b1 = 3 * u * u * t, b2 = 3 * u * t * t, b3 = t * t * t;
        return new VectorPoint(
            b0 * s.P0.X + b1 * s.C1.X + b2 * s.C2.X + b3 * s.P1.X,
            b0 * s.P0.Y + b1 * s.C1.Y + b2 * s.C2.Y + b3 * s.P1.Y);
    }

    private static void FitCubic(
        IReadOnlyList<VectorPoint> points, int first, int last,
        VectorPoint t1, VectorPoint t2, double tolerance,
        List<CubicSegment> output, int depth)
    {
        int count = last - first + 1;
        if (count == 2)
        {
            double dist = Distance(points[first], points[last]) / 3.0;
            output.Add(new CubicSegment(
                points[first],
                new VectorPoint(points[first].X + t1.X * dist, points[first].Y + t1.Y * dist),
                new VectorPoint(points[last].X + t2.X * dist, points[last].Y + t2.Y * dist),
                points[last]));
            return;
        }

        var u = ChordLengthParameterize(points, first, last);
        var (c1, c2) = LeastSquaresFit(points, first, last, u, t1, t2);
        double error = MaxError(points, first, last, u, new CubicSegment(points[first], c1, c2, points[last]));

        double limit = tolerance * tolerance;
        if (error <= limit || depth >= MaxRecursionDepth)
        {
            output.Add(new CubicSegment(points[first], c1, c2, points[last]));
            return;
        }

        // لو الخطأ كبير: نعيد التوزيع على بارامترات أقرب (Newton) مرة، وبعدها نقسم عند أكبر خطأ.
        if (error < limit * 4)
        {
            var improved = Reparameterize(points, first, last, u, new CubicSegment(points[first], c1, c2, points[last]));
            (c1, c2) = LeastSquaresFit(points, first, last, improved, t1, t2);
            double secondError = MaxError(points, first, last, improved, new CubicSegment(points[first], c1, c2, points[last]));
            if (secondError <= limit)
            {
                output.Add(new CubicSegment(points[first], c1, c2, points[last]));
                return;
            }
        }

        int split = SplitPoint(points, first, last, u, new CubicSegment(points[first], c1, c2, points[last]));
        split = Math.Clamp(split, first + 1, last - 1);
        var centerTangent = Normalize(new VectorPoint(
            points[split - 1].X - points[split + 1].X,
            points[split - 1].Y - points[split + 1].Y));

        FitCubic(points, first, split, t1, centerTangent, tolerance, output, depth + 1);
        FitCubic(points, split, last, new VectorPoint(-centerTangent.X, -centerTangent.Y), t2, tolerance, output, depth + 1);
    }

    private static (VectorPoint T1, VectorPoint T2) Tangents(IReadOnlyList<VectorPoint> points, int first, int last)
    {
        var t1 = Normalize(new VectorPoint(points[first + 1].X - points[first].X, points[first + 1].Y - points[first].Y));
        var t2 = Normalize(new VectorPoint(points[last - 1].X - points[last].X, points[last - 1].Y - points[last].Y));
        return (t1, t2);
    }

    private static double[] ChordLengthParameterize(IReadOnlyList<VectorPoint> points, int first, int last)
    {
        var u = new double[last - first + 1];
        u[0] = 0;
        for (int i = first + 1; i <= last; i++)
            u[i - first] = u[i - first - 1] + Distance(points[i], points[i - 1]);
        double total = u[^1];
        if (total <= 0) total = 1;
        for (int i = 0; i < u.Length; i++) u[i] /= total;
        return u;
    }

    private static (VectorPoint C1, VectorPoint C2) LeastSquaresFit(
        IReadOnlyList<VectorPoint> points, int first, int last, double[] u, VectorPoint t1, VectorPoint t2)
    {
        int n = last - first + 1;
        double c00 = 0, c01 = 0, c11 = 0, x0 = 0, x1 = 0;

        for (int i = 0; i < n; i++)
        {
            double t = u[i], s = 1 - t;
            double b0 = s * s * s, b1 = 3 * s * s * t, b2 = 3 * s * t * t, b3 = t * t * t;
            double a0x = t1.X * b1, a0y = t1.Y * b1;
            double a1x = t2.X * b2, a1y = t2.Y * b2;

            c00 += a0x * a0x + a0y * a0y;
            c01 += a0x * a1x + a0y * a1y;
            c11 += a1x * a1x + a1y * a1y;

            double px = points[first + i].X - (points[first].X * (b0 + b1) + points[last].X * (b2 + b3));
            double py = points[first + i].Y - (points[first].Y * (b0 + b1) + points[last].Y * (b2 + b3));
            x0 += a0x * px + a0y * py;
            x1 += a1x * px + a1y * py;
        }

        double det = c00 * c11 - c01 * c01;
        double alpha1, alpha2;
        if (Math.Abs(det) < 1e-12)
        {
            double chord = Distance(points[first], points[last]) / 3.0;
            alpha1 = alpha2 = chord;
        }
        else
        {
            alpha1 = (x0 * c11 - x1 * c01) / det;
            alpha2 = (c00 * x1 - c01 * x0) / det;
        }

        double limit = Distance(points[first], points[last]);
        if (alpha1 < 1e-6 || alpha2 < 1e-6 || alpha1 > limit * 2 || alpha2 > limit * 2)
        {
            alpha1 = alpha2 = Distance(points[first], points[last]) / 3.0;
        }

        return (
            new VectorPoint(points[first].X + t1.X * alpha1, points[first].Y + t1.Y * alpha1),
            new VectorPoint(points[last].X + t2.X * alpha2, points[last].Y + t2.Y * alpha2));
    }

    private static double MaxError(IReadOnlyList<VectorPoint> points, int first, int last, double[] u, CubicSegment curve)
    {
        double worst = 0;
        for (int i = 1; i < last - first; i++)
        {
            var p = Evaluate(curve, u[i]);
            double d = Distance(p, points[first + i]);
            worst = Math.Max(worst, d * d);
        }
        return worst;
    }

    private static int SplitPoint(IReadOnlyList<VectorPoint> points, int first, int last, double[] u, CubicSegment curve)
    {
        double worst = -1;
        int split = (first + last) / 2;
        for (int i = 1; i < last - first; i++)
        {
            double d = Distance(Evaluate(curve, u[i]), points[first + i]);
            if (d > worst) { worst = d; split = first + i; }
        }
        return split;
    }

    private static double[] Reparameterize(IReadOnlyList<VectorPoint> points, int first, int last, double[] u, CubicSegment curve)
    {
        var result = new double[u.Length];
        for (int i = 0; i < u.Length; i++)
            result[i] = NewtonRaphson(curve, points[first + i], u[i]);
        return result;
    }

    private static double NewtonRaphson(CubicSegment s, VectorPoint point, double t)
    {
        double u = 1 - t;
        var p = Evaluate(s, t);
        var d1 = new VectorPoint(
            3 * (u * u * (s.C1.X - s.P0.X) + 2 * u * t * (s.C2.X - s.C1.X) + t * t * (s.P1.X - s.C2.X)),
            3 * (u * u * (s.C1.Y - s.P0.Y) + 2 * u * t * (s.C2.Y - s.C1.Y) + t * t * (s.P1.Y - s.C2.Y)));
        var d2 = new VectorPoint(
            6 * (u * (s.C2.X - 2 * s.C1.X + s.P0.X) + t * (s.P1.X - 2 * s.C2.X + s.C1.X)),
            6 * (u * (s.C2.Y - 2 * s.C1.Y + s.P0.Y) + t * (s.P1.Y - 2 * s.C2.Y + s.C1.Y)));

        double numerator = (p.X - point.X) * d1.X + (p.Y - point.Y) * d1.Y;
        double denominator = d1.X * d1.X + d1.Y * d1.Y + (p.X - point.X) * d2.X + (p.Y - point.Y) * d2.Y;
        if (Math.Abs(denominator) < 1e-12) return t;
        return Math.Clamp(t - numerator / denominator, 0, 1);
    }

    private static double ApproxLength(CubicSegment s)
    {
        double length = 0;
        var previous = s.P0;
        for (int i = 1; i <= 4; i++)
        {
            var p = Evaluate(s, i / 4.0);
            length += Distance(previous, p);
            previous = p;
        }
        return length;
    }

    private static List<VectorPoint> RemoveDuplicates(List<VectorPoint> points)
    {
        var result = new List<VectorPoint>(points.Count);
        foreach (var p in points)
            if (result.Count == 0 || !Near(result[^1], p)) result.Add(p);
        return result;
    }

    private static bool Near(VectorPoint a, VectorPoint b) =>
        Math.Abs(a.X - b.X) < 1e-9 && Math.Abs(a.Y - b.Y) < 1e-9;

    private static double Distance(VectorPoint a, VectorPoint b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    private static VectorPoint Normalize(VectorPoint v)
    {
        double length = Math.Sqrt(v.X * v.X + v.Y * v.Y);
        return length < 1e-12 ? new VectorPoint(0, 0) : new VectorPoint(v.X / length, v.Y / length);
    }
}
