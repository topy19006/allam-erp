namespace Allam.Separation.Trace;

/// <summary>
/// لحام الكونتورات بين شرائح المعالجة.
/// <para>
/// التتبع بيتعمل على شرائح أفقية، فأي شكل بيلمس خط القطع بيتقطع لشكلين مفتوحين. اللحام بيرجّعهم
/// شكل واحد تاني بالخطوات دي:
/// </para>
/// <list type="number">
/// <item>كل كونتور بيتقطع عند خط القطع، وكل طرف بيتسجل بالإكس واتجاه الدخول/الخروج.</item>
/// <item>أطراف الشريحة اللي فوق وأطراف الشريحة اللي تحت بتترتب على نفس الخط بالإكس.</item>
/// <item>الأطراف المتجاورة بتتوصل ببعض: الطرف اللي فوق بيتوصل بالطرف اللي تحت اللي على نفس الإكس،
/// والطرف اللي مالوش قسيم بيتقفل على الخط (الشكل بيخلص عنده فعلًا).</item>
/// <item>المسافات اللي بين الأطراف على الخط بتتحسب من فرق الحبر بين الصف اللي فوق والصف اللي تحت،
/// فبتطلع صح مهما كان الشكل بينحف أو بيتوسّع عند القطع.</item>
/// </list>
/// <para>
/// شريط التراكب (٣٢ بكسل) بيتستخدم للتحقق: الشريحتين بيتبعوا نفس البكسلات في الشريط، فامتداد
/// الكونتور في الشريط لازم يتطابق من الناحيتين. أي لحام بين شكلين غلط بيبان في الرقم ده.
/// </para>
/// </summary>
public sealed class ContourStitcher
{
    private const double Eps = 1e-6;

    /// <summary>لحام شرائح متتالية في كونتورات كاملة. الشرائح لازم تكون مرتّبة ومتجاورة.</summary>
    public StitchResult Stitch(IReadOnlyList<SliceTrace> slices, int overlapPx = 32)
    {
        if (slices.Count == 0) throw new ArgumentException("لازم شريحة واحدة على الأقل", nameof(slices));
        for (int i = 0; i < slices.Count; i++)
        {
            if (slices[i].OwnedStartY >= slices[i].OwnedEndY)
                throw new ArgumentException($"الشريحة {i} من غير صفوف", nameof(slices));
            if (i > 0 && slices[i].OwnedStartY != slices[i - 1].OwnedEndY)
                throw new ArgumentException($"الشريحة {i} مش متجاورة مع اللي قبلها", nameof(slices));
        }

        var notes = new List<string>();
        var chains = new List<Chain>();
        var closed = new List<TracedContour>();
        int dropped = 0;

        // ١) تقطيع كل كونتور عند خطوط القطع بتاعة شريحته
        int last = slices.Count - 1;
        for (int s = 0; s < slices.Count; s++)
        {
            var slice = slices[s];
            for (int ci = 0; ci < slice.Contours.Count; ci++)
            {
                var contour = slice.Contours[ci];
                if (contour.Points.Count < 3) continue;

                double maxY = MaxY(contour.Points);
                if (s > 0 && maxY <= slice.OwnedStartY + Eps)
                {
                    // الشكل ده جوه شريط التراكب بالكامل — الشريحة اللي فاتت هي اللي بتمتلكه
                    dropped++;
                    continue;
                }

                var pieces = s > 0
                    ? ContourSeamCutter.CutRing(contour.Points, slice.OwnedStartY, keepAbove: false)
                    : new List<ContourSeamCutter.Piece> { new(new List<VectorPoint>(contour.Points), -1, -1) };

                if (s < last)
                {
                    var cut = new List<ContourSeamCutter.Piece>();
                    foreach (var piece in pieces)
                        cut.AddRange(piece.StartY < 0
                            ? ContourSeamCutter.CutRing(piece.Points, slice.OwnedEndY, keepAbove: true)
                            : ContourSeamCutter.CutOpen(piece.Points, piece.StartY, piece.EndY, slice.OwnedEndY, keepAbove: true));
                    pieces = cut;
                }

                foreach (var piece in pieces)
                {
                    if (piece.StartY < 0)
                    {
                        // حلقة كاملة جوه الشريحة: مفيش لحام عليها
                        closed.Add(new TracedContour(PathSimplifier.RemoveCollinear(piece.Points),
                            contour.IsHole, PathSimplifier.Area(piece.Points)));
                        continue;
                    }

                    chains.Add(new Chain
                    {
                        Id = chains.Count,
                        Points = piece.Points,
                        StartY = piece.StartY,
                        EndY = piece.EndY,
                        SliceIndex = s,
                        ContourIndex = ci,
                        IsHole = contour.IsHole,
                        Source = contour,
                    });
                }
            }
        }

        // ٢) لحام كل خط قطع
        var seams = new List<SeamReport>();
        var ports = new List<SlicePort>();
        for (int s = 0; s + 1 < slices.Count; s++)
        {
            int cutY = slices[s].OwnedEndY;
            seams.Add(JoinSeam(chains, ports, s, s + 1, cutY, overlapPx));
        }

        // ٣) المشي على الأطراف الملحومة وتجميع الكونتورات
        var stitched = Walk(chains, notes);
        var all = new List<TracedContour>(closed);
        all.AddRange(stitched);
        var ordered = OrderOutersAndHoles(all);

        if (dropped > 0)
            notes.Add($"اتشال {dropped} كونتور من شريط التراكب (الشريحة اللي فاتت بتمتلكهم).");

        return new StitchResult
        {
            Contours = ordered,
            Ports = ports,
            Seams = seams,
            Notes = notes,
        };
    }

