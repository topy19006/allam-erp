using System.Diagnostics;
using System.Text;
using Allam.Separation.Core;
using Allam.Separation.Halftone;
using Allam.Separation.Output;
using Allam.Separation.Separation;

// سكوركارد محرك الفصل: قياس واحد ثابت لكل بند — عدد الألوان، الأرضية، الشوك،
// ترتيب الطباعة، علامات التسجيل، صفر مخرجات فاضية، والسرعة. كل سطر SCORE|مفتاح|قيمة.
internal static class Program
{
    private static readonly List<string> Out = new();

    private static void M(string key, object value) => Out.Add($"SCORE|{key}|{value}");

    private static string[] Args = Array.Empty<string>();

    private static int Main(string[] args)
    {
        Args = args;
        var only = args.FirstOrDefault(a => !a.StartsWith('-'));
        try
        {
            if (only is null or "colors") Colors();
            if (only is null or "order") Order();
            if (only is null or "underbase") Underbase();
            if (only is null or "choke") Choke();
            if (only is null or "marks") Marks();
            if (only is null or "empty") Empty();
            if (only is null or "hard") Hard();
            if (only is null or "speed") Speed();
            if (only is null or "silenced") Silenced();
            if (only is null or "pairs") Pairs();
            if (only is null or "diagonal") Diagonal();
            if (only is null or "legacy") Legacy();
            if (only is null or "holes") Holes();
            if (only is null or "previews") Previews();
            if (only is null or "trap") Trap();
            if (only is null or "quality") Quality();
        }
        catch (Exception ex)
        {
            M("fatal", ex.GetType().Name + ": " + ex.Message.Replace('\n', ' '));
        }

        foreach (var line in Out) Console.WriteLine(line);
        return 0;
    }

    // ================= تصميمات أرضية الحقيقة =================
    private static PixelBuffer Blank(int w, int h, double dpi = 300, byte alpha = 255)
    {
        var img = new PixelBuffer(w, h, dpi);
        if (alpha != 255)
            for (var i = 3; i < img.Data.Length; i += 4) img.Data[i] = alpha;
        return img;
    }

    private static PixelBuffer Bands(string[] colors, int w = 900, int h = 600, double dpi = 300)
    {
        var img = Blank(w, h, dpi);
        img.Fill(Rgb.White);
        if (colors.Length == 0) return img;
        var band = w / colors.Length;
        for (var i = 0; i < colors.Length; i++)
        {
            var c = Rgb.FromHex(colors[i]);
            for (var y = 40; y < h - 40; y++)
            for (var x = i * band + 20; x < (i + 1) * band - 20; x++)
                img.SetRgb(x, y, c);
        }
        return img;
    }

    private static PixelBuffer Rect(int w, int h, int x0, int y0, int x1, int y1, Rgb color, double dpi = 300,
        bool transparent = true)
    {
        var img = Blank(w, h, dpi, transparent ? (byte)0 : (byte)255);
        if (!transparent) img.Fill(Rgb.White);
        for (var y = y0; y < y1; y++)
        for (var x = x0; x < x1; x++)
            img.SetRgb(x, y, color);
        return img;
    }

    private static PixelBuffer Circle(int size, int radius, Rgb color, double dpi = 300, bool transparent = true)
    {
        var img = Blank(size, size, dpi, transparent ? (byte)0 : (byte)255);
        if (!transparent) img.Fill(Rgb.White);
        var c = size / 2;
        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
            if ((x - c) * (x - c) + (y - c) * (y - c) <= radius * radius)
                img.SetRgb(x, y, color);
        return img;
    }

    private static PixelBuffer Lines(int w, int h, int thickness, Rgb color, double dpi = 300)
    {
        var img = Blank(w, h, dpi, 0);
        for (var y = 40; y < h - 40; y += 24)
        for (var t = 0; t < thickness; t++)
        for (var x = 40; x < w - 40; x++)
            img.SetRgb(x, y + t, color);
        return img;
    }

    private static SeparationOptions Opt(int maxColors = 8, double dpi = 300, double widthMm = 240,
        string garment = "#FFFFFF")
    {
        var o = new SeparationOptions
        {
            Process = SeparationProcess.SpotColor,
            MaxColors = maxColors,
            Dpi = dpi,
            PrintWidthMm = widthMm,
            GarmentColor = Rgb.FromHex(garment),
        };
        return o;
    }

    private static long Ink(SeparationChannel c) => c.Coverage.CountAtOrAbove(128);

    private static double Luminance(SeparationChannel c) => c.InkColor.Luminance;

    // ================= ١) عدد الألوان =================
    private static void Colors()
    {
        void Case(string name, PixelBuffer img, int expect, int maxColors = 8, string garment = "#FFFFFF")
        {
            var ch = ProcessSeparator.Separate(img, Opt(maxColors, garment: garment), out var notes, out var q);
            var inks = ch.Where(c => c.Kind != ChannelKind.Underbase).ToList();
            M($"colors.{name}.expect", expect);
            M($"colors.{name}.got", inks.Count);
            M($"colors.{name}.deltaE", q is null ? "n/a" : $"{q.MeanDeltaE:0.00}");
            M($"colors.{name}.empty", inks.Count(c => Ink(c) == 0));
        }

        Case("flat3", Bands(new[] { "#C8102E", "#0033A0", "#F2C200" }), 3);
        Case("flat4black", Bands(new[] { "#C8102E", "#0033A0", "#F2C200", "#111111" }), 4);
        Case("flat6", Bands(new[] { "#C8102E", "#0033A0", "#F2C200", "#009639", "#111111", "#8DB9CA" }), 6, 8);
        Case("close3", Bands(new[] { "#C0392B", "#C23B2D", "#BE3729" }), 1);
        Case("cap2", Bands(new[] { "#C8102E", "#0033A0", "#F2C200", "#009639", "#111111" }), 2, 2);
        Case("many8", Bands(new[] { "#C8102E", "#0033A0", "#F2C200", "#009639", "#111111", "#8DB9CA", "#DA291C", "#5B2C6F" }), 8, 8);
        Case("zeroCap", Bands(new[] { "#C8102E", "#0033A0" }), 2, 0);
        Case("negCap", Bands(new[] { "#C8102E", "#0033A0" }), 2, -3);
        Case("darkGarment", Bands(new[] { "#C8102E", "#0033A0" }), 2, 8, "#1B1B2F");
        Case("single", Rect(400, 400, 100, 100, 300, 300, Rgb.FromHex("#B0202E")), 1);
        Case("pixel1", Rect(1, 1, 0, 0, 1, 1, Rgb.FromHex("#B0202E")), 1);
        Case("allWhite", Bands(Array.Empty<string>()), 0);
    }

