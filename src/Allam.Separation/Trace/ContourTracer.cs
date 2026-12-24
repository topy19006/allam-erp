using Allam.Separation.Core;

namespace Allam.Separation.Trace;

/// <summary>مسار خام طالع من التتبع، بإحداثيات البكسل (نقط شبكة حدود البكسل).</summary>
public sealed record TracedContour(IReadOnlyList<VectorPoint> Points, bool IsHole, double AreaPx2);

/// <summary>
/// تتبع المحيطات على حدود البكسل نفسها (crack following): بنمشي على خطوط الشبكة بين
/// البكسل الملون والفاضي، فالحد بيطلع مقفول ومظبوط من غير تقريب. الشكل الواحد ممكن
/// يطلع منه حد خارجي + فتحات، والفتحات بتتحدد بمناطق الخلفية المقفولة جوّه الشكل.
/// </summary>
public static class ContourTracer
{
    public static List<TracedContour> Trace(Mask mask, double minAreaPx = 4)
    {
        int w = mask.Width, h = mask.Height;
        var (fgLabels, fgCount) = LabelComponents(mask, foreground: true, out _);
        var (bgLabels, bgCount) = LabelComponents(mask, foreground: false, out var bgTouchesBorder);

        // فتحات: كل منطقة خلفية مقفولة (مش لامسة الحدود) بتتعلّق بالشكل اللي بيلفّها
        var holesByParent = new Dictionary<int, List<TracedContour>>();
        for (int b = 1; b <= bgCount; b++)
        {
            if (b < bgTouchesBorder.Length && bgTouchesBorder[b]) continue;
            int bgStart = FirstPixelOfLabel(bgLabels, b);
            if (bgStart < 0) continue;
            int bx = bgStart % w, by = bgStart / w;
            int parent = ParentLabel(fgLabels, w, h, bx, by);
            if (parent <= 0) continue;
            var hole = Walk(bx, by, (x, y) => bgLabels[y * w + x] == b, w, h);
            if (hole is null || hole.Count < 4) continue;
            var holeClean = PathSimplifier.RemoveCollinear(hole);
            double holeArea = PathSimplifier.Area(holeClean);
            if (holeArea < minAreaPx) continue;
            if (!holesByParent.TryGetValue(parent, out var list))
                holesByParent[parent] = list = new List<TracedContour>();
            list.Add(new TracedContour(holeClean, true, holeArea));
        }

        var result = new List<TracedContour>();
        for (int label = 1; label <= fgCount; label++)
        {
            int start = FirstPixelOfLabel(fgLabels, label);
            if (start < 0) continue;
            int sx = start % w, sy = start / w;

            var outer = Walk(sx, sy, (x, y) => fgLabels[y * w + x] == label, w, h);
            if (outer is null || outer.Count < 4) continue;
            var cleaned = PathSimplifier.RemoveCollinear(outer);
            double area = PathSimplifier.Area(cleaned);
            if (area < minAreaPx) continue;
            result.Add(new TracedContour(cleaned, false, area));
            if (holesByParent.TryGetValue(label, out var holes)) result.AddRange(holes);
        }

        return result;
    }

    /// <summary>أول لون أمامي حوالين نقطة (بتتستخدم لربط الفتحة بالشكل اللي بيلفّها).</summary>
    private static int ParentLabel(int[] labels, int w, int h, int x, int y)
    {
        for (int oy = -1; oy <= 1; oy++)
            for (int ox = -1; ox <= 1; ox++)
            {
                int nx = x + ox, ny = y + oy;
                if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                int label = labels[ny * w + nx];
                if (label > 0) return label;
            }
        return 0;
    }

    private static int FirstPixelOfLabel(int[] labels, int label)
    {
        for (int i = 0; i < labels.Length; i++)
            if (labels[i] == label) return i;
        return -1;
    }