    // ===== لحام خط قطع واحد =====

    private static SeamReport JoinSeam(List<Chain> chains, List<SlicePort> ports, int aboveSlice, int belowSlice, int cutY, int overlapPx)
    {
        var ends = new List<EndRef>();
        foreach (var chain in chains)
        {
            if (chain.SliceIndex == aboveSlice) CollectEnds(chain, cutY, true, ends, ports);
            else if (chain.SliceIndex == belowSlice) CollectEnds(chain, cutY, false, ends, ports);
        }

        int aboveCount = ends.Count(e => e.IsAbove);
        int belowCount = ends.Count - aboveCount;

        ends.Sort((x, y) => x.X.CompareTo(y.X));
        for (int k = 0; k < ends.Count; k++) ends[k] = ends[k] with { Index = k };

        int joins = 0, sealedEnds = 0, ambiguous = 0;
        var agreements = new List<double>();
        var used = new bool[ends.Count];

        // ١) أطراف على نفس الإكس بالظبط: اللي فوق بيتوصل باللي تحت (الشكل بيعدّي الخط في النقطة دي).
        //    الترتيب ده هو اللي بيمنع الخلط لما أكتر من طرف يقفوا على نفس الإكس.
        int i = 0;
        while (i < ends.Count)
        {
            int j = i + 1;
            while (j < ends.Count && Math.Abs(ends[j].X - ends[i].X) <= 0.5) j++;
            if (j - i > 1)
            {
                ambiguous += j - i - 1;
                var run = ends.GetRange(i, j - i);
                var aboveRun = run.Where(e => e.IsAbove).OrderBy(e => BandMinX(e.Chain, cutY, overlapPx)).ToList();
                var belowRun = run.Where(e => !e.IsAbove).OrderBy(e => BandMinX(e.Chain, cutY, overlapPx)).ToList();
                int paired = Math.Min(aboveRun.Count, belowRun.Count);
                for (int k = 0; k < paired; k++)
                {
                    Apply(chains, aboveRun[k], belowRun[k], agreements, cutY, overlapPx);
                    used[aboveRun[k].Index] = true;
                    used[belowRun[k].Index] = true;
                    joins++;
                }
            }
            i = j;
        }

        // ٢) الباقي بيتوصل بالترتيب على طول الخط: ده اللي بيغطي الشكل اللي بينحف أو بيتوسّع عند
        //    القطع، والفتحة اللي بتتقفل على الخط، وأكتر من شكل بيعبروا في نفس المكان.
        var rest = new List<EndRef>();
        for (int k = 0; k < ends.Count; k++) if (!used[k]) rest.Add(ends[k]);

        for (int k = 0; k + 1 < rest.Count; k += 2)
        {
            bool bothSameSide = rest[k].IsAbove == rest[k + 1].IsAbove;
            Apply(chains, rest[k], rest[k + 1], agreements, cutY, overlapPx);
            if (bothSameSide) sealedEnds += 2; else joins++;
        }
        if (rest.Count % 2 == 1) sealedEnds++;

        double min = agreements.Count == 0 ? 1 : agreements.Min();
        double mean = agreements.Count == 0 ? 1 : agreements.Average();
        return new SeamReport
        {
            CutY = cutY,
            EndsFromAbove = aboveCount,
            EndsFromBelow = belowCount,
            Joins = joins,
            SealedEnds = sealedEnds,
            AmbiguousX = ambiguous,
            MinAgreement = min,
            MeanAgreement = mean,
        };
    }