    // ================= ٢) ترتيب الطباعة =================
    private static void Order()
    {
        var o = Opt(8);
        o.Underbase.AutoFromTransparency = true;
        var ch = ProcessSeparator.Separate(Bands(new[] { "#C8102E", "#0033A0", "#F2C200", "#111111" }),
            o, out _, out _);

        M("order.count", ch.Count);
        M("order.pressOrders", string.Join(",", ch.Select(c => c.PressOrder)));
        M("order.names", string.Join(">", ch.Select(c => c.Name)));
        M("order.underbaseIndex", ch.ToList().FindIndex(c => c.Kind == ChannelKind.Underbase));
        M("order.distinct", ch.Select(c => c.PressOrder).Distinct().Count() == ch.Count ? "yes" : "no");
        M("order.monotonic", ch.Select(c => c.PressOrder).SequenceEqual(ch.Select(c => c.PressOrder).OrderBy(v => v)) ? "yes" : "no");
        var last = ch.LastOrDefault();
        M("order.blackLast", last is not null && last.InkColor.Luminance < 0.12 ? "yes" : $"no({last?.Name})");
        // الثبات: نفس الترتيب على تشغيلين
        var ch2 = ProcessSeparator.Separate(Bands(new[] { "#C8102E", "#0033A0", "#F2C200", "#111111" }), o, out _, out _);
        M("order.stable", string.Join(">", ch2.Select(c => c.Name)) == string.Join(">", ch.Select(c => c.Name)) ? "yes" : "no");
    }

    // ================= ٣) الأرضية البيضا =================
    private static void Underbase()
    {
        void Case(string name, PixelBuffer img, string garment, bool expectApplied)
        {
            var o = Opt(6, garment: garment);
            o.Underbase.AutoFromTransparency = true;
            var ch = ProcessSeparator.Separate(img, o, out var notes, out _, out var reports);
            var ub = ch.FirstOrDefault(c => c.Kind == ChannelKind.Underbase);
            var inks = ch.Where(c => c.Kind != ChannelKind.Underbase).ToList();
            M($"underbase.{name}.applied", ub is not null ? "yes" : "no");
            M($"underbase.{name}.expectApplied", expectApplied ? "yes" : "no");
            if (ub is null) return;
            M($"underbase.{name}.emptyPixels", Ink(ub) == 0 ? "yes" : "no");
            M($"underbase.{name}.coveragePct", $"{ub.CoveragePercent:0.00}");
            // فوقان: بكسل أرضية بره أي حبر
            long overflow = 0;
            var union = new bool[ub.Coverage.Data.Length];
            foreach (var c in inks)
                for (var i = 0; i < union.Length; i++)
                    if (c.Coverage.Data[i] >= 128) union[i] = true;
            for (var i = 0; i < union.Length; i++)
                if (ub.Coverage.Data[i] >= 128 && !union[i]) overflow++;
            M($"underbase.{name}.overflowPx", overflow);
            // الشوك: فرق نصف العرض بين أوسع حبر والأرضية، بالمليمتر
            var (cMin, cMax) = Bounds(inks.Count > 0 ? inks[0].Coverage : ub.Coverage);
            var (uMin, uMax) = Bounds(ub.Coverage);
            var chokeMm = (cMax - uMax) / img.Dpi * 25.4;
            M($"underbase.{name}.chokeMm", $"{chokeMm:0.00}");
            M($"underbase.{name}.wantedMm", $"{o.Underbase.AutoShrinkMm:0.00}");
            M($"underbase.{name}.report", reports.Underbase?.Reason ?? "null");
        }

        Case("circle_dark", Circle(600, 200, Rgb.FromHex("#B0202E")), "#1B1B2F", true);
        Case("circle_light", Circle(600, 200, Rgb.FromHex("#B0202E")), "#FFFFFF", false);
        Case("thinlines_dark", Lines(800, 400, 2, Rgb.FromHex("#B0202E")), "#1B1B2F", true);
        Case("thinlines3_dark", Lines(800, 400, 3, Rgb.FromHex("#B0202E")), "#1B1B2F", true);
        // ١ بكسل على ٣٠٠ DPI = ٠٫٠٨٥ مم — أرفع من ٠٫١ مم. الأرضية لازم تفضل موجودة برضه.
        Case("thinlines1_dark", Lines(800, 400, 1, Rgb.FromHex("#B0202E")), "#1B1B2F", true);
        // تصميم معتم (JPEG بخلفية ورق) على قماش غامق: الأرضية بتتبني من تغطية الحبر — من غيرها
        // الطبعة بتطلع على القماش الغامق مباشرة. الحالة دي بقت متوقّعة (AutoFromOpaque مفتوح).
        Case("opaque_white_bg", Rect(600, 600, 150, 150, 450, 450, Rgb.FromHex("#B0202E"), transparent: false), "#1B1B2F", true);
    }

    private static (int Min, int Max) Bounds(Mask m)
    {
        var min = int.MaxValue;
        var max = -1;
        for (var y = 0; y < m.Height; y++)
        for (var x = 0; x < m.Width; x++)
        {
            if (m.Data[y * m.Width + x] < 128) continue;
            if (x < min) min = x;
            if (x > max) max = x;
        }
        return max < 0 ? (0, 0) : (min, max);
    }

