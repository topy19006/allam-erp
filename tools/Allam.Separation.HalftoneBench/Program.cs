using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using Allam.Separation.Core;
using Allam.Separation.Halftone;
using Allam.Separation.Import;
using Allam.Separation.Separation;

// مقياس محرك الهافتون: نفس المعيار قبل وبعد أي إصلاح.
// كل سطر مخرج بصيغة:  R|group|key|value|unit|detail
internal static class Bench
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private static void R(string group, string key, double value, string unit, string detail = "")
        => Console.WriteLine($"R|{group}|{key}|{value.ToString("0.####", Inv)}|{unit}|{detail}");

    private static void RT(string group, string key, string value, string detail = "")
        => Console.WriteLine($"R|{group}|{key}|{value}|-|{detail}");

    public static void Main(string[] args)
    {
        var sections = args.Length == 0 ? new[] { "tone", "pipe", "angle", "lpi", "res", "gray", "pattern", "hard", "speed", "design" } : args;
        Console.WriteLine($"BENCH|start|{string.Join(",", sections)}");
        foreach (var s in sections)
        {
            var sw = Stopwatch.StartNew();
            switch (s)
            {
                case "tone": Tone(); break;
                case "pipe": Pipe(); break;
                case "tone-detail": ToneDetail(); break;
                case "diag": Diag(); break;
                case "render": Render(); break;
                case "smallcell": SmallCell(); break;
                case "angle": Angles(); break;
                case "lpi": Lpis(); break;
                case "res": Resolution(); break;
                case "gray": Gray(); break;
                case "pattern": Patterns(); break;
                case "hard": Hard(); break;
                case "speed": Speed(); break;
                case "design": Design(); break;
                default: Console.WriteLine($"BENCH|unknown section {s}"); break;
            }
            Console.WriteLine($"BENCH|section|{s}|{sw.ElapsedMilliseconds}ms");
        }
        Console.WriteLine("BENCH|done");
    }

    // ---------- helpers ----------

    private static Mask Flat(int w, int h, double coverage)
    {
        var m = new Mask(w, h);
        var v = (byte)Math.Clamp(Math.Round(coverage * 255), 0, 255);
        for (var i = 0; i < m.Data.Length; i++) m.Data[i] = v;
        return m;
    }

    private static double InkPercent(Mask m)
    {
        long ink = 0;
        foreach (var b in m.Data) if (b >= 128) ink++;
        return m.Data.Length == 0 ? 0 : ink * 100.0 / m.Data.Length;
    }

    private static double CoveragePercent(Mask m)
    {
        if (m.Data.Length == 0) return 0;
        long sum = 0;
        foreach (var b in m.Data) sum += b;
        return sum * 100.0 / (m.Data.Length * 255.0);
    }

    /// <summary>مرجع الحساب بالإيد: L* للون في ٠..١٠٠ (sRGB ← XYZ ← Lab).</summary>
    private static double RefLstar(Rgb c)
    {
        static double Lin(byte v)
        {
            var s = v / 255.0;
            return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        var y = 0.2126 * Lin(c.R) + 0.7152 * Lin(c.G) + 0.0722 * Lin(c.B);
        return y > 0.008856 ? 116 * Math.Cbrt(y) - 16 : 903.3 * y;
    }

    private static double SrgbEncode(double lin)
        => lin <= 0.0031308 ? 12.92 * lin : 1.055 * Math.Pow(lin, 1 / 2.4) - 0.055;

    // ---------- 1) دقة التدرّج: التغطية اللي داخلة لازم تطلع نفس التغطية على الفيلم ----------

    private static void Tone()
    {
        var coverages = new[] { 1, 2, 5, 10, 20, 30, 40, 50, 60, 70, 80, 90, 95, 99, 100 };
        foreach (var shape in new[] { "round", "oval" })
        foreach (var lpi in new[] { 45, 65 })
        {
            double sum = 0, max = 0;
            var worst = 0.0;
            foreach (var c in coverages)
            {
                var plate = Flat(512, 512, c / 100.0);
                var screen = HalftoneScreen.Screen(plate, 720, lpi, 15, 0, 0, 100, shape);
                var ink = InkPercent(screen);
                var err = Math.Abs(ink - c);
                sum += err;
                if (err > max) { max = err; worst = c; }
            }
            R("TONE", $"mae_{shape}_{lpi}lpi", sum / coverages.Length, "pp", "متوسط خطأ التغطية في نقاط مئوية");
            R("TONE", $"max_{shape}_{lpi}lpi", max, "pp", $"أسوأ تغطية داخلة {worst}%");
        }

        // منحنى النقطة الافتراضي (dot gain ٢٠٪) — هل الناتج = المنحنى المتوقع بالإيد؟
        var gsum = 0.0;
        var gmax = 0.0;
        foreach (var c in coverages)
        {
            var plate = Flat(512, 512, c / 100.0);
            var screen = HalftoneScreen.Screen(plate, 720, 45, 15, 20, 3, 98);
            var ink = InkPercent(screen);
            var v = c / 100.0;
            var expected = Math.Clamp(v + 0.20 * v * (1 - v) * 2, 0, 1);
            if (v <= 0.004) expected = 0;
            expected = Math.Clamp(expected, 0.03, 0.98);
            var err = Math.Abs(ink - expected * 100);
            gsum += err;
            if (err > gmax) gmax = err;
        }
        R("TONE", "curve_mae_gain20", gsum / coverages.Length, "pp", "الفرق بين الفيلم والمنحنى المتوقع");
        R("TONE", "curve_max_gain20", gmax, "pp", "");
    }

    private static void ToneDetail()
    {
        foreach (var shape in new[] { "round", "oval", "square", "diamond", "line" })
        {
            var parts = new List<string>();
            foreach (var c in new[] { 1, 2, 5, 10, 20, 30, 40, 50, 60, 70, 80, 90, 94, 95, 96, 99, 100 })
            {
                var plate = Flat(512, 512, c / 100.0);
                Mask screen;
                try { screen = HalftoneScreen.Screen(plate, 720, 45, 15, 0, 0, 100, shape); }
                catch (Exception ex) { parts.Add($"{c}%→{ex.GetType().Name}"); continue; }
                parts.Add($"{c}%→{InkPercent(screen):0.0}");
            }
            RT("TONEDETAIL", shape, "curve", string.Join("  ", parts));
        }

        foreach (var c in new[] { 1, 2, 5, 10, 20, 30, 40, 50, 60, 70, 80, 90, 95, 99, 100 })
        {
            var plate = Flat(512, 512, c / 100.0);
            var screen = HalftoneScreen.Screen(plate, 720, 45, 15, 20, 3, 98);
            var v = Math.Round(c * 2.55) / 255.0;
            var expected = Math.Clamp(v + 0.20 * v * (1 - v) * 2, 0, 1);
            if (v <= 0.004) expected = 0;
            expected = Math.Clamp(expected, 0.03, 0.98);
            RT("TONEDETAIL", $"gain20_{c}", $"{InkPercent(screen):0.00}", $"متوقع {expected * 100:0.00}");
        }
    }

    /// <summary>تشخيص: البكسل اللي فاضل أبيض في فيلم تغطيته ١٠٠٪ — مين الخلية اللي المفروض تغطيه؟</summary>
    private static void Diag()
    {
        var w = 256;
        var h = 256;
        var full = Flat(w, h, 1);
        var screened = HalftoneScreen.Screen(full, 720, 45, 15);
        var missing = new List<(int X, int Y)>();
        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
            if (screened[x, y] == 0) missing.Add((x, y));
        RT("DIAG", "missing_count", missing.Count.ToString(), "");

        foreach (var angle in new[] { 0.0, 1, 5, 15 })
        {
            var plate40 = Flat(512, 512, 0.4);
            var scr = HalftoneScreen.Screen(plate40, 720, 45, angle, 0, 0, 100);
            var total = 0L;
            var border = 0L;
            for (var y = 0; y < 512; y++)
            for (var x = 0; x < 512; x++)
            {
                if (scr[x, y] < 128) continue;
                total++;
                if (x < 16 || x > 495 || y < 16 || y > 495) border++;
            }
            RT("DIAG", $"a{angle}", $"{total * 100.0 / (512.0 * 512.0):0.00}", $"حافة {border * 100.0 / total:0.0}٪ من الحبر");
        }
        var cellPx = 720.0 / 45;
        var half = cellPx * 0.5;
        var rad = 15 * Math.PI / 180;
        var cos = Math.Cos(rad);
        var sin = Math.Sin(rad);
        foreach (var (x, y) in missing.Take(4))
        {
            var dx = x + 0.5 - w / 2.0;
            var dy = y + 0.5 - h / 2.0;
            var gx = (dx * cos + dy * sin) / cellPx;
            var gy = (-dx * sin + dy * cos) / cellPx;
            var cx = (int)Math.Round(gx);
            var cy = (int)Math.Round(gy);
            var px = w / 2.0 + cx * cellPx * cos - cy * cellPx * sin;
            var py = h / 2.0 + cx * cellPx * sin + cy * cellPx * cos;
            var u = (x + 0.5 - px) * cos + (y + 0.5 - py) * sin;
            var v = -(x + 0.5 - px) * sin + (y + 0.5 - py) * cos;
            RT("DIAG", $"px_{x}_{y}", $"cell=({cx},{cy}) u={u:0.000} v={v:0.000} half={half:0.000} center=({px:0.0},{py:0.0})",
                $"gx={gx:0.000} gy={gy:0.000}");
        }
    }

    private static void SmallCell()
    {
        var cases = new (double Dpi, int Lpi)[] { (300, 100), (300, 65), (150, 65), (150, 45), (96, 65), (72, 65), (720, 65) };
        foreach (var (dpi, lpi) in cases)
        {
            double newSum = 0, newMax = 0, oldSum = 0, oldMax = 0;
            var n = 0;
            foreach (var c in new[] { 10, 25, 40, 50, 60, 75, 90 })
            {
                var plate = Flat(512, 512, c / 100.0);
                var screen = HalftoneScreen.Screen(plate, dpi, lpi, 15, 0, 0, 100);
                var legacy = LegacyHalftoneScreen.Screen(plate, dpi, lpi, 15, 0, 0, 100);
                var e1 = Math.Abs(InkPercent(screen) - c);
                var e2 = Math.Abs(InkPercent(legacy) - c);
                newSum += e1;
                oldSum += e2;
                if (e1 > newMax) newMax = e1;
                if (e2 > oldMax) oldMax = e2;
                n++;
            }
            var cell = Math.Max(1.5, dpi / (double)lpi);
            R("SMALL", $"{dpi}dpi_{lpi}lpi", newSum / n, "pp",
                $"خلية {cell:0.00}px — جديد مكس {newMax:0.00} / قديم متوسط {oldSum / n:0.00} ومكس {oldMax:0.00}");
        }
    }

    private static void Render()
    {
        var dir = "/tmp/films";
        Directory.CreateDirectory(dir);
        void Write(string name, Mask mask)
        {
            var rows = new List<byte[]>(mask.Height);
            for (var y = 0; y < mask.Height; y++)
            {
                var row = new byte[mask.Width];
                for (var x = 0; x < mask.Width; x++) row[x] = mask[x, y] == 0 ? (byte)255 : (byte)0;
                rows.Add(row);
            }
            Allam.Separation.Output.PngGrayWriter.Write(Path.Combine(dir, name), mask.Width, mask.Height, 720, rows);
        }

        Write("patch40-45deg.png", HalftoneScreen.Screen(Flat(320, 320, 0.4), 720, 45, 45, 0, 0, 100));
        Write("patch40-0deg.png", HalftoneScreen.Screen(Flat(320, 320, 0.4), 720, 45, 0, 0, 0, 100));
        Write("patch25-oval.png", HalftoneScreen.Screen(Flat(320, 320, 0.25), 720, 45, 15, 0, 0, 100, "oval"));
        var grad = new Mask(256, 256);
        for (var y = 0; y < 256; y++)
        for (var x = 0; x < 256; x++) grad[x, y] = (byte)x;
        Write("gradient.png", HalftoneScreen.Screen(grad, 720, 45, 15, 20, 3, 98));
        RT("RENDER", "dir", dir, "الملفات جاهزة");
    }

    // ---------- 2) نفس القياس بعد PreserveThinLines (اللي بيحصل في الـpipeline) ----------

    private static void Pipe()
    {
        var coverages = new[] { 1, 2, 5, 10, 20, 30, 40, 45, 50, 52, 55, 60, 70, 80, 90, 95, 99, 100 };
        double sum = 0, max = 0;
        var worst = 0.0;
        var emptied = 0;
        var flooded = 0;
        foreach (var c in coverages)
        {
            var plate = Flat(512, 512, c / 100.0);
            var screen = HalftoneScreen.Screen(plate, 720, 45, 15, 0, 0, 100);
            var before = InkPercent(screen);
            HalftoneScreen.PreserveThinLines(plate, screen, 720.0 / 45);
            var after = InkPercent(screen);
            var err = Math.Abs(after - c);
            sum += err;
            if (err > max) { max = err; worst = c; }
            if (before > 5 && after < 0.5) emptied++;
            if (before < 99 && after > 99.5) flooded++;
            if (c is 40 or 50 or 60) R("PIPE", $"flat{c}", after, "%", $"قبل {before:0.00}٪");
        }
        R("PIPE", "mae", sum / coverages.Length, "pp", "خطأ التغطية بعد PreserveThinLines");
        R("PIPE", "max", max, "pp", $"أسوأ تغطية {worst}%");
        R("PIPE", "emptied_tones", emptied, "count", "تدرّجات اتشالت بالكامل");
        R("PIPE", "flooded_tones", flooded, "count", "تدرّجات اتحوّلت لسادة");
    }

    // ---------- 3) الزوايا: زاوية شبكة النقط المقاسة من مراكز النقط ----------

    private static void Angles()
    {
        double maxErr = 0;
        var worst = 0.0;
        foreach (var angle in new[] { 0.0, 7.5, 15, 22.5, 30, 37.5, 45, 52.5, 60, 67.5, 75, 82.5 })
        {
            var plate = Flat(1024, 1024, 0.3);
            var screen = HalftoneScreen.Screen(plate, 720, 45, angle, 0, 0, 100);
            var (measured, pitch, dots) = Lattice(screen);
            var err = CircularDiffMod90(measured, angle);
            if (err > maxErr) { maxErr = err; worst = angle; }
            R("ANGLE", $"a{angle:0.#}", measured, "deg", $"طلب {angle:0.#} — خطأ {err:0.00}° — نقط {dots} — خطوة {pitch:0.00}px");
        }
        R("ANGLE", "max_error", maxErr, "deg", $"أسوأ زاوية مطلوبة {worst:0.#}");

        // الحافة: نص الصورة حبر ونصها فاضي — الفيلم لازم يطلع ٥٠٪ بالظبط والحافة في نصها
        foreach (var angle in new[] { 0.0, 15, 45, 75 })
        {
            var edge = new Mask(1024, 1024);
            for (var y = 0; y < 1024; y++)
            for (var x = 0; x < 512; x++) edge[x, y] = 255;
            var screen = HalftoneScreen.Screen(edge, 720, 45, angle, 0, 0, 100);
            double sum = 0;
            for (var y = 0; y < 1024; y++)
            for (var x = 0; x < 1024; x++)
                if (screen[x, y] >= 128) sum++;
            var ink = sum * 100.0 / (1024.0 * 1024.0);
            var edgeSum = 0.0;
            var rows = 0;
            for (var y = 0; y < 1024; y++)
            {
                var last = -1;
                for (var x = 0; x < 1024; x++) if (screen[x, y] >= 128) last = x;
                if (last >= 0) { edgeSum += last; rows++; }
            }
            var errPx = rows == 0 ? 0 : edgeSum / rows - 511.0;
            R("ANGLE", $"edge{angle:0}", ink, "%", $"المفروض 50 — حافة مزاحة {errPx:+0.00;-0.00}px ({errPx / 720 * 25.4:+0.000;-0.000}مم)");
        }
    }

    private static void Lpis()
    {
        var cases = new (double Dpi, int Lpi)[]
        {
            (720, 25), (720, 35), (720, 45), (720, 55), (720, 65), (720, 100), (720, 20),
            (600, 45), (600, 65), (300, 25), (300, 45), (300, 65), (300, 100),
            (150, 65), (96, 65), (72, 65), (1200, 45), (1200, 65),
        };
        double maxErr = 0;
        var worst = "";
        foreach (var (dpi, lpi) in cases)
        {
            var plate = Flat(1024, 1024, 0.3);
            var screen = HalftoneScreen.Screen(plate, dpi, lpi, 15, 0, 0, 100);
            var (_, pitch, dots) = Lattice(screen);
            var delivered = HalftoneScreen.EffectiveLpi(dpi, lpi);
            var measured = pitch <= 0 || dots < 9 ? 0 : dpi / pitch;
            var err = measured <= 0 ? -1 : Math.Abs(measured - delivered);
            if (err > maxErr) { maxErr = err; worst = $"dpi={dpi} lpi={lpi}"; }
            R("LPI", $"{dpi}dpi_{lpi}lpi", measured, "lpi",
                $"خطوة {pitch:0.000}px ({dots} نقطة) — الفيلم على {delivered:0.0} lpi والمطلوب {lpi} — فرق القياس {measured - delivered:+0.00;-0.00}");
        }
        R("LPI", "max_error", maxErr, "lpi", $"أسوأ حالة {worst}");
    }

    private static double CircularDiffMod90(double a, double b)
    {
        var d = Math.Abs(((a - b) % 90 + 90) % 90);
        return Math.Min(d, 90 - d);
    }

    /// <summary>مراكز النقط ← اتجاه الشبكة بمتوسط ٤×الزاوية (الشبكة ليها تماثل ٩٠°).</summary>
    private static (double Angle, double Pitch, int Dots) Lattice(Mask screen)
    {
        var w = screen.Width;
        var h = screen.Height;
        var seen = new bool[screen.Data.Length];
        var centroids = new List<(double X, double Y)>();
        var stack = new Stack<int>();
        for (var i = 0; i < screen.Data.Length; i++)
        {
            if (seen[i] || screen.Data[i] < 128) continue;
            double sx = 0, sy = 0;
            var n = 0;
            stack.Push(i);
            seen[i] = true;
            while (stack.Count > 0)
            {
                var p = stack.Pop();
                var px = p % w;
                var py = p / w;
                sx += px;
                sy += py;
                n++;
                if (px > 0 && !seen[p - 1] && screen.Data[p - 1] >= 128) { seen[p - 1] = true; stack.Push(p - 1); }
                if (px < w - 1 && !seen[p + 1] && screen.Data[p + 1] >= 128) { seen[p + 1] = true; stack.Push(p + 1); }
                if (py > 0 && !seen[p - w] && screen.Data[p - w] >= 128) { seen[p - w] = true; stack.Push(p - w); }
                if (py < h - 1 && !seen[p + w] && screen.Data[p + w] >= 128) { seen[p + w] = true; stack.Push(p + w); }
            }
            if (n >= 6) centroids.Add((sx / n, sy / n));
        }

        if (centroids.Count < 9) return (0, 0, centroids.Count);

        var cx = w / 2.0;
        var cy = h / 2.0;
        var central = centroids.Where(c => Math.Abs(c.X - cx) < w * 0.3 && Math.Abs(c.Y - cy) < h * 0.3).ToList();
        if (central.Count < 9) central = centroids;

        var pitches = new List<double>();
        for (var ci = 0; ci < central.Count; ci++)
        {
            var best = double.MaxValue;
            for (var oi = 0; oi < central.Count; oi++)
            {
                if (oi == ci) continue;
                var dx = central[oi].X - central[ci].X;
                var dy = central[oi].Y - central[ci].Y;
                var d2 = dx * dx + dy * dy;
                if (d2 < best && d2 > 0.01) best = d2;
            }
            if (best < double.MaxValue) pitches.Add(Math.Sqrt(best));
        }
        if (pitches.Count == 0) return (0, 0, central.Count);
        pitches.Sort();
        var pitch = pitches[pitches.Count / 2];

        double re = 0, im = 0;
        for (var ci = 0; ci < central.Count; ci++)
        for (var oi = ci + 1; oi < central.Count; oi++)
        {
            var dx = central[oi].X - central[ci].X;
            var dy = central[oi].Y - central[ci].Y;
            var d = Math.Sqrt(dx * dx + dy * dy);
            if (d < pitch * 0.85 || d > pitch * 1.15) continue;
            var a = Math.Atan2(dy, dx) * 4;
            re += Math.Cos(a);
            im += Math.Sin(a);
        }
        var angle = Math.Atan2(im, re) * 180 / Math.PI / 4;
        angle = ((angle % 90) + 90) % 90;
        return (angle, pitch, central.Count);
    }

    /// <summary>الخطوة من التماثل الذاتي في اتجاه معين — بتشتغل حتى لو النقط متلاصقة.</summary>
    private static double PitchAuto(Mask m, double angleDeg, double minPitch = 1.5, double maxPitch = 40)
    {
        var rad = angleDeg * Math.PI / 180;
        var ux = Math.Cos(rad);
        var uy = Math.Sin(rad);
        var w = m.Width;
        var h = m.Height;
        var maxD = (int)Math.Ceiling(maxPitch);
        var margin = maxD + 2;
        if (w <= 2 * margin || h <= 2 * margin) return 0;
        var step = Math.Max(1, Math.Min(w, h) / 300);
        var corr = new double[maxD + 2];
        var cnt = new long[maxD + 2];
        for (var y = margin; y < h - margin; y += step)
        for (var x = margin; x < w - margin; x += step)
        {
            var a = m[x, y] >= 128;
            for (var d = 1; d <= maxD; d++)
            {
                var xx = (int)Math.Round(x + ux * d);
                var yy = (int)Math.Round(y + uy * d);
                if (a == (m[xx, yy] >= 128)) corr[d]++;
                cnt[d]++;
            }
        }
        for (var d = 0; d <= maxD; d++) if (cnt[d] > 0) corr[d] /= cnt[d];
        var from = Math.Max(2, (int)Math.Floor(minPitch));
        for (var d = from; d < maxD; d++)
            if (corr[d] >= corr[d - 1] && corr[d] >= corr[d + 1] && corr[d] > 0.55)
                return d;
        return 0;
    }

    // ---------- 4) دقة الفيلم: المقاس، وإعادة التحجيم، والـDPI المقروء من الملف ----------

    private static void Resolution()
    {
        // ٢٨٠ مم على ٧٢٠ DPI = 7937.007 بكسل
        var (pw, ph) = new Mask(1000, 1000).PrintPixels(280, 720);
        R("RES", "printpixels_280mm_720", pw, "px", $"المتوقع 7937 — الارتفاع {ph} (المتوقع 7937)");

        // خط رفيع ١ بكسل في ١٠٠٠ ← ٣٣٣: التحجيم الحالي بياخد كل تالت بكسل
        var line = new Mask(1000, 1000);
        for (var y = 0; y < 1000; y++) line[500, y] = 255;
        var shrunk = line.Resize(333, 333);
        var lineCols = 0;
        for (var x = 0; x < 333; x++) if (shrunk[x, 100] > 0) lineCols++;
        RT("RES", "thin_line_1000to333", lineCols > 0 ? "survived" : "LOST",
            $"أعمدة الخط بعد التصغير: {lineCols} (المفروض يفضل موجود)");

        var line3 = new Mask(1000, 1000);
        for (var y = 0; y < 1000; y++)
            for (var x = 500; x < 503; x++) line3[x, y] = 255;
        var shrunk3 = line3.Resize(333, 333);
        var cols3 = 0;
        for (var x = 0; x < 333; x++) if (shrunk3[x, 100] > 0) cols3++;
        R("RES", "line3_1000to333_cols", cols3, "cols", "المتوقع 1 (٣ بكسل ÷ ٣)");

        // متوسط التغطية: تدرّج ٠..٢٥٥ مصغّر ٩٠٠ ← ٣٠٠
        var grad = new Mask(900, 900);
        for (var y = 0; y < 900; y++)
            for (var x = 0; x < 900; x++) grad[x, y] = (byte)(x * 255 / 899);
        var gradSmall = grad.Resize(300, 300);
        double errSum = 0;
        for (var x = 0; x < 300; x++)
        {
            var expect = (x * 3 + 1) * 255.0 / 899;
            errSum += Math.Abs(gradSmall[x, 150] - expect);
        }
        R("RES", "gradient_resize_mae", errSum / 300, "levels", "متوسط خطأ التدرّج بعد التصغير ٣×");

        // DPI المقروء من ملف PNG مكتوب عليه ٧٢٠
        var png = Path.Combine(Path.GetTempPath(), "bench-720dpi.png");
        WritePngWithDpi(png, 64, 64, 720);
        try
        {
            var loaded = RasterImporter.Load(png);
            R("RES", "png_phys_read_dpi", loaded.Dpi, "dpi", "الملف مكتوب عليه 720 — المفروض يتقرأ 720");
        }
        catch (Exception ex)
        {
            RT("RES", "png_phys_read_dpi", "EXCEPTION", ex.GetType().Name);
        }

        // إعادة تحجيم صورة كاملة: هل الألفا بتفضل؟
        var src = new PixelBuffer(10, 10, 300);
        for (var y = 0; y < 10; y++)
            for (var x = 0; x < 10; x++)
            {
                src.SetRgb(x, y, new Rgb(10, 20, 30));
                src.Data[src.Offset(x, y) + 3] = 0; // شفاف
            }
        var scaled = RasterImporter.Rescale(src, 600);
        var alpha0 = 0;
        foreach (var i in Enumerable.Range(0, scaled.Width * scaled.Height))
            if (scaled.Data[i * 4 + 3] == 0) alpha0++;
        R("RES", "rescale_alpha_kept", alpha0 * 100.0 / (scaled.Width * scaled.Height), "%",
            "نسبة البكسل الشفاف بعد التكبير (المفروض 100٪)");
    }

    private static void WritePngWithDpi(string path, int w, int h, int dpi)
    {
        var raw = new byte[h * (w + 1)];
        var idx = 0;
        for (var y = 0; y < h; y++)
        {
            raw[idx++] = 0;
            for (var x = 0; x < w; x++) raw[idx++] = 128;
        }
        var compressed = new MemoryStream();
        using (var z = new ZLibStream(compressed, CompressionLevel.Optimal, true)) z.Write(raw, 0, raw.Length);

        using var fs = File.Create(path);
        fs.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
        var ihdr = new byte[13];
        WriteBE(ihdr, 0, w);
        WriteBE(ihdr, 4, h);
        ihdr[8] = 8;   // bit depth
        ihdr[9] = 0;   // grayscale
        WriteChunk(fs, "IHDR", ihdr);
        var ppm = (int)Math.Round(dpi / 0.0254);
        var phys = new byte[9];
        WriteBE(phys, 0, ppm);
        WriteBE(phys, 4, ppm);
        phys[8] = 1;   // meter
        WriteChunk(fs, "pHYs", phys);
        WriteChunk(fs, "IDAT", compressed.ToArray());
        WriteChunk(fs, "IEND", Array.Empty<byte>());
    }

    private static void WriteBE(byte[] b, int off, int v)
    {
        b[off] = (byte)(v >> 24);
        b[off + 1] = (byte)(v >> 16);
        b[off + 2] = (byte)(v >> 8);
        b[off + 3] = (byte)v;
    }

    private static void WriteChunk(Stream s, string type, byte[] data)
    {
        var len = new byte[4];
        WriteBE(len, 0, data.Length);
        s.Write(len);
        var t = Encoding.ASCII.GetBytes(type);
        s.Write(t);
        s.Write(data);
        var crc = Crc32(t, data);
        var c = new byte[4];
        WriteBE(c, 0, unchecked((int)crc));
        s.Write(c);
    }

    private static uint Crc32(byte[] a, byte[] b)
    {
        uint crc = 0xFFFFFFFF;
        foreach (var x in a) crc = Update(crc, x);
        foreach (var x in b) crc = Update(crc, x);
        return crc ^ 0xFFFFFFFF;

        static uint Update(uint c, byte v)
        {
            c ^= v;
            for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            return c;
        }
    }

    // ---------- 5) التحويل لرمادي ----------

    private static void Gray()
    {
        var colors = new (string Name, Rgb C)[]
        {
            ("red", new Rgb(255, 0, 0)), ("green", new Rgb(0, 255, 0)), ("blue", new Rgb(0, 0, 255)),
            ("navy", new Rgb(0, 0, 128)), ("yellow", new Rgb(255, 255, 0)), ("cyan", new Rgb(0, 255, 255)),
            ("magenta", new Rgb(255, 0, 255)), ("gray50", new Rgb(128, 128, 128)),
            ("orange", new Rgb(255, 128, 0)), ("steel", new Rgb(30, 80, 160)),
            ("near_black", new Rgb(20, 20, 20)), ("near_white", new Rgb(240, 240, 240)),
            ("olive", new Rgb(110, 120, 30)), ("brown", new Rgb(110, 70, 40)),
        };
        double sum = 0, max = 0;
        var worst = "";
        foreach (var (name, c) in colors)
        {
            var oldEngine = c.Luminance * 255;
            var engine = c.Gray * 255;
            var refL = RefLstar(c) / 100 * 255;
            var diff = engine - refL;
            sum += Math.Abs(diff);
            if (Math.Abs(diff) > max) { max = Math.Abs(diff); worst = name; }
            R("GRAY", name, engine, "level",
                $"المرجع L* = {refL:0.0} — الفرق {diff:+0.0;-0.0} (القديم {oldEngine:0.0}، فرقه {oldEngine - refL:+0.0;-0.0})");
        }
        R("GRAY", "mae_levels", sum / colors.Length, "levels", "متوسط الفرق عن مرجع L*");
        R("GRAY", "max_levels", max, "levels", $"أسوأ لون {worst}");

        // نفس الفرق لكن على تغطية الحبر في المونوتون (1 - الرمادي)
        var navy = new Rgb(0, 0, 128);
        R("GRAY", "navy_ink_engine", (1 - navy.Gray) * 100, "%", $"حبر المونوتون لكحلي (قبل: {(1 - navy.Luminance) * 100:0.0}٪)");
        R("GRAY", "navy_ink_ref", (1 - RefLstar(navy) / 100) * 100, "%", "المرجع بالإيد");
        var red = new Rgb(255, 0, 0);
        R("GRAY", "red_ink_engine", (1 - red.Gray) * 100, "%", $"قبل: {(1 - red.Luminance) * 100:0.0}٪");
        R("GRAY", "red_ink_ref", (1 - RefLstar(red) / 100) * 100, "%", "");
    }

    // ---------- 6) الأنماط ----------

    private static void Patterns()
    {
        foreach (var shape in new[] { "round", "oval", "square", "diamond", "line", "hexagon" })
        foreach (var c in new[] { 25, 50 })
        {
            var plate = Flat(512, 512, c / 100.0);
            try
            {
                var screen = HalftoneScreen.Screen(plate, 720, 45, 15, 0, 0, 100, shape);
                var ink = InkPercent(screen);
                R("PATTERN", $"{shape}_{c}", ink, "%", $"المطلوب {c} — خطأ {ink - c:+0.00;-0.00}");
                if (c == 25) R("PATTERN", $"{shape}_25_aspect", DotAspect(screen), "ratio", "الطول/العرض للنقطة (الدايرة = 1)");
            }
            catch (Exception ex)
            {
                RT("PATTERN", $"{shape}_{c}", "EXCEPTION", ex.GetType().Name + ": " + ex.Message);
            }
        }
    }

    private static double DotAspect(Mask screen)
    {
        // أول نقطة مركزية: صندوقها المحيط
        var w = screen.Width;
        var h = screen.Height;
        var cx = w / 2;
        var cy = h / 2;
        var start = -1;
        for (var r = 0; r < 60 && start < 0; r++)
            for (var dy = -r; dy <= r && start < 0; dy++)
                for (var dx = -r; dx <= r; dx++)
                    if (screen[cx + dx, cy + dy] >= 128) { start = (cy + dy) * w + cx + dx; break; }
        if (start < 0) return 0;
        var seen = new bool[screen.Data.Length];
        var stack = new Stack<int>();
        stack.Push(start);
        seen[start] = true;
        int minX = int.MaxValue, maxX = int.MinValue, minY = int.MaxValue, maxY = int.MinValue;
        while (stack.Count > 0)
        {
            var p = stack.Pop();
            var px = p % w;
            var py = p / w;
            if (px < minX) minX = px;
            if (px > maxX) maxX = px;
            if (py < minY) minY = py;
            if (py > maxY) maxY = py;
            if (px > 0 && !seen[p - 1] && screen.Data[p - 1] >= 128) { seen[p - 1] = true; stack.Push(p - 1); }
            if (px < w - 1 && !seen[p + 1] && screen.Data[p + 1] >= 128) { seen[p + 1] = true; stack.Push(p + 1); }
            if (py > 0 && !seen[p - w] && screen.Data[p - w] >= 128) { seen[p - w] = true; stack.Push(p - w); }
            if (py < h - 1 && !seen[p + w] && screen.Data[p + w] >= 128) { seen[p + w] = true; stack.Push(p + w); }
        }
        var bw = maxX - minX + 1;
        var bh = maxY - minY + 1;
        return bh == 0 ? 0 : Math.Round(Math.Max(bw, bh) / (double)Math.Min(bw, bh), 3);
    }

    // ---------- 7) الحالات الصعبة ----------

    private static void Hard()
    {
        var cases = new List<(string Name, Func<Mask?> Run, bool InputHasInk)>
        {
            ("zero_coverage", () => HalftoneScreen.Screen(Flat(256, 256, 0), 720, 45, 15), false),
            ("full_coverage", () => HalftoneScreen.Screen(Flat(256, 256, 1), 720, 45, 15), true),
            ("plate_1x1", () => HalftoneScreen.Screen(Flat(1, 1, 0.5), 720, 45, 15), true),
            ("full_a0", () => HalftoneScreen.Screen(Flat(256, 256, 1), 720, 45, 0), true),
            ("full_missing", () =>
            {
                var full = Flat(256, 256, 1);
                var screened = HalftoneScreen.Screen(full, 720, 45, 15);
                var missing = new List<string>();
                for (var y = 0; y < 256 && missing.Count < 6; y++)
                for (var x = 0; x < 256 && missing.Count < 6; x++)
                    if (screened[x, y] == 0) missing.Add($"{x},{y}");
                RT("HARD", "full_missing_at", "15deg", string.Join(" ", missing));
                return screened;
            }, true),
            ("full_a15", () => HalftoneScreen.Screen(Flat(256, 256, 1), 720, 45, 15), true),
            ("full_a45", () => HalftoneScreen.Screen(Flat(256, 256, 1), 720, 45, 45), true),
            ("plate_0x0", () => HalftoneScreen.Screen(Flat(0, 0, 0.5), 720, 45, 15), false),
            ("angle_nan", () => HalftoneScreen.Screen(Flat(256, 256, 0.5), 720, 45, double.NaN), true),
            ("angle_neg15", () => HalftoneScreen.Screen(Flat(256, 256, 0.5), 720, 45, -15), true),
            ("angle_450", () => HalftoneScreen.Screen(Flat(256, 256, 0.5), 720, 45, 450), true),
            ("dpi_0", () => HalftoneScreen.Screen(Flat(256, 256, 0.5), 0, 45, 15), true),
            ("dpi_neg", () => HalftoneScreen.Screen(Flat(256, 256, 0.5), -720, 45, 15), true),
            ("lpi_0", () => HalftoneScreen.Screen(Flat(256, 256, 0.5), 720, 0, 15), true),
            ("lpi_neg", () => HalftoneScreen.Screen(Flat(256, 256, 0.5), 720, -45, 15), true),
            ("lpi_100000", () => HalftoneScreen.Screen(Flat(256, 256, 0.5), 720, 100000, 15), true),
            ("dpi_100000_lpi25", () => HalftoneScreen.Screen(Flat(256, 256, 0.5), 100000, 25, 15), true),
            ("gain_nan", () => HalftoneScreen.Screen(Flat(256, 256, 0.5), 720, 45, 15, double.NaN), true),
            ("gain_neg", () => HalftoneScreen.Screen(Flat(256, 256, 0.5), 720, 45, 15, -10), true),
            ("gain_500", () => HalftoneScreen.Screen(Flat(256, 256, 0.5), 720, 45, 15, 500), true),
            ("min_gt_max", () => HalftoneScreen.Screen(Flat(256, 256, 0.5), 720, 45, 15, 0, 90, 10), true),
            ("shape_unknown", () => HalftoneScreen.Screen(Flat(256, 256, 0.5), 720, 45, 15, 0, 0, 100, "hexagon"), true),
            ("shape_empty", () => HalftoneScreen.Screen(Flat(256, 256, 0.5), 720, 45, 15, 0, 0, 100, ""), true),
            ("shape_null", () => HalftoneScreen.Screen(Flat(256, 256, 0.5), 720, 45, 15, 0, 0, 100, null!), true),
            ("oval_ratio_0", () => HalftoneScreen.Screen(Flat(256, 256, 0.5), 720, 45, 15, 0, 0, 100, "oval", 0), true),
            ("oval_ratio_nan", () => HalftoneScreen.Screen(Flat(256, 256, 0.5), 720, 45, 15, 0, 0, 100, "oval", double.NaN), true),
            ("single_dark_pixel", () =>
            {
                var p = Flat(256, 256, 0);
                p[128, 128] = 255;
                return HalftoneScreen.Screen(p, 720, 45, 15);
            }, true),
            ("single_dark_pixel_defaults", () =>
            {
                var p = Flat(256, 256, 0);
                p[128, 128] = 255;
                return HalftoneScreen.Screen(p, 720, 45, 15, 20, 3, 98);
            }, true),
        };

        foreach (var (name, run, inputHasInk) in cases)
        {
            try
            {
                var sw = Stopwatch.StartNew();
                var result = run();
                sw.Stop();
                var ink = result is null ? -1 : InkPercent(result);
                var verdict = "OK";
                if (inputHasInk && ink <= 0) verdict = "EMPTY_OUTPUT";
                RT("HARD", name, verdict, $"حبر {ink:0.00}٪ — {sw.ElapsedMilliseconds}ms");
            }
            catch (Exception ex)
            {
                RT("HARD", name, "EXCEPTION", ex.GetType().Name + ": " + ex.Message);
            }
        }

        // أرقام كبيرة: مصفوفة ٤٠٠٠×٤٠٠٠ على ٧٢٠/٦٥
        try
        {
            var big = Flat(4000, 4000, 0.5);
            var sw = Stopwatch.StartNew();
            var s = HalftoneScreen.Screen(big, 720, 65, 15);
            sw.Stop();
            RT("HARD", "big_4000x4000", "OK", $"{sw.ElapsedMilliseconds}ms — حبر {InkPercent(s):0.00}٪");
        }
        catch (Exception ex)
        {
            RT("HARD", "big_4000x4000", "EXCEPTION", ex.GetType().Name + ": " + ex.Message);
        }
    }

    // ---------- 8) السرعة ----------

    private static void Speed()
    {
        var cal = Stopwatch.StartNew();
        double acc = 0;
        for (var i = 0; i < 20_000_000; i++) acc += i % 7;
        cal.Stop();
        R("SPEED", "calibration_20M", cal.ElapsedMilliseconds, "ms", $"acc={acc:0}");

        foreach (var size in new[] { 1000, 2000, 4000 })
        {
            var plate = Flat(size, size, 0.4);
            var sw = Stopwatch.StartNew();
            var screen = HalftoneScreen.Screen(plate, 720, 45, 15);
            sw.Stop();
            var newMs = sw.ElapsedMilliseconds;
            sw.Restart();
            var legacy = LegacyHalftoneScreen.Screen(plate, 720, 45, 15);
            sw.Stop();
            R("SPEED", $"screen_{size}", newMs, "ms", $"{size * size / 1e6:0.0}M بكسل — القديم {sw.ElapsedMilliseconds}ms");
            R("SPEED", $"screen_{size}_same_output", Math.Abs(InkPercent(screen) - InkPercent(legacy)), "pp",
                $"جديد {InkPercent(screen):0.00}٪ — قديم {InkPercent(legacy):0.00}٪");
            sw.Restart();
            HalftoneScreen.PreserveThinLines(plate, screen, 720.0 / 45);
            sw.Stop();
            var newThin = sw.ElapsedMilliseconds;
            sw.Restart();
            LegacyHalftoneScreen.PreserveThinLines(plate, legacy, 720.0 / 45);
            sw.Stop();
            R("SPEED", $"thinlines_{size}", newThin, "ms", $"القديم {sw.ElapsedMilliseconds}ms");
        }

        // مقاس حقيقي: A4 عرض ٢١٠ مم على ٧٢٠ DPI
        try
        {
            var (w, h) = new Mask(1000, 1414).PrintPixels(210, 720);
            var plate = Flat(w, h, 0.4);
            var sw = Stopwatch.StartNew();
            var screen = HalftoneScreen.Screen(plate, 720, 45, 15);
            sw.Stop();
            var newMs = sw.ElapsedMilliseconds;
            sw.Restart();
            var legacy = LegacyHalftoneScreen.Screen(plate, 720, 45, 15);
            sw.Stop();
            R("SPEED", "screen_a4_720", newMs, "ms", $"{w}×{h} — القديم {sw.ElapsedMilliseconds}ms");
            sw.Restart();
            HalftoneScreen.PreserveThinLines(plate, screen, 720.0 / 45);
            sw.Stop();
            var newThin = sw.ElapsedMilliseconds;
            sw.Restart();
            LegacyHalftoneScreen.PreserveThinLines(plate, legacy, 720.0 / 45);
            sw.Stop();
            R("SPEED", "thinlines_a4_720", newThin, "ms", $"القديم {sw.ElapsedMilliseconds}ms");
            GC.Collect();
        }
        catch (Exception ex)
        {
            RT("SPEED", "screen_a4_720", "EXCEPTION", ex.GetType().Name + ": " + ex.Message);
        }
    }

    // ---------- 9) تصميم حقيقي: قنوات فاضية، وحبر الفيلم مقابل الشبلونة ----------

    private static void Design()
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "../../../../AllamErp.UiSnapshot/designs");
        if (!Directory.Exists(dir)) dir = "tools/AllamErp.UiSnapshot/designs";
        var files = Directory.Exists(dir)
            ? Directory.GetFiles(dir, "*.jpg").OrderBy(f => f).ToArray()
            : Array.Empty<string>();
        if (files.Length == 0)
        {
            RT("DESIGN", "designs", "MISSING", dir);
            return;
        }

        var count = int.TryParse(Environment.GetEnvironmentVariable("BENCH_DESIGN_COUNT"), out var cn) ? cn : 1;
        var dpi = double.TryParse(Environment.GetEnvironmentVariable("BENCH_DPI"), NumberStyles.Float, Inv, out var dp) ? dp : 720;
        foreach (var file in files.Take(count))
        {
            var name = Path.GetFileName(file);
            PixelBuffer image;
            try { image = RasterImporter.Load(file); }
            catch (Exception ex) { RT("DESIGN", name, "LOAD_FAILED", ex.GetType().Name); continue; }

            var options = new SeparationOptions { Process = SeparationProcess.SpotColor, MaxColors = 6, Dpi = dpi, PrintWidthMm = 280 };
            var total = Stopwatch.StartNew();
            IReadOnlyList<SeparationPipeline.ChannelFilm> films;
            try
            {
                var pipeline = new SeparationPipeline();
                films = pipeline.Run(image, options, out var notes);
                total.Stop();
                var empty = films.Count(f => f.Screen.CountNonZero() == 0);
                R("DESIGN", $"{name}_channels", films.Count, "count", $"فاضية {empty} — {total.ElapsedMilliseconds}ms");
                foreach (var f in films)
                {
                    var plateInk = CoveragePercent(f.Plate);
                    var filmInk = InkPercent(f.Screen);
                    R("DESIGN", $"{name}_{f.Channel.Name}", filmInk - plateInk, "pp",
                        $"شبلونة {plateInk:0.00}٪ → فيلم {filmInk:0.00}٪ (سادة={f.Channel.IsFlat})");
                }
                var notesText = string.Join(" | ", notes.Take(4));
                RT("DESIGN", $"{name}_notes", "notes", notesText);
            }
            catch (Exception ex)
            {
                RT("DESIGN", $"{name}_run", "EXCEPTION", ex.GetType().Name + ": " + ex.Message);
            }
        }
    }
}