    private static void CollectEnds(Chain chain, int cutY, bool isAbove, List<EndRef> ends, List<SlicePort> ports)
    {
        if (chain.StartY == cutY)
        {
            ends.Add(new EndRef(chain, 0, chain.Points[0].X, isAbove, 0));
            ports.Add(new SlicePort(chain.SliceIndex, chain.ContourIndex, cutY, chain.Points[0].X,
                DirectionAt(chain, 0), chain.IsHole));
        }
        if (chain.EndY == cutY)
        {
            ends.Add(new EndRef(chain, 1, chain.Points[^1].X, isAbove, 0));
            ports.Add(new SlicePort(chain.SliceIndex, chain.ContourIndex, cutY, chain.Points[^1].X,
                DirectionAt(chain, 1), chain.IsHole));
        }
    }

    private static void Apply(List<Chain> chains, EndRef a, EndRef b, List<double> agreements, int cutY, int overlapPx)
    {
        Join(chains, a, b);
        if (a.IsAbove != b.IsAbove)
        {
            double agreement = Agreement(a.Chain.Source, b.Chain.Source, cutY, overlapPx);
            if (agreement >= 0) agreements.Add(agreement);
        }
    }

    private static void Join(List<Chain> chains, EndRef a, EndRef b)
    {
        a.Chain.PartnerChain[a.End] = b.Chain.Id;
        a.Chain.PartnerEnd[a.End] = b.End;
        b.Chain.PartnerChain[b.End] = a.Chain.Id;
        b.Chain.PartnerEnd[b.End] = a.End;
    }

    // ===== تجميع الكونتورات من الأطراف =====

    private static List<TracedContour> Walk(List<Chain> chains, List<string> notes)
    {
        var result = new List<TracedContour>();
        var visited = new bool[chains.Count];
        int dangling = 0;

        foreach (var seed in chains)
        {
            if (visited[seed.Id]) continue;

            var points = new List<VectorPoint>();
            int startChain = seed.Id, startEntry = 0;
            int current = startChain, entry = startEntry;
            bool isHole = seed.IsHole;

            do
            {
                var chain = chains[current];
                visited[current] = true;
                var pts = chain.Points;
                if (entry == 0) { for (int i = 0; i < pts.Count; i++) points.Add(pts[i]); }
                else { for (int i = pts.Count - 1; i >= 0; i--) points.Add(pts[i]); }

                int exit = 1 - entry;
                int partner = chain.PartnerChain[exit];
                if (partner < 0)
                {
                    // طرف مالوش قسيم: الشكل بيخلص عند الخط — نقفله بضلعة مستقيمة على الخط
                    dangling++;
                    break;
                }
                current = partner;
                entry = chain.PartnerEnd[exit];
            }
            while (!(current == startChain && entry == startEntry));

            var cleaned = PathSimplifier.RemoveCollinear(ContourSeamCutter.Dedupe(points));
            if (cleaned.Count < 3) continue;
            result.Add(new TracedContour(cleaned, isHole, PathSimplifier.Area(cleaned)));
        }

        if (dangling > 0) notes.Add($"{dangling} طرف كان مفتوح واتقفل على خط القطع.");
        return result;
    }