    // ================= ٤) الشوك: المسافة بالمليمتر وشكل الزاوية =================
    private static void Choke()
    {
        foreach (var dpi in new[] { 300.0, 600.0 })
        foreach (var chokeMm in new[] { 0.2, 0.3, 1.0 })
        {
            var o = Opt(4, dpi, 240, "#1B1B2F");
            o.Underbase.Solid = true;
            o.Underbase.ChokeMm = chokeMm;
            // مستطيل حبر ٤٠٠×٣٠٠ بكسل على ٣٠٠ دي بي آي = ٣٣٫٩×٢٥٫٤ مم
            var scale = dpi / 300.0;
            var w = (int)Math.Round(600 * scale);
            var h = (int)Math.Round(600 * scale);
            var x0 = (int)Math.Round(100 * scale);
            var x1 = (int)Math.Round(500 * scale);
            var y0 = (int)Math.Round(100 * scale);
            var y1 = (int)Math.Round(400 * scale);
            var img = Rect(w, h, x0, y0, x1, y1, Rgb.FromHex("#B0202E"), dpi, transparent: false);
            var ch = ProcessSeparator.Separate(img, o, out _, out _);
            var ub = ch.FirstOrDefault(c => c.Kind == ChannelKind.Underbase);
            var tag = $"dpi{(int)dpi}.choke{chokeMm:0.0#}";
            if (ub is null) { M($"choke.{tag}.applied", "no"); continue; }
            var (uMin, uMax) = Bounds(ub.Coverage);
            var ink = ch.First(c => c.Kind != ChannelKind.Underbase);
            var (iMin, iMax) = Bounds(ink.Coverage);
            var shrinkMm = (iMax - uMax) / dpi * 25.4;
            M($"choke.{tag}.insetMm", $"{shrinkMm:0.000}");
            M($"choke.{tag}.wantedMm", $"{chokeMm:0.000}");
            // شكل الزاوية: نسبة امتلاء مربع الشوك في الركن — القرص ≈ ٠٫٧٨٥، المربع = ٠
            var r = (int)Math.Round(chokeMm / 25.4 * dpi);
            if (r > 0)
            {
                long inCorner = 0;
                for (var y = y0; y < y0 + r; y++)
                for (var x = x0; x < x0 + r; x++)
                    if (ub.Coverage[x, y] >= 128) inCorner++;
                M($"choke.{tag}.cornerFill", $"{(double)inCorner / (r * r):0.000}");
            }
        }
    }

    // ================= ٥) علامات التسجيل =================
    private static void Marks()
    {
        var designs = new[]
        {
            ("flat3", Bands(new[] { "#C8102E", "#0033A0", "#F2C200" })),
            ("circle", Circle(600, 200, Rgb.FromHex("#B0202E"))),
        };

        foreach (var (name, img) in designs)
        {
            var o = Opt(6);
            o.Registration.ShowLayerName = false;
            o.Film.MirrorForExposure = false;
            o.Registration.Enabled = true;
            var ch = ProcessSeparator.Separate(img, o, out _, out _);
            var hashes = new List<string>();
            var perFilm = new List<string>();
            foreach (var c in ch)
            {
                var plate = c.Coverage.Resize(c.Coverage.PrintPixels(o.PrintWidthMm, o.Dpi).Width,
                    c.Coverage.PrintPixels(o.PrintWidthMm, o.Dpi).Height);
                var screen = HalftoneScreen.Solid(plate);
                var rows = new FilmRows(o, screen, c);
                var outside = OutsideInk(rows, out var count, out var minX, out var maxX, out var minY, out var maxY);
                hashes.Add(outside);
                perFilm.Add($"{c.Name}:n={count},x={minX}-{maxX},y={minY}-{maxY}");
                M($"marks.{name}.{c.Name}.outsideInkPx", count);
                M($"marks.{name}.{c.Name}.centerOffsetMm", $"{Math.Abs((minX + maxX) / 2.0 - rows.Width / 2.0) / o.Dpi * 25.4:0.00}");
                M($"marks.{name}.{c.Name}.rowsY", $"{minY}..{maxY}");
                M($"marks.{name}.{c.Name}.sheet", $"{rows.Width}x{rows.Height}");
                M($"marks.{name}.{c.Name}.plateOffset", $"{rows.Layout.OffsetX},{rows.Layout.OffsetY}");
            }

            M($"marks.{name}.identicalAcrossFilms", hashes.Distinct().Count() == 1 ? "yes" : "no");
            M($"marks.{name}.films", string.Join(" | ", perFilm));
        }

        // شكل العلامة: لازم يتبع MarkerId
        var opts2 = Opt(4);
        opts2.Registration.ShowLayerName = false;
        opts2.Film.MirrorForExposure = false;
        var probe = ProcessSeparator.Separate(Bands(new[] { "#C8102E" }), opts2, out _, out _).First();
        foreach (var id in MarkerLibrary.Ids)
        {
            opts2.Registration.MarkerId = id;
            var rows = new FilmRows(opts2, HalftoneScreen.Solid(probe.Coverage), probe);
            OutsideInk(rows, out var count, out _, out _, out _, out _);
            M($"marks.shape.{id}.outsideInkPx", count);
        }
    }

    /// <summary>بصمة حبر الفيلم بره مساحة الشبلونة (علامات التسجيل) — نفسها لازم تتكرر على كل فيلم.</summary>
    private static string OutsideInk(FilmRows rows, out int count, out int minX, out int maxX, out int minY, out int maxY)
    {
        count = 0;
        minX = int.MaxValue;
        maxX = -1;
        minY = int.MaxValue;
        maxY = -1;
        var sb = new StringBuilder();
        var y = 0;
        foreach (var row in rows.Rows())
        {
            var insideY = y >= rows.Layout.OffsetY && y < rows.Layout.OffsetY + rows.Layout.PlateHeightPx;
            for (var x = 0; x < row.Length; x++)
            {
                if (row[x] != 0) continue;
                var insideX = x >= rows.Layout.OffsetX && x < rows.Layout.OffsetX + rows.Layout.PlateWidthPx;
                if (insideX && insideY) continue;
                count++;
                if (x < minX) minX = x;
                if (x > maxX) maxX = x;
                if (y < minY) minY = y;
                if (y > maxY) maxY = y;
                if (count <= 4000) sb.Append(x).Append(',').Append(y).Append(';');
            }
            y++;
        }
        if (count == 0) { minX = maxX = minY = maxY = 0; }
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }

