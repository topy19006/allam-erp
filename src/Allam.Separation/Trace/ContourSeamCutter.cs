namespace Allam.Separation.Trace;

/// <summary>
/// قطع الكونتور عند خط أفقي (خط القطع بين شريحتين). التتبع بيمشي على حدود البكسل، فكل
/// كونتور بيلمس الخط بيطلّع طرفين عنده: بنقطعه عندهم ونسيب الناحية المطلوبة بس.
/// <para>
/// القاعدة: النقط اللي على الخط نفسه (|y - cut| ≤ eps) مش بتتحسب في أي ناحية — دي خط اللحام
/// نفسه، وبتتساب للأطراف. يعني شريحة شكلها كله فوق الخط وبيلمس بضلعة على الخط: بيتقطع عند
/// طرفي الضلعة، والجزء اللي فوق بس هو اللي بيفضل.
/// </para>
/// </summary>
internal static class ContourSeamCutter
{
    private const double Eps = 1e-6;

    /// <summary>جزء من كونتور: نقاطه + خط القطع اللي كل طرف واقف عليه (‎-١ = طرف مش على خط قطع).</summary>
    internal readonly record struct Piece(List<VectorPoint> Points, int StartY, int EndY);

    /// <summary>يقطع حلقة مغلقة عند خط y، ويرجّع الأجزاء اللي في الناحية المطلوبة.</summary>
    public static List<Piece> CutRing(IReadOnlyList<VectorPoint> ring, int y, bool keepAbove)
    {
        int n = ring.Count;
        int start = -1;
        for (int i = 0; i < n; i++)
            if (!InSide(ring[i], y, keepAbove)) { start = i; break; }

        // الحلقة كلها في الناحية المطلوبة: مفيش قطع
        if (start < 0) return new List<Piece> { new(new List<VectorPoint>(ring), -1, -1) };

        var pieces = new List<Piece>();
        List<VectorPoint>? current = null;
        for (int k = 0; k < n; k++)
        {
            var a = ring[(start + k) % n];
            var b = ring[(start + k + 1) % n];
            bool aIn = InSide(a, y, keepAbove);
            bool bIn = InSide(b, y, keepAbove);

            if (aIn)
            {
                current ??= new List<VectorPoint>();
                current.Add(a);
                if (bIn) continue;
                current.Add(Cross(a, b, y));
                AddPiece(pieces, current, y, y);
                current = null;
            }
            else if (bIn)
            {
                current = new List<VectorPoint> { Cross(a, b, y) };
            }
        }

        if (current is not null) AddPiece(pieces, current, y, y);
        return pieces;
    }

    /// <summary>يقطع مسار مفتوح (ناتج قطع سابق) عند خط تاني.</summary>
    public static List<Piece> CutOpen(IReadOnlyList<VectorPoint> line, int startY, int endY, int y, bool keepAbove)
    {
        var pieces = new List<Piece>();
        List<VectorPoint>? current = null;
        int currentStartY = startY;

        for (int i = 0; i + 1 < line.Count; i++)
        {
            var a = line[i];
            var b = line[i + 1];
            bool aIn = InSide(a, y, keepAbove);
            bool bIn = InSide(b, y, keepAbove);

            if (aIn)
            {
                if (current is null) { current = new List<VectorPoint>(); currentStartY = startY; }
                current.Add(a);
                if (bIn) continue;
                current.Add(Cross(a, b, y));
                AddPiece(pieces, current, currentStartY, y);
                current = null;
            }
            else if (bIn)
            {
                current = new List<VectorPoint> { Cross(a, b, y) };
                currentStartY = y;
            }
        }

        if (current is not null)
        {
            current.Add(line[^1]);
            AddPiece(pieces, current, currentStartY, endY);
        }
        return pieces;
    }

    private static void AddPiece(List<Piece> pieces, List<VectorPoint> points, int startY, int endY)
    {
        var cleaned = Dedupe(points);
        if (cleaned.Count >= 2) pieces.Add(new Piece(cleaned, startY, endY));
    }

    /// <summary>يشيل النقط المتكررة المتتالية (نقطة القطع ممكن تتكرر مع نقطة أصلية).</summary>
    public static List<VectorPoint> Dedupe(IReadOnlyList<VectorPoint> points)
    {
        var result = new List<VectorPoint>(points.Count);
        foreach (var p in points)
            if (result.Count == 0 || !Same(result[^1], p)) result.Add(p);
        return result;
    }

    private static bool Same(VectorPoint a, VectorPoint b)
        => Math.Abs(a.X - b.X) <= Eps && Math.Abs(a.Y - b.Y) <= Eps;

    private static bool InSide(VectorPoint p, double y, bool keepAbove)
        => keepAbove ? p.Y < y - Eps : p.Y > y + Eps;

    private static VectorPoint Cross(VectorPoint a, VectorPoint b, double y)
    {
        if (Math.Abs(a.Y - y) <= Eps) return new VectorPoint(a.X, y);
        if (Math.Abs(b.Y - y) <= Eps) return new VectorPoint(b.X, y);
        double t = (y - a.Y) / (b.Y - a.Y);
        return new VectorPoint(a.X + t * (b.X - a.X), y);
    }
}
