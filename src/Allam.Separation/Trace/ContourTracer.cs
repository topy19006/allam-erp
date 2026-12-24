using System.Buffers;
using Allam.Separation.Core;

namespace Allam.Separation.Trace;

/// <summary>مسار خام طالع من التتبع، بإحداثيات البكسل (نقط شبكة حدود البكسل).</summary>
public sealed record TracedContour(IReadOnlyList<VectorPoint> Points, bool IsHole, double AreaPx2);

/// <summary>
/// تتبع المحيطات على حدود البكسل نفسها (crack following). مفيش مصفوفة تسميات بحجم الصورة
/// (int لكل بكسل = ٤ بايت/بكسل، وده اللي كان بيفجّر الذاكرة على الصور الكبيرة): بنمشي على
/// المكوّنات واحد واحد بمصفوفة زيارة بايت واحدة من ArrayPool، فاستهلاك الذاكرة ١ بايت/بكسل
/// مهما كبر التصميم.
/// </summary>
public static class ContourTracer
{
    private const byte Unvisited = 0;
    private const byte InComponent = 1;
    private const byte Done = 2;

    public static List<TracedContour> Trace(Mask mask, double minAreaPx = 4)
    {
        int w = mask.Width, h = mask.Height;
        var visited = ArrayPool<byte>.Shared.Rent(w * h);
        var result = new List<TracedContour>();
        try
        {
            Array.Clear(visited, 0, w * h);
            var queue = new ComponentQueue(w * h);
            var outerOf = new List<(TracedContour Contour, int StartX, int StartY)>();

            // ١) الحدود الخارجية لكل مكوّن أمامي، واحد واحد
            for (int start = 0; start < w * h; start++)
            {
                if (visited[start] != Unvisited || mask.Data[start] == 0) continue;
                var (outer, sx, sy) = TraceComponent(mask, visited, queue, start, w, h);
                if (outer is null) continue;
                var cleaned = PathSimplifier.RemoveCollinear(outer);
                double area = PathSimplifier.Area(cleaned);
                if (area < minAreaPx) continue;
                var contour = new TracedContour(cleaned, false, area);
                result.Add(contour);
                outerOf.Add((contour, sx, sy));
            }

            // ٢) الفتحات: مناطق خلفية مقفولة (مش لامسة الحدود)
            Array.Clear(visited, 0, w * h);
            var holes = new List<(TracedContour Contour, int X, int Y)>();
            for (int start = 0; start < w * h; start++)
            {
                if (visited[start] != Unvisited || mask.Data[start] != 0) continue;
                var (outer, sx, sy) = TraceComponent(mask, visited, queue, start, w, h);
                if (outer is null) continue;
                bool touchesBorder = sx == 0 || sy == 0 || sx == w - 1 || sy == h - 1 ||
                                     outer.Any(p => p.X <= 0 || p.Y <= 0 || p.X >= w || p.Y >= h);
                if (touchesBorder) continue;
                var cleaned = PathSimplifier.RemoveCollinear(outer);
                double area = PathSimplifier.Area(cleaned);
                if (area < minAreaPx) continue;
                holes.Add((new TracedContour(cleaned, true, area), sx, sy));
            }

            // ٣) كل فتحة بتتعلّق بالشكل اللي بيلفّها (أول حد خارجي بيحتوي نقطة منها)
            foreach (var (hole, hx, hy) in holes)
            {
                TracedContour? parent = null;
                foreach (var (contour, _, _) in outerOf)
                {
                    if (!Contains(contour.Points, hx + 0.5, hy + 0.5)) continue;
                    if (parent is null || contour.AreaPx2 < parent.AreaPx2) parent = contour;
                }
                if (parent is null) continue;
                int index = result.IndexOf(parent);
                if (index < 0) continue;
                result.Insert(index + 1, hole);
            }

            return result;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(visited);
        }
    }