    // ================= ٦) صفر قنوات أو أفلام فاضية =================
    private static void Empty()
    {
        var cases = new (string Name, Func<PixelBuffer> Build, SeparationOptions Opt)[]
        {
            ("flat3", () => Bands(new[] { "#C8102E", "#0033A0", "#F2C200" }), Opt(8)),
            ("circle", () => Circle(600, 200, Rgb.FromHex("#B0202E")), Opt(6)),
            ("thin2", () => Lines(800, 400, 2, Rgb.FromHex("#B0202E")), Opt(6)),
            ("allWhite", () => Bands(Array.Empty<string>()), Opt(6)),
            ("allClear", () => Blank(400, 400, 300, 0), Opt(6)),
            ("onePixel", () => Rect(1, 1, 0, 0, 1, 1, Rgb.FromHex("#B0202E")), Opt(6)),
            ("tiny3", () => Rect(3, 3, 1, 1, 2, 2, Rgb.FromHex("#B0202E")), Opt(6)),
            ("gradient", () => Gradient(), Opt(8)),
        };
        var opts2 = Opt(6);
        opts2.Underbase.AutoFromTransparency = true;
        opts2.GarmentColor = Rgb.FromHex("#1B1B2F");
        opts2.Underbase.MinAreaPercent = 0;
        cases = cases.Append(("thin_underbase", () => Lines(800, 400, 2, Rgb.FromHex("#B0202E")), opts2)).ToArray();

        foreach (var (name, build, opt) in cases)
        {
            var tmp = Path.Combine(Path.GetTempPath(), $"sc-{name}-{Guid.NewGuid():N}");
            Directory.CreateDirectory(tmp);
            try
            {
                var pipeline = new SeparationPipeline();
                var files = pipeline.RunToFiles(build(), opt, c => Path.Combine(tmp, $"{c.Name}.png"), out var notes,
                    SeparationPipeline.FilmOutputFormat.Png);
                M($"empty.{name}.channels", files.Count);
                M($"empty.{name}.zeroChannels", files.Count(f => f.Channel.InkedPixels == 0));
                M($"empty.{name}.zeroFiles", files.Count(f => f.Bytes < 200));
                M($"empty.{name}.nan", notes.Any(n => n.Contains("NaN") || n.Contains("Infinity")) ? "yes" : "no");
                M($"empty.{name}.blocked", pipeline.BlockedLayouts.Count);
            }
            catch (Exception ex)
            {
                M($"empty.{name}.exception", ex.GetType().Name + ": " + ex.Message.Replace('\n', ' '));
            }
            finally
            {
                try { Directory.Delete(tmp, true); } catch { }
            }
        }

        // مدخلات ناقصة أو صفر: DPI صفر، عرض طباعة صفر أو سالب، دقة غريبة
        foreach (var (name, mutate) in new (string, Action<SeparationOptions>)[]
                 {
                     ("dpi0", o => o.Dpi = 0),
                     ("dpiNeg", o => o.Dpi = -300),
                     ("width0", o => o.PrintWidthMm = 0),
                     ("widthNeg", o => o.PrintWidthMm = -100),
                     ("widthHuge", o => o.PrintWidthMm = 5000),
                     ("shareNeg", o => o.MinColorShare = -1),
                     ("shareOne", o => o.MinColorShare = 1),
                     ("marginNeg", o => o.Film.MarginMm = -5),
                 })
        {
            var opt = Opt(6);
            mutate(opt);
            var tmp = Path.Combine(Path.GetTempPath(), $"sc-{name}-{Guid.NewGuid():N}");
            Directory.CreateDirectory(tmp);
            try
            {
                var files = new SeparationPipeline().RunToFiles(Bands(new[] { "#C8102E", "#0033A0" }), opt,
                    c => Path.Combine(tmp, $"{c.Name}.png"), out var notes);
                M($"empty.{name}.channels", files.Count);
                M($"empty.{name}.zeroFiles", files.Count(f => f.Bytes < 200));
                M($"empty.{name}.blocked", notes.Count(n => n.Contains("مفيش فيلم")));
                M($"empty.{name}.sizes", string.Join(",", files.Select(f => $"{f.Width}x{f.Height}")));
            }
            catch (Exception ex)
            {
                M($"empty.{name}.exception", ex.GetType().Name + ": " + ex.Message.Replace('\n', ' '));
            }
            finally
            {
                try { Directory.Delete(tmp, true); } catch { }
            }
        }
    }

    private static PixelBuffer Gradient()
    {
        var img = Blank(900, 600);
        for (var y = 0; y < 600; y++)
        for (var x = 0; x < 900; x++)
            img.SetRgb(x, y, new Rgb((byte)(x * 255 / 900), (byte)(y * 255 / 600), (byte)((x + y) * 255 / 1500)));
        return img;
    }