    /// <summary>
    /// المشي على حدود البكسل والشكل على اليمين دايمًا. عند كل ركن بنبص على البكسلات الأربعة
    /// حواليه، ونجرب الحرف الجاي بالترتيب: مستقيم، يمين، شمال — وأول حرف الشكل على يمينه
    /// وفاضي على شماله هو اللي بنمشي فيه. بنقف لما نرجع لنفس الركن بنفس الاتجاه.
    /// </summary>
    private static List<VectorPoint>? Walk(int startX, int startY, Func<int, int, bool> inside, int w, int h)
    {
        var points = new List<VectorPoint>();
        int x = startX, y = startY, dx = 1, dy = 0;
        var visited = new HashSet<long>();

        while (true)
        {
            long key = ((long)y * (w + 2) + x) * 4 + DirectionIndex(dx, dy);
            if (!visited.Add(key)) break;

            bool nw = In(inside, x - 1, y - 1, w, h);
            bool ne = In(inside, x, y - 1, w, h);
            bool sw = In(inside, x - 1, y, w, h);
            bool se = In(inside, x, y, w, h);

            bool moved = false;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                int ndx = dx, ndy = dy;
                if (attempt == 1) TurnRight(ref ndx, ref ndy);
                else if (attempt == 2) TurnLeft(ref ndx, ref ndy);
                var (right, left) = Flanking(ndx, ndy, nw, ne, sw, se);
                if (!right || left) continue;
                dx = ndx;
                dy = ndy;
                points.Add(new VectorPoint(x, y));
                x += dx;
                y += dy;
                moved = true;
                break;
            }

            if (!moved)
            {
                // حالة نادرة (تلامس قطري معقّد): نلف يمين ونكمّل عشان ما نعلقش
                TurnRight(ref dx, ref dy);
            }

            if (x == startX && y == startY) break; // قفلنا الدورة
        }

        return points.Count >= 4 ? points : null;
    }

    /// <summary>البكسل اللي على يمين وشمال الحرف في اتجاه معيّن.</summary>
    private static (bool Right, bool Left) Flanking(int dx, int dy, bool nw, bool ne, bool sw, bool se)
        => dx == 1 ? (se, ne)      // شرق: يمين = جنوب شرق، شمال = شمال شرق
            : dx == -1 ? (nw, sw)  // غرب: يمين = شمال غرب، شمال = جنوب غرب
            : dy == 1 ? (sw, se)   // جنوب: يمين = جنوب غرب، شمال = جنوب شرق
            : (ne, nw);            // شمال: يمين = شمال شرق، شمال = شمال غرب

    private static int DirectionIndex(int dx, int dy)
        => dx == 1 ? 0 : dy == 1 ? 1 : dx == -1 ? 2 : 3;

    private static bool In(Func<int, int, bool> inside, int x, int y, int w, int h)
        => x >= 0 && y >= 0 && x < w && y < h && inside(x, y);

    /// <summary>لف 90° يمين في إحداثيات الشاشة (y لتحت): شرق ← جنوب.</summary>
    private static void TurnRight(ref int dx, ref int dy)
    {
        int ndx = -dy, ndy = dx;
        dx = ndx;
        dy = ndy;
    }

    /// <summary>لف 90° شمال: شرق ← شمال.</summary>
    private static void TurnLeft(ref int dx, ref int dy)
    {
        int ndx = dy, ndy = -dx;
        dx = ndx;
        dy = ndy;
    }

    /// <summary>تسمية المكوّنات: الأمامية بجوار 8، والخلفية بجوار 4.</summary>
    public static (int[] Labels, int Count) LabelComponents(Mask mask, bool foreground, out bool[] touchesBorder)
    {
        int w = mask.Width, h = mask.Height;
        var labels = new int[w * h];
        var border = new List<bool> { false };
        int count = 0;
        var stack = new Stack<int>();
        bool eight = foreground;

        for (int start = 0; start < labels.Length; start++)
        {
            if (labels[start] != 0) continue;
            bool isTarget = foreground ? mask.Data[start] != 0 : mask.Data[start] == 0;
            if (!isTarget) continue;

            count++;
            border.Add(false);
            labels[start] = count;
            stack.Push(start);
            while (stack.Count > 0)
            {
                int p = stack.Pop();
                int px = p % w, py = p / w;
                if (px == 0 || py == 0 || px == w - 1 || py == h - 1) border[count] = true;
                for (int oy = -1; oy <= 1; oy++)
                {
                    for (int ox = -1; ox <= 1; ox++)
                    {
                        if (ox == 0 && oy == 0) continue;
                        if (!eight && ox != 0 && oy != 0) continue;
                        int nx = px + ox, ny = py + oy;
                        if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                        int q = ny * w + nx;
                        if (labels[q] != 0) continue;
                        bool target = foreground ? mask.Data[q] != 0 : mask.Data[q] == 0;
                        if (!target) continue;
                        labels[q] = count;
                        stack.Push(q);
                    }
                }
            }
        }

        touchesBorder = border.ToArray();
        return (labels, count);
    }
}