    /// <summary>BFS لمكوّن واحد ثم تتبع حده الخارجي. البكسلات بتعلّم InComponent قبل المشي.</summary>
    private static (List<VectorPoint>? Points, int StartX, int StartY) TraceComponent(
        Mask mask, byte[] visited, ComponentQueue queue, int start, int w, int h)
    {
        bool foreground = mask.Data[start] != 0;
        queue.Clear();
        queue.Add(start);
        visited[start] = InComponent;

        int startX = start % w, startY = start / w;
        for (int qi = 0; qi < queue.Count; qi++)
        {
            int p = queue[qi];
            int px = p % w, py = p / w;
            if (py < startY || (py == startY && px < startX)) { startX = px; startY = py; }
            for (int oy = -1; oy <= 1; oy++)
                for (int ox = -1; ox <= 1; ox++)
                {
                    if (ox == 0 && oy == 0) continue;
                    int nx = px + ox, ny = py + oy;
                    if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                    int q = ny * w + nx;
                    if (visited[q] != Unvisited) continue;
                    if ((mask.Data[q] != 0) != foreground) continue;
                    visited[q] = InComponent;
                    queue.Add(q);
                }
        }

        // المشي على حدود المكوّن (البكسلات اللي عليه InComponent)
        var points = Walk(startX, startY, (x, y) =>
            x >= 0 && y >= 0 && x < w && y < h && visited[y * w + x] == InComponent, w, h);

        for (int qi = 0; qi < queue.Count; qi++) visited[queue[qi]] = Done;
        return (points, startX, startY);
    }

    /// <summary>هل النقطة جوه المضلع (اختبار شعاع).</summary>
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

            if (!moved) TurnRight(ref dx, ref dy);
            if (x == startX && y == startY) break;
        }

        return points.Count >= 4 ? points : null;
    }

    /// <summary>البكسل اللي على يمين وشمال الحرف في اتجاه معيّن.</summary>
    private static (bool Right, bool Left) Flanking(int dx, int dy, bool nw, bool ne, bool sw, bool se)
        => dx == 1 ? (se, ne)
            : dx == -1 ? (nw, sw)
            : dy == 1 ? (sw, se)
            : (ne, nw);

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

    /// <summary>حذف المكوّنات الأصغر من مساحة معينة من غير مصفوفة تسميات (ذاكرة ١ بايت/بكسل).</summary>
    public static int RemoveSmallComponents(Mask mask, double minAreaPx)
    {
        if (minAreaPx <= 0) return 0;
        int w = mask.Width, h = mask.Height;
        var visited = ArrayPool<byte>.Shared.Rent(w * h);
        int removed = 0;
        var queue = new ComponentQueue(w * h);
        try
        {
            Array.Clear(visited, 0, w * h);
            for (int start = 0; start < w * h; start++)
            {
                if (visited[start] != Unvisited || mask.Data[start] == 0) continue;
                queue.Clear();
                queue.Add(start);
                visited[start] = Done;
                for (int qi = 0; qi < queue.Count; qi++)
                {
                    int p = queue[qi];
                    int px = p % w, py = p / w;
                    for (int oy = -1; oy <= 1; oy++)
                        for (int ox = -1; ox <= 1; ox++)
                        {
                            if (ox == 0 && oy == 0) continue;
                            int nx = px + ox, ny = py + oy;
                            if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                            int q = ny * w + nx;
                            if (visited[q] != Unvisited || mask.Data[q] == 0) continue;
                            visited[q] = Done;
                            queue.Add(q);
                        }
                }
                if (queue.Count >= minAreaPx) continue;
                removed++;
                for (int qi = 0; qi < queue.Count; qi++) mask.Data[queue[qi]] = 0;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(visited);
        }
        return removed;
    }
}

/// <summary>طابور BFS بَفر واحد من ArrayPool<int> — بيكبر عند الحاجة ويرجع البَفر بعد الاستخدام.</summary>
internal sealed class ComponentQueue : IDisposable
{
    private int[] _buffer;
    private int _count;
    private readonly int _initialCapacity;

    public ComponentQueue(int maxPixels)
    {
        _initialCapacity = Math.Min(Math.Max(1024, maxPixels / 64), 1 << 20);
        _buffer = System.Buffers.ArrayPool<int>.Shared.Rent(_initialCapacity);
    }

    public int Count => _count;

    public int this[int index] => _buffer[index];

    public void Clear() => _count = 0;

    public void Add(int value)
    {
        if (_count == _buffer.Length)
        {
            var bigger = System.Buffers.ArrayPool<int>.Shared.Rent(_buffer.Length * 2);
            Array.Copy(_buffer, bigger, _count);
            System.Buffers.ArrayPool<int>.Shared.Return(_buffer);
            _buffer = bigger;
        }
        _buffer[_count++] = value;
    }

    public void Dispose() => System.Buffers.ArrayPool<int>.Shared.Return(_buffer);
}