    // ================= ٧) الحالات الصعبة =================
    private static void Hard()
    {
        // كبير: ٣٠٠٠×٢٠٠٠، ١٢ لون — الأرقام الكبيرة والذاكرة
        var sw = Stopwatch.StartNew();
        var big = Bands(new[] { "#C8102E", "#0033A0", "#F2C200", "#009639", "#111111", "#8DB9CA" }, 3000, 2000);
        var ch = ProcessSeparator.Separate(big, Opt(8), out var notes, out var q);
        sw.Stop();
        M("hard.big.ms", sw.ElapsedMilliseconds);
        M("hard.big.channels", ch.Count);
        M("hard.big.deltaE", q is null ? "n/a" : $"{q.MeanDeltaE:0.00}");
        M("hard.big.nan", notes.Any(n => n.Contains("NaN") || n.Contains("Infinity")) ? "yes" : "no");

        // عربي/إنجليزي مختلط في اسم الحبر — الفيلم لازم يطلع فيه نص مش فاضي
        var o = Opt(4);
        var film = new FilmRenderer(o).Render(new SeparationChannel
        {
            Name = "أحمر غامق A1",
            InkColor = Rgb.FromHex("#C8102E"),
            Coverage = new Mask(10, 10),
            IsFlat = true,
        });
        long labelInk = 0;
        for (var y = 0; y < film.Height; y++)
        for (var x = 0; x < film.Width; x++)
        {
            var insidePlate = x >= film.Width / 2 - 5 && x < film.Width / 2 + 5 && y > film.Height / 2 - 5;
            if (insidePlate) continue;
            if (film.GetRgb(x, y).Luminance < 0.5) labelInk++;
        }
        M("hard.label.inkPx", labelInk);

        // عشرية: شوك ٠٫٢٥ مم على ٣٠٠ و٦٠٠ دي بي آي
        foreach (var dpi in new[] { 300.0, 600.0 })
        {
            var d = Opt(4, dpi, 240, "#1B1B2F");
            d.Underbase.Solid = true;
            d.Underbase.ChokeMm = 0.25;
            var img = Rect((int)(600 * dpi / 300), (int)(600 * dpi / 300), (int)(100 * dpi / 300),
                (int)(100 * dpi / 300), (int)(500 * dpi / 300), (int)(400 * dpi / 300),
                Rgb.FromHex("#B0202E"), dpi, transparent: false);
            var res = ProcessSeparator.Separate(img, d, out _, out _);
            var ub = res.FirstOrDefault(c => c.Kind == ChannelKind.Underbase);
            if (ub is null) { M($"hard.choke025.dpi{(int)dpi}", "none"); continue; }
            var ink = res.First(c => c.Kind != ChannelKind.Underbase);
            var (_, iMax) = Bounds(ink.Coverage);
            var (_, uMax) = Bounds(ub.Coverage);
            M($"hard.choke025.dpi{(int)dpi}.insetMm", $"{(iMax - uMax) / dpi * 25.4:0.000}");
        }
    }

    // ================= ١٦) تقييم القناة الواحدة =================
    private static void Quality()
    {
        var cases = new (string Name, Func<PixelBuffer> Build)[]
        {
            ("flat3", () => Bands(new[] { "#C8102E", "#0033A0", "#F2C200" })),
            ("flat6", () => Bands(new[] { "#C8102E", "#0033A0", "#F2C200", "#009639", "#111111", "#8DB9CA" })),
            ("gradient", () => Gradient()),
            ("thinlines", () => Lines(800, 400, 2, Rgb.FromHex("#B0202E"))),
        };

        foreach (var (name, build) in cases)
        {
            var o = Opt(8);
            o.ComputeChannelQuality = true;
            ProcessSeparator.Separate(build(), o, out _, out _, out var reports);
            var report = reports.ChannelQuality;
            M($"quality.{name}.overall", report is null ? "none" : $"{report.OverallScore:0.0}");
            M($"quality.{name}.summary", report?.Summary ?? "none");
            M($"quality.{name}.findings", report is null ? "none" : string.Join(" | ", report.Findings));
            if (report is null) continue;
            foreach (var c in report.Channels)
                M($"quality.{name}.{c.Name}", $"score={c.Score:0} area={c.AreaPercent:0.0}% ref={c.ReferencePercent:0.0}% "
                    + $"ratio={c.AreaRatio:0.00} comps={c.ComponentCount} largest={c.LargestComponentShare:0}% "
                    + $"specks={c.SpeckCount}({c.SpeckSharePercent:0.0}%)");
        }
    }

    // ================= ١٥) التراب الاتجاهي =================
    private static void Trap()
    {
        var img = Blank(400, 300, 300);
        img.Fill(Rgb.White);
        var light = Rgb.FromHex("#F2C200");
        var dark = Rgb.FromHex("#111111");
        for (var y = 40; y < 260; y++)
        {
            for (var x = 40; x < 200; x++) img.SetRgb(x, y, light);
            for (var x = 200; x < 360; x++) img.SetRgb(x, y, dark);
        }

        foreach (var directional in new[] { false, true })
        {
            var o = Opt(4);
            o.Trap.Enabled = true;
            o.Trap.Mm = 0.3;
            o.Trap.UnderDarkOnly = directional;
            var ch = ProcessSeparator.Separate(img, o, out _, out var quality, out var reports);
            var tag = directional ? "directional" : "symmetric";
            var report = reports.Trap;
            M($"trap.{tag}.channels", string.Join(">", ch.Select(c => $"{c.Name}{c.InkColor.Hex}")));
            M($"trap.{tag}.report", report?.Summary ?? "none");
            if (report is null) continue;
            M($"trap.{tag}.underDarkPixels", report.UnderDarkPixels);
            M($"trap.{tag}.skippedDirection", report.SkippedDirection);
            M($"trap.{tag}.haloBefore", report.HaloPixelsBefore);
            M($"trap.{tag}.haloAfter", report.HaloPixelsAfter);
            var darkChannel = ch.FirstOrDefault(c => c.InkColor.Luminance < 0.2);
            var lightChannel = ch.FirstOrDefault(c => c.InkColor.Luminance > 0.2);
            long darkIntoLight = 0;
            long lightIntoDark = 0;
            if (darkChannel is not null && lightChannel is not null)
            {
                for (var y = 40; y < 260; y++)
                for (var x = 40; x < 200; x++)
                    if (darkChannel.Coverage[x, y] >= 128) darkIntoLight++;
                for (var y = 40; y < 260; y++)
                for (var x = 200; x < 360; x++)
                    if (lightChannel.Coverage[x, y] >= 128) lightIntoDark++;
            }
            M($"trap.{tag}.darkIntoLightPx", darkIntoLight);
            M($"trap.{tag}.lightIntoDarkPx", lightIntoDark);
        }
    }