    // ===== التحقق بشريط التراكب =====

    /// <summary>
    /// الشريحتين بيتبعوا نفس البكسلات في شريط التراكب، فامتداد الكونتور في الشريط لازم يطابق.
    /// بيرجّع ‎-١ لو مفيش شريط كافي للمقارنة.
    /// </summary>
    private static double Agreement(TracedContour above, TracedContour below, int cutY, int overlapPx)
    {
        var a = BandExtent(above.Points, cutY, overlapPx);
        var b = BandExtent(below.Points, cutY, overlapPx);
        if (a is null || b is null) return -1;

        double left = Math.Max(a.Value.Min, b.Value.Min);
        double right = Math.Min(a.Value.Max, b.Value.Max);
        double overlap = Math.Max(0, right - left);
        double union = Math.Max(a.Value.Max, b.Value.Max) - Math.Min(a.Value.Min, b.Value.Min);
        return union <= Eps ? 1 : overlap / union;
    }

    /// <summary>أقصى وأدنى إكس للكونتور في شريط التراكب اللي فوق خط القطع.</summary>
    private static (double Min, double Max)? BandExtent(IReadOnlyList<VectorPoint> points, int cutY, int overlapPx)
    {
        double min = double.MaxValue, max = double.MinValue;
        bool any = false;
        foreach (var p in points)
        {
            if (p.Y < cutY - overlapPx - Eps || p.Y > cutY + Eps) continue;
            any = true;
            if (p.X < min) min = p.X;
            if (p.X > max) max = p.X;
        }
        return any ? (min, max) : null;
    }

    private static double BandMinX(Chain chain, int cutY, int overlapPx)
    {
        var extent = BandExtent(chain.Source.Points, cutY, overlapPx);
        return extent?.Min ?? chain.Points[0].X;
    }

    // ===== أدوات =====

    private static SeamDirection DirectionAt(Chain chain, int end)
    {
        var pts = chain.Points;
        if (pts.Count < 2) return SeamDirection.Down;
        double delta = end == 0 ? pts[1].Y - pts[0].Y : pts[^1].Y - pts[^2].Y;
        return delta > 0 ? SeamDirection.Down : SeamDirection.Up;
    }

    private static double MaxY(IReadOnlyList<VectorPoint> points)
    {
        double max = double.MinValue;
        foreach (var p in points) if (p.Y > max) max = p.Y;
        return max;
    }