    // ================= ١٤) صور قبل/بعد للمعاينة =================
    private static void Previews()
    {
        var img = Blank(700, 500, 300);
        img.Fill(Rgb.White);
        var red = Rgb.FromHex("#B0202E");
        for (var y = 60; y < 440; y++)
        for (var x = 40; x < 400; x++)
            img.SetRgb(x, y, red);
        for (var i = 0; i < 24; i++) img.SetRgb(80 + i * 12, 200, Rgb.White);
        for (var i = 0; i < 6; i++)
        for (var x = 60; x < 380; x++)
            img.SetRgb(x, 300 + i * 18, red);

        var o = Opt(4);
        o.KeepBeforePreview = true;
        o.Cleanup.FillSmallHolesMm = 0.2;
        var channels = ProcessSeparator.Separate(img, o, out _, out _);
        foreach (var channel in channels)
        {
            var tag = channel.Name;
            var before = channel.BeforeCoverage;
            var after = channel.Coverage;
            M($"previews.{tag}.hasBefore", before is not null ? "yes" : "no");
            if (before is null) continue;
            long changed = 0;
            for (var i = 0; i < after.Data.Length; i++) if (before.Data[i] != after.Data[i]) changed++;
            M($"previews.{tag}.changedPixels", changed);
            M($"previews.{tag}.beforePng", WritePreview(before, $"/tmp/prev-{tag}-before.png"));
            M($"previews.{tag}.afterPng", WritePreview(after, $"/tmp/prev-{tag}-after.png"));
        }
    }

    private static string? WritePreview(Mask mask, string path, int targetWidth = 240)
    {
        // تصغير بمتوسط التغطية: الخط الرفيع والفتحة الصغيرة بيبانوا كدرجة رمادية.
        var scale = Math.Min(1.0, targetWidth / (double)mask.Width);
        var width = Math.Max(1, (int)Math.Round(mask.Width * scale));
        var height = Math.Max(1, (int)Math.Round(mask.Height * scale));
        var rows = new List<byte[]>(height);
        for (var y = 0; y < height; y++)
        {
            var row = new byte[width];
            var y0 = y * mask.Height / height;
            var y1 = Math.Max(y0 + 1, (y + 1) * mask.Height / height);
            for (var x = 0; x < width; x++)
            {
                var x0 = x * mask.Width / width;
                var x1 = Math.Max(x0 + 1, (x + 1) * mask.Width / width);
                long ink = 0;
                long total = 0;
                for (var sy = y0; sy < y1; sy++)
                for (var sx = x0; sx < x1; sx++)
                {
                    total++;
                    if (mask[sx, sy] != 0) ink++;
                }
                row[x] = (byte)Math.Clamp(255 - ink * 255 / Math.Max(1, total), 0, 255);
            }
            rows.Add(row);
        }
        Allam.Separation.Output.PngGrayWriter.Write(path, width, height, 96, rows);
        return path;
    }

    // ================= ١٣) سد الفتحات الصغيرة من أول المحرك لآخره =================
    private static void Holes()
    {
        var img = Blank(700, 500, 300);
        img.Fill(Rgb.White);
        var red = Rgb.FromHex("#B0202E");
        for (var y = 60; y < 440; y++)
        for (var x = 40; x < 400; x++)
            img.SetRgb(x, y, red);
        for (var i = 0; i < 20; i++) img.SetRgb(80 + i * 12, 200, Rgb.White);
        for (var y = 120; y < 340; y++)
        for (var x = 460; x < 680; x++)
        {
            var ring = x < 480 || x >= 660 || y < 140 || y >= 320;
            if (ring) img.SetRgb(x, y, red);
        }

        foreach (var threshold in new[] { 0.0, 0.2, 1.0 })
        {
            var o = Opt(4);
            o.Cleanup.FillSmallHolesMm = threshold;
            var ch = ProcessSeparator.Separate(img, o, out var notes, out _, out var reports);
            var ink = ch.FirstOrDefault();
            var tag = $"mm{threshold:0.0#}";
            if (ink is null) { M($"holes.{tag}.ink", "none"); continue; }
            M($"holes.{tag}.enclosedPixels", CountHoles(ink.Coverage));
            M($"holes.{tag}.letterCounter", ink.Coverage[570, 230] == 0 ? "open" : "filled");
            M($"holes.{tag}.report", reports.Holes?.Summary ?? "none");
            M($"holes.{tag}.warning", notes.Any(n => n.Contains("بطن الحروف")) ? "yes" : "no");
        }
    }

    // ================= ١٢) المنقول من PR #31: إعادة بناء، حد أدنى للخط، بيزيه =================
    private static void Legacy()
    {
        var mask = new Mask(400, 400);
        for (var y = 0; y < 400; y++)
        for (var x = 0; x < 400; x++)
            if ((x - 200) * (x - 200) + (y - 200) * (y - 200) <= 150 * 150) mask[x, y] = 255;
        var random = new Random(7);
        for (var i = 0; i < 40; i++)
        {
            var hx = 120 + random.Next(160);
            var hy = 120 + random.Next(160);
            mask[hx, hy] = 0;
            if (i % 2 == 0) mask[hx + 1, hy] = 0;
        }
        for (var y = 190; y < 200; y++)
        for (var x = 190; x < 200; x++)
            mask[x, y] = 0;

        var holesBefore = CountHoles(mask);
        var filled = Allam.Separation.Masks.Reconstruction.FillHoles(mask);
        M("legacy.holes.pixelsBefore", holesBefore);
        M("legacy.holes.pixelsAfter", CountHoles(filled));
        M("legacy.holes.outsideUnchanged", filled[5, 5] == mask[5, 5] && filled[399, 399] == mask[399, 399] ? "yes" : "no");
        M("legacy.holes.inkDeltaPct", $"{(filled.CountNonZero() - mask.CountNonZero()) * 100.0 / Math.Max(1, mask.CountNonZero()):0.000}");

        foreach (var minMm in new[] { 0.2, 0.3 })
        {
            var line = new Mask(200, 60);
            for (var x = 20; x < 180; x++) line[x, 30] = 255;
            var thick = Allam.Separation.Masks.Reconstruction.EnforceMinimumStroke(line, minMm, 300);
            var width = 0;
            for (var y = 0; y < 60; y++) if (thick[100, y] != 0) width++;
            M($"legacy.stroke.min{minMm:0.0}.lineWidthMm", $"{width / 300.0 * 25.4:0.000}");

            var block = new Mask(200, 60);
            for (var y = 15; y < 45; y++)
            for (var x = 20; x < 180; x++) block[x, y] = 255;
            var blockAfter = Allam.Separation.Masks.Reconstruction.EnforceMinimumStroke(block, minMm, 300);
            M($"legacy.stroke.min{minMm:0.0}.blockDeltaPct",
                $"{(blockAfter.CountNonZero() - block.CountNonZero()) * 100.0 / block.CountNonZero():0.000}");
        }

        var points = new List<Allam.Separation.Trace.VectorPoint>();
        for (var i = 0; i < 72; i++)
        {
            var a = i * 2 * Math.PI / 72;
            points.Add(new Allam.Separation.Trace.VectorPoint(50 + 20 * Math.Cos(a), 50 + 20 * Math.Sin(a)));
        }
        var segments = Allam.Separation.Trace.BezierFitter.Fit(points, 0.05);
        var flattened = Allam.Separation.Trace.BezierFitter.FitToPolyline(points, 0.05, 0.5);
        var worst = 0.0;
        foreach (var p in flattened)
            worst = Math.Max(worst, Math.Abs(Math.Sqrt((p.X - 50) * (p.X - 50) + (p.Y - 50) * (p.Y - 50)) - 20));
        M("legacy.bezier.inputPoints", points.Count);
        M("legacy.bezier.segments", segments.Count);
        M("legacy.bezier.flattenedPoints", flattened.Count);
        M("legacy.bezier.maxDeviationMm", $"{worst:0.000}");

        // (د) نفس البند من أول المحرك لآخره: خط ١ بكسل في تصميم، بمفتاح حد أدنى للخط
        var design = Blank(600, 400, 300, 0);
        for (var i = 0; i < 10; i++)
        for (var x = 100; x < 500; x++)
        for (var t = 0; t < 2; t++)
            design.SetRgb(x, 20 + i * 36 + t, Rgb.FromHex("#B0202E"));
        foreach (var minStroke in new[] { 0.0, 0.2, 0.3 })
        {
            var o = Opt(4);
            o.Cleanup.MinStrokeMm = minStroke;
            var ch = ProcessSeparator.Separate(design, o, out _, out _);
            var ink = ch.FirstOrDefault();
            if (ink is null) { M($"legacy.pipeline.min{minStroke:0.0}.ink", "none"); continue; }
            var width = 0;
            for (var y = 10; y < 32; y++) if (ink.Coverage[300, y] >= 128) width++;
            M($"legacy.pipeline.min{minStroke:0.0}.lineWidthMm", $"{width / 300.0 * 25.4:0.000}");
        }
    }

    /// <summary>عدد بكسلات الفراغ المحبوسة جوه الحبر (الفتحات).</summary>
    private static long CountHoles(Mask mask)
    {
        var w = mask.Width;
        var h = mask.Height;
        var reached = new bool[w * h];
        var stack = new Stack<int>();
        void Seed(int x, int y)
        {
            var i = y * w + x;
            if (reached[i] || mask.Data[i] != 0) return;
            reached[i] = true;
            stack.Push(i);
        }
        for (var x = 0; x < w; x++) { Seed(x, 0); Seed(x, h - 1); }
        for (var y = 0; y < h; y++) { Seed(0, y); Seed(w - 1, y); }
        while (stack.Count > 0)
        {
            var i = stack.Pop();
            var x = i % w;
            var y = i / w;
            if (x > 0) Seed(x - 1, y);
            if (x < w - 1) Seed(x + 1, y);
            if (y > 0) Seed(x, y - 1);
            if (y < h - 1) Seed(x, y + 1);
        }
        long holes = 0;
        for (var i = 0; i < w * h; i++) if (mask.Data[i] == 0 && !reached[i]) holes++;
        return holes;
    }

    // ================= ١١) الشوك على القطر (٤٥°) =================
    private static void Diagonal()
    {
        foreach (var dpi in new[] { 300.0, 600.0 })
        foreach (var chokeMm in new[] { 0.3, 1.0 })
        {
            var scale = dpi / 300.0;
            var size = (int)Math.Round(800 * scale);
            var half = 25 * scale;
            var img = Blank(size, size, dpi, 0);
            var c = size / 2.0;
            for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
            {
                var d = Math.Abs(((x - c) + (y - c)) / Math.Sqrt(2));
                if (d <= half) img.SetRgb(x, y, Rgb.FromHex("#B0202E"));
            }

            var o = Opt(4, dpi, 240, "#1B1B2F");
            o.Underbase.Solid = true;
            o.Underbase.ChokeMm = chokeMm;
            var ch = ProcessSeparator.Separate(img, o, out _, out _);
            var ink = ch.FirstOrDefault(x => x.Kind != ChannelKind.Underbase);
            var ub = ch.FirstOrDefault(x => x.Kind == ChannelKind.Underbase);
            var tag = $"dpi{(int)dpi}.choke{chokeMm:0.0#}";
            if (ink is null || ub is null) { M($"diagonal.{tag}", "none"); continue; }
            var before = Thickness(ink.Coverage, size);
            var after = Thickness(ub.Coverage, size);
            M($"diagonal.{tag}.inkThicknessMm", $"{before / dpi * 25.4:0.00}");
            M($"diagonal.{tag}.underbaseThicknessMm", $"{after / dpi * 25.4:0.00}");
            M($"diagonal.{tag}.insetMm", $"{(before - after) / 2 / dpi * 25.4:0.000}");
            M($"diagonal.{tag}.wantedMm", $"{chokeMm:0.000}");
        }
    }