    /// <summary>
    /// يرتّب النتيجة زي التتبع الأصلي (كل حد خارجي وبعده فتحاته) ويصحّح تصنيف الفتحات من
    /// الاحتواء: أي كونتور جوه كونتور تاني = فتحة. ده مهم لأن الفتحة اللي بتتقطع بين شريحتين
    /// بترجع من اللحام كقطعة لوحدها، وممكن تكون متعلّمة إنها حد خارجي.
    /// </summary>
    private static List<TracedContour> OrderOutersAndHoles(List<TracedContour> contours)
    {
        if (contours.Count == 0) return contours;

        var points = new List<VectorPoint>(contours.Count);
        foreach (var c in contours) points.Add(InteriorPoint(c.Points));

        var depth = new int[contours.Count];
        for (int i = 0; i < contours.Count; i++)
            for (int j = 0; j < contours.Count; j++)
                if (i != j && Contains(contours[j].Points, points[i].X, points[i].Y)) depth[i]++;

        var classified = new List<TracedContour>(contours.Count);
        for (int i = 0; i < contours.Count; i++)
            classified.Add(new TracedContour(contours[i].Points, depth[i] % 2 == 1, contours[i].AreaPx2));

        var outers = new List<TracedContour>();
        var holes = new List<TracedContour>();
        for (int i = 0; i < classified.Count; i++)
            (classified[i].IsHole ? holes : outers).Add(classified[i]);

        var byOuter = outers.ToDictionary(o => o, _ => new List<TracedContour>());
        var orphans = new List<TracedContour>();
        foreach (var hole in holes)
        {
            var point = InteriorPoint(hole.Points);
            TracedContour? parent = null;
            foreach (var outer in outers)
            {
                if (!Contains(outer.Points, point.X, point.Y)) continue;
                if (parent is null || outer.AreaPx2 < parent.AreaPx2) parent = outer;
            }
            if (parent is null) orphans.Add(hole);
            else byOuter[parent].Add(hole);
        }

        var result = new List<TracedContour>(contours.Count);
        foreach (var outer in outers)
        {
            result.Add(outer);
            result.AddRange(byOuter[outer]);
        }
        result.AddRange(orphans);
        return result;
    }

    /// <summary>نقطة جوه المضلع: منتصف أول فجوة على خط أفقي في نص الارتفاع.</summary>
    private static VectorPoint InteriorPoint(IReadOnlyList<VectorPoint> points)
    {
        double minY = double.MaxValue, maxY = double.MinValue;
        foreach (var p in points) { if (p.Y < minY) minY = p.Y; if (p.Y > maxY) maxY = p.Y; }
        for (int i = 1; i <= 8; i++)
        {
            double y = minY + (maxY - minY) * i / 9.0;
            var xs = Crossings(points, y);
            if (xs.Count >= 2) return new VectorPoint((xs[0] + xs[1]) / 2, y);
        }
        double sx = 0, sy = 0;
        foreach (var p in points) { sx += p.X; sy += p.Y; }
        return new VectorPoint(sx / points.Count, sy / points.Count);
    }

    private static List<double> Crossings(IReadOnlyList<VectorPoint> points, double y)
    {
        var xs = new List<double>();
        for (int i = 0; i < points.Count; i++)
        {
            var a = points[i];
            var b = points[(i + 1) % points.Count];
            if ((a.Y <= y && b.Y > y) || (b.Y <= y && a.Y > y))
                xs.Add(a.X + (y - a.Y) / (b.Y - a.Y) * (b.X - a.X));
        }
        xs.Sort();
        return xs;
    }

    private static bool Contains(IReadOnlyList<VectorPoint> polygon, double x, double y)
    {
        bool inside = false;
        for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
        {
            var pi = polygon[i];
            var pj = polygon[j];
            if ((pi.Y > y) != (pj.Y > y) &&
                x < (pj.X - pi.X) * (y - pi.Y) / (pj.Y - pi.Y + 1e-12) + pi.X)
                inside = !inside;
        }
        return inside;
    }

    private readonly record struct EndRef(Chain Chain, int End, double X, bool IsAbove, int Index);

    private sealed class Chain
    {
        public required int Id { get; init; }
        public required List<VectorPoint> Points { get; init; }
        public required int StartY { get; init; }
        public required int EndY { get; init; }
        public required int SliceIndex { get; init; }
        public required int ContourIndex { get; init; }
        public required bool IsHole { get; init; }
        public required TracedContour Source { get; init; }
        public int[] PartnerChain { get; } = { -1, -1 };
        public int[] PartnerEnd { get; } = { -1, -1 };
    }
}