    /// <summary>سماكة شريط ٤٥° مقيسة على العمودي على اتجاهه (بالبكسل).</summary>
    private static double Thickness(Mask mask, int size)
    {
        var c = size / 2.0;
        var count = 0;
        for (var t = -size; t <= size; t++)
        {
            var x = (int)Math.Round(c + t / Math.Sqrt(2));
            var y = (int)Math.Round(c + t / Math.Sqrt(2));
            if (x < 0 || y < 0 || x >= mask.Width || y >= mask.Height) continue;
            if (mask[x, y] >= 128) count++;
        }
        return count;
    }

    // ================= ١٠) مين اتدمج في مين =================
    private static void Pairs()
    {
        foreach (var (name, colors, max) in new (string, string[], int)[]
                 {
                     ("flat6", new[] { "#C8102E", "#0033A0", "#F2C200", "#009639", "#111111", "#8DB9CA" }, 8),
                     ("many8", new[] { "#C8102E", "#0033A0", "#F2C200", "#009639", "#111111", "#8DB9CA", "#DA291C", "#5B2C6F" }, 8),
                     ("cap2", new[] { "#C8102E", "#0033A0", "#F2C200", "#009639", "#111111" }, 2),
                 })
        {
            var ch = ProcessSeparator.Separate(Bands(colors), Opt(max), out var notes, out var q);
            M($"pairs.{name}.channels", $"{ch.Count}: {string.Join(",", ch.Select(c => c.Name + c.InkColor.Hex))}");
            M($"pairs.{name}.notes", string.Join(" || ", notes.Where(n => n.Contains("عائلة") || n.Contains("دمج") || n.Contains("مساحته"))));
            M($"pairs.{name}.warnings", string.Join(" || ", notes.Where(n => n.Contains("تحذير"))));
        }
    }

    // ================= ٩) تصميم عميل حقيقي: silenced.jpg =================
    private static void Silenced()
    {
        // SkiaSharp مش بيشتغل على لينكس هنا، فالتصميم بيتحوّل RGBA خارجيًا (ffmpeg) وبيتقري خام.
        var raw = Args.Length > 1 ? Args[1] : "/tmp/silenced.rgba";
        var dims = Args.Length > 2 ? Args[2] : "736x1308";
        if (!File.Exists(raw)) { M("silenced.missing", raw); return; }
        var wh = dims.Split('x');
        var bytes = File.ReadAllBytes(raw);
        PixelBuffer Load() => new(int.Parse(wh[0]), int.Parse(wh[1]), 300, (byte[])bytes.Clone());
        foreach (var max in new[] { 6, 8, 12 })
        foreach (var garment in new[] { "#FFFFFF", "#000000" })
        {
            var img = Load();
            var o = Opt(max, 300, 240, garment);
            var ch = ProcessSeparator.Separate(img, o, out var notes, out var q);
            M($"silenced.max{max}.garment{garment}.size", $"{img.Width}x{img.Height}");
            M($"silenced.max{max}.garment{garment}.channels", ch.Count);
            M($"silenced.max{max}.garment{garment}.names", string.Join(">", ch.Select(c => c.Name)));
            M($"silenced.max{max}.garment{garment}.quality", q?.Summary ?? "null");
            M($"silenced.max{max}.garment{garment}.notes", string.Join(" || ", notes));
            // خط الإنتاج كامل: كام فيلم بيتكتب فعلًا، وكام اتوقف على المقاس
            var tmp = Path.Combine(Path.GetTempPath(), $"sil-{Guid.NewGuid():N}");
            Directory.CreateDirectory(tmp);
            var pipeline = new SeparationPipeline();
            var files = pipeline.RunToFiles(Load(), Opt(max, 300, 240, garment), c => Path.Combine(tmp, $"{c.Name}.png"),
                out var runNotes, SeparationPipeline.FilmOutputFormat.Png);
            M($"silenced.max{max}.garment{garment}.films", files.Count);
            M($"silenced.max{max}.garment{garment}.blocked", pipeline.BlockedLayouts.Count);
            M($"silenced.max{max}.garment{garment}.filmSizes", string.Join(",", files.Select(f => $"{f.Width}x{f.Height}")));
            try { Directory.Delete(tmp, true); } catch { }
        }
    }

    // ================= ٨) السرعة =================
    private static void Speed()
    {
        var img = Bands(new[] { "#C8102E", "#0033A0", "#F2C200", "#009639", "#111111" }, 1200, 900);
        var o = Opt(8);
        // تسخين JIT
        ProcessSeparator.Separate(img, o, out _, out _);
        var sw = Stopwatch.StartNew();
        for (var i = 0; i < 3; i++) ProcessSeparator.Separate(img, o, out _, out _);
        sw.Stop();
        M("speed.separate1200x900.ms", sw.ElapsedMilliseconds / 3.0);

        var mid = Bands(new[] { "#C8102E", "#0033A0", "#F2C200", "#009639", "#111111" }, 3000, 2000);
        sw.Restart();
        ProcessSeparator.Separate(mid, o, out _, out _);
        sw.Stop();
        M("speed.separate3000x2000.ms", sw.ElapsedMilliseconds);

        var tmp = Path.Combine(Path.GetTempPath(), $"speed-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmp);
        try
        {
            sw.Restart();
            var files = new SeparationPipeline().RunToFiles(img, o, c => Path.Combine(tmp, $"{c.Name}.png"),
                out _, SeparationPipeline.FilmOutputFormat.Png);
            sw.Stop();
            M("speed.pipeline1200x900.300dpi.ms", sw.ElapsedMilliseconds);
            M("speed.pipeline1200x900.films", files.Count);
            M("speed.pipeline1200x900.mb", $"{files.Sum(f => f.Bytes) / 1024.0 / 1024.0:0.0}");
        }
        finally
        {
            try { Directory.Delete(tmp, true); } catch { }
        }
    }
}
