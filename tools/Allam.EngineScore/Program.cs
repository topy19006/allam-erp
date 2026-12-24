using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Allam.Separation.Colors;
using Allam.Separation.Core;
using Allam.Separation.Halftone;
using Allam.Separation.Layout;
using Allam.Separation.Output;
using Allam.Separation.Separation;
using AllamErp.Domain.Calculators;

namespace Allam.EngineScore;

/// <summary>One measured number for one engine, already mapped to 0..100.</summary>
public sealed record Metric(string Name, double Value, string Unit, double Score, double Weight, string Note = "");

public sealed class EngineScore
{
    public required string Engine { get; init; }
    public required string Arabic { get; init; }
    public List<Metric> Metrics { get; } = new();

    public double Score
    {
        get
        {
            double w = Metrics.Sum(m => m.Weight);
            return w <= 0 ? 0 : Math.Round(Metrics.Sum(m => m.Score * m.Weight) / w, 1);
        }
    }
}

public static class Program
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static int Main(string[] args)
    {
        string? only = null;
        string outPath = "/tmp/engine-score.json";
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--only" && i + 1 < args.Length) only = args[++i];
            else if (args[i] == "--out" && i + 1 < args.Length) outPath = args[++i];
        }

        if (args.Contains("--diag")) { HalftoneDiag(); return 0; }

        int chIdx = Array.IndexOf(args, "--channels");
        if (chIdx >= 0 && chIdx + 1 < args.Length)
        {
            RenderChannels(args[chIdx + 1]);
            return 0;
        }

        int waIdx = Array.IndexOf(args, "--white-before-after");
        if (waIdx >= 0 && waIdx + 1 < args.Length)
        {
            WhiteBeforeAfter(args[waIdx + 1]);
            return 0;
        }

        int realIdx = Array.IndexOf(args, "--real");
        if (realIdx >= 0 && realIdx + 1 < args.Length)
        {
            RunRealDesigns(args[realIdx + 1]);
            return 0;
        }

        var engines = new List<EngineScore>();
        void Run(string key, Func<EngineScore> build)
        {
            if (only is not null && !key.Equals(only, StringComparison.OrdinalIgnoreCase)) return;
            var sw = Stopwatch.StartNew();
            var score = build();
            sw.Stop();
            score.Metrics.Add(new Metric("scorecard_ms", Math.Round(sw.Elapsed.TotalMilliseconds, 0), "ms", 100, 0,
                "زمن تشغيل المقاس نفسه"));
            engines.Add(score);
            Console.WriteLine($"## {score.Engine} — {score.Arabic}: {score.Score:0.0}/100");
            foreach (var m in score.Metrics)
                Console.WriteLine($"   {m.Name,-28} {m.Value,12:0.###} {m.Unit,-8} score {m.Score,6:0.0} w{m.Weight:0.#} {m.Note}");
        }

        Run("separation", ScoreSeparation);
        Run("halftone", ScoreHalftone);
        Run("cost", ScoreCost);
        Run("inventory", ScoreInventory);
        Run("invoice", ScoreInvoice);
        Run("reports", ScoreReports);
        Run("print", ScorePrint);

        Console.WriteLine();
        Console.WriteLine("## SUMMARY");
        foreach (var e in engines.OrderBy(e => e.Score))
            Console.WriteLine($"   {e.Engine,-12} {e.Score,6:0.0}");

        var payload = new
        {
            generated_at = DateTime.UtcNow.ToString("O", Inv),
            commit = Environment.GetEnvironmentVariable("ENGINE_SCORE_COMMIT") ?? "",
            engines = engines.Select(e => new
            {
                engine = e.Engine,
                arabic = e.Arabic,
                score = e.Score,
                metrics = e.Metrics.Select(m => new { name = m.Name, value = m.Value, unit = m.Unit, score = m.Score, weight = m.Weight, note = m.Note }),
            }),
        };
        File.WriteAllText(outPath, JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"\n# JSON: {outPath}");
        return 0;
    }

    // ---------------------------------------------------------------- helpers

    private static double Clamp(double v) => double.IsNaN(v) ? 0 : Math.Clamp(v, 0, 100);

    /// <summary>100 عند good، صفر عند bad، وخط مستقيم بينهم (good &gt; bad).</summary>
    private static double Higher(double value, double bad, double good)
        => good <= bad ? (value >= good ? 100 : 0) : Clamp((value - bad) / (good - bad) * 100);

    /// <summary>100 عند good، صفر عند bad، وخط مستقيم بينهم (good &lt; bad).</summary>
    private static double Lower(double value, double good, double bad)
        => bad <= good ? (value <= good ? 100 : 0) : Clamp((bad - value) / (bad - good) * 100);

    private static PixelBuffer Design(int width, int height, double dpi, Action<PixelBuffer> draw)
    {
        var image = new PixelBuffer(width, height, dpi);
        image.Fill(Rgb.White);
        draw(image);
        return image;
    }

    private static void Rect(PixelBuffer img, int x0, int y0, int w, int h, Rgb color)
    {
        for (int y = Math.Max(0, y0); y < Math.Min(img.Height, y0 + h); y++)
            for (int x = Math.Max(0, x0); x < Math.Min(img.Width, x0 + w); x++)
                img.SetRgb(x, y, color);
    }

    // ---------------------------------------------------------------- 1. separation

    private static EngineScore ScoreSeparation()
    {
        var score = new EngineScore { Engine = "separation", Arabic = "محرك الفصل" };
        const double dpi = 300; // مقاس المقارنة: ٤ تصاميم × ٠٫٢٥ ميجا بكسل

        var designs = new List<(string Name, PixelBuffer Image, Rgb? Garment)>
        {
            ("blocks", Design(500, 500, dpi, img =>
            {
                Rect(img, 40, 40, 180, 160, Rgb.FromHex("#C62828"));
                Rect(img, 260, 60, 170, 150, Rgb.FromHex("#1565C0"));
                Rect(img, 60, 260, 200, 170, Rgb.FromHex("#F9A825"));
                Rect(img, 300, 280, 140, 140, Rgb.FromHex("#212121"));
                for (int i = 0; i < 6; i++) Rect(img, 70 + i * 34, 430, 22, 40, Rgb.White);
            }), null),
            ("gradient", Design(500, 500, dpi, img =>
            {
                for (int y = 0; y < 500; y++)
                    for (int x = 0; x < 500; x++)
                    {
                        double t = (x + y) / 1000.0;
                        img.SetRgb(x, y, Rgb.Lerp(Rgb.FromHex("#0D1B4C"), Rgb.FromHex("#F4511E"), t));
                    }
                for (int i = 0; i < 5; i++) Rect(img, 90 + i * 66, 200, 34, 120, Rgb.White);
            }), null),
            ("fine-strokes", Design(500, 500, dpi, img =>
            {
                var colors = new[] { "#B71C1C", "#1B5E20", "#0D47A1", "#F57F17", "#4A148C", "#000000" };
                for (int i = 0; i < colors.Length; i++)
                    for (int k = 0; k < 12; k++)
                        Rect(img, 40 + k * 34, 40 + i * 70, 3, 56, Rgb.FromHex(colors[i]));
            }), null),
            ("dark-garment", Design(500, 500, dpi, img =>
            {
                img.Fill(Rgb.FromHex("#141414"));
                for (int i = 0; i < 6; i++) Rect(img, 60 + i * 60, 180, 30, 130, Rgb.White);
                Rect(img, 150, 340, 200, 90, Rgb.FromHex("#E53935"));
            }), Rgb.FromHex("#141414")),
        };

        int channels = 0, empty = 0, thin = 0, strays = 0, details = 0;
        double faithful = 0, deltaE = 0, totalMs = 0, totalMp = 0, inkPercent = 0;
        bool deterministic = true;

        foreach (var (name, image, garment) in designs)
        {
            var options = new SeparationOptions { Dpi = 600, RemoveBackground = false, TargetChannelCount = 8 };
            if (garment is { } g) options.Garment.Color = g;

            var sw = Stopwatch.StartNew();
            var result = new SeparationEngine().Separate(image, options);
            sw.Stop();
            totalMs += sw.Elapsed.TotalMilliseconds;
            totalMp += image.Width * (double)image.Height / 1_000_000.0;

            var metrics = SeparationMetrics.Compute(result, image, options.Garment.Color);
            channels += metrics.ChannelCount;
            empty += metrics.EmptyChannels;
            thin += metrics.ThinChannels;
            faithful += metrics.FaithfulPercent;
            deltaE += metrics.MeanDeltaE;
            inkPercent += metrics.TotalInkPercent;
            strays += CountStrayFragments(result, image.Dpi);
            details += CountDetailComponents(result, image.Dpi);

            var again = new SeparationEngine().Separate(image, options);
            if (HashChannels(result) != HashChannels(again)) deterministic = false;

            Console.WriteLine($"   · {name}: {metrics.ChannelCount} قناة (فاضية {metrics.EmptyChannels}، رقيقة {metrics.ThinChannels})، وفاء {metrics.FaithfulPercent:0.0}%، ΔE {metrics.MeanDeltaE:0.0}، شظايا {CountStrayFragments(result, image.Dpi)}، تفاصيل {CountDetailComponents(result, image.Dpi)}، حبر {metrics.TotalInkPercent:0.0}%، {sw.Elapsed.TotalMilliseconds:0} مللي");
        }

        int designCount = designs.Count;
        double msPerMp = totalMs / Math.Max(0.001, totalMp);

        score.Metrics.Add(new Metric("empty_channels", empty, "قناة", Higher(-empty, -3, 0), 3, "قنوات فاضية على ٤ تصاميم"));
        score.Metrics.Add(new Metric("stray_fragments", strays, "شظية", Higher(-strays, -40, 0), 2.5, "مكوّنات أصغر من ٠٫٥ مم² في قنوات الألوان/الأسود — بتتحول لنقط عشوائية على الشبلونة (البيضا مستثناة)"));
        score.Metrics.Add(new Metric("faithful_pct", Math.Round(faithful / designCount, 1), "%", Higher(faithful / designCount, 60, 92), 2, "بكسلات مطبوعة في حدود ΔE 5 — المرجع هو التصميم المدخل نفسه، مش مرجع خارجي"));
        score.Metrics.Add(new Metric("mean_delta_e", Math.Round(deltaE / designCount, 1), "ΔE", Lower(deltaE / designCount, 4, 18), 2, "متوسط فرق اللون عن التصميم"));
        score.Metrics.Add(new Metric("ms_per_mp", Math.Round(msPerMp, 0), "ms/MP", Lower(msPerMp, 1500, 6000), 1.5, "سرعة الفصل"));
        score.Metrics.Add(new Metric("deterministic", deterministic ? 1 : 0, "0/1", deterministic ? 100 : 0, 1, "نفس المدخل = نفس المخرج"));
        score.Metrics.Add(new Metric("detail_components", details, "مكوّن", 100, 0, "مكوّنات تفاصيل في القناة البيضا (حروف/هايلايتس) — للعرض، مش عيب"));
        score.Metrics.Add(new Metric("channels_per_design", Math.Round(channels / (double)designCount, 1), "قناة", 100, 0.5, "متوسط عدد الشبلونات"));
        score.Metrics.Add(new Metric("ink_percent", Math.Round(inkPercent / designCount, 1), "%", 100, 0.5, "الحبر الكلي من مساحة التصميم"));
        return score;
    }

    /// <summary>الشظايا = مكوّنات صغيرة في قنوات الألوان/الأسود/الأرضية.
    /// القناة البيضا مستثناة: على التصاميم قليلة الدقة سكتة الحرف الأبيض الرفيع أصغر من
    /// ٠٫٥ مم²، فعدّها «شظايا» بيخلط الرسم بالغبار.</summary>
    private static int CountStrayFragments(SeparationResult result, double dpi)
    {
        double pxAreaMm2 = Math.Pow(25.4 / dpi, 2);
        int total = 0;
        foreach (var ch in result.Channels)
        {
            if (ch.Kind == ChannelKind.White) continue;
            total += CountSmallComponents(ch.Coverage.Data, ch.Coverage.Width, ch.Coverage.Height, 0.5 / pxAreaMm2);
        }
        return total;
    }

    /// <summary>مكوّنات تفاصيل: المكوّنات الصغيرة في القناة البيضا (حروف/هايلايتس) — للعرض بس.</summary>
    private static int CountDetailComponents(SeparationResult result, double dpi)
    {
        double pxAreaMm2 = Math.Pow(25.4 / dpi, 2);
        int total = 0;
        foreach (var ch in result.Channels)
        {
            if (ch.Kind != ChannelKind.White) continue;
            total += CountSmallComponents(ch.Coverage.Data, ch.Coverage.Width, ch.Coverage.Height, 0.5 / pxAreaMm2);
        }
        return total;
    }

    /// <summary>أحجام المكوّنات الأصغر من الحد (بالترتيب التصاعدي) — للتشخيص.</summary>
    private static List<int> SmallComponentSizes(byte[] data, int width, int height, double minPixels)
    {
        var seen = new bool[data.Length];
        var stack = new Stack<int>();
        var sizes = new List<int>();
        for (int i = 0; i < data.Length; i++)
        {
            if (seen[i] || data[i] == 0) continue;
            stack.Clear();
            stack.Push(i);
            seen[i] = true;
            int area = 0;
            while (stack.Count > 0)
            {
                int p = stack.Pop();
                area++;
                int x = p % width, y = p / width;
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dy == 0) continue;
                        int nx = x + dx, ny = y + dy;
                        if ((uint)nx >= (uint)width || (uint)ny >= (uint)height) continue;
                        int q = ny * width + nx;
                        if (!seen[q] && data[q] != 0) { seen[q] = true; stack.Push(q); }
                    }
            }
            if (area < minPixels) sizes.Add(area);
        }
        sizes.Sort();
        return sizes;
    }

    /// <summary>عدد المكوّنات المتصلة (٨ جيران) اللي مساحتها أقل من حد معين بالبكسل.</summary>
    private static int CountSmallComponents(byte[] data, int width, int height, double minPixels)
    {
        var seen = new bool[data.Length];
        var stack = new Stack<int>();
        int small = 0;
        for (int i = 0; i < data.Length; i++)
        {
            if (seen[i] || data[i] == 0) continue;
            stack.Clear();
            stack.Push(i);
            seen[i] = true;
            int area = 0;
            while (stack.Count > 0)
            {
                int p = stack.Pop();
                area++;
                int x = p % width, y = p / width;
                // ٨ جيران زي محرك التنضيف بالظبط: الخط المايل المتصل قطريًا مكوّن واحد،
                // مش سلسلة شظايا. العدّ بـ٤ جيران بيضخّم الرقم على حواف الحروف.
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dy == 0) continue;
                        int nx = x + dx, ny = y + dy;
                        if ((uint)nx >= (uint)width || (uint)ny >= (uint)height) continue;
                        int q = ny * width + nx;
                        if (!seen[q] && data[q] != 0) { seen[q] = true; stack.Push(q); }
                    }
            }
            if (area < minPixels) small++;
        }
        return small;
    }

    private static string HashChannels(SeparationResult result)
    {
        using var sha = SHA256.Create();
        foreach (var ch in result.Channels)
        {
            sha.TransformBlock(ch.Coverage.Data, 0, ch.Coverage.Data.Length, null, 0);
        }
        sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
        return Convert.ToHexString(sha.Hash ?? Array.Empty<byte>());
    }

    // ---------------------------------------------------------------- 2. halftone

    private static EngineScore ScoreHalftone()
    {
        var score = new EngineScore { Engine = "halftone", Arabic = "محرك الهافتون والدرجات" };
        const int dpi = 1200;
        const double lpi = 45;
        int[] levels = { 2, 5, 10, 20, 30, 40, 50, 60, 70, 80, 90, 95, 98 };
        var shapes = new[] { DotShape.Round, DotShape.Ellipse, DotShape.Square, DotShape.Diamond, DotShape.Line };

        double worstToneError = 0, totalToneError = 0, worstMono = 0;
        int monotonicBreaks = 0, toneSamples = 0;
        foreach (var shape in shapes)
        {
            var screen = new HalftoneScreen(dpi, lpi, 45, shape);
            double previous = -1;
            foreach (var level in levels)
            {
                byte coverage = (byte)Math.Round(level / 100.0 * 255);
                double measured = InkShare(screen, coverage) * 100;
                double error = Math.Abs(measured - level);
                worstToneError = Math.Max(worstToneError, error);
                totalToneError += error;
                toneSamples++;
                if (measured < previous - 0.5) monotonicBreaks++;
                previous = measured;
            }
            // ١٠٠٪ لازم يبقى سولد و٠٪ لازم يبقى فاضي
            if (InkShare(screen, 255) < 0.999) monotonicBreaks++;
            if (InkShare(screen, 0) > 0.001) monotonicBreaks++;
        }

        // الدقة الهندسية: الزاوية وعدد الخطوط الفعلي على شبكة البكسل
        double worstAngleError = 0, worstLpiError = 0;
        foreach (var angle in new double[] { 0, 15, 45, 75, 90 })
            foreach (var target in new double[] { 35, 45, 55, 65 })
            {
                var screen = new HalftoneScreen(dpi, target, angle, DotShape.Round);
                double d = Math.Abs(screen.EffectiveAngleDegrees - angle);
                if (d > 90) d = 180 - d;
                worstAngleError = Math.Max(worstAngleError, d);
                worstLpiError = Math.Max(worstLpiError, Math.Abs(screen.EffectiveLpi - target) / target * 100);
            }

        // أصغر نقطة بتثبت على الشبلونة: عند ٢٪ لازم يبقى فيه حبر، وعند ١٪ يفضل مقروء
        var round = new HalftoneScreen(dpi, lpi, 45, DotShape.Round);
        double inkAt2 = InkShare(round, (byte)Math.Round(0.02 * 255));
        double inkAt1 = InkShare(round, (byte)Math.Round(0.01 * 255));

        // منحنى التعويض: هل النقطة المطلوبة تطلع زي ما هي بعد تعويض انتشار الحبر؟
        // مكوّن معلوماتي: إيه اللي بيتغيّر فعلًا لما نطلب ٥٠٪ والحبر بيزيد ٢٠٪؟
        // (مش درجة — بنعرض الرقمين وسايبين الحكم للي بيقرا.)
        var plain50 = InkShare(new HalftoneScreen(dpi, lpi, 45, DotShape.Round), (byte)Math.Round(0.5 * 255)) * 100;
        var gained50 = InkShare(new HalftoneScreen(dpi, lpi, 45, DotShape.Round, 20), (byte)Math.Round(0.5 * 255)) * 100;

        // السرعة: سكرين قناة ١ ميجا بكسل
        var sw = Stopwatch.StartNew();
        int w = 1000, h = 1000, inked = 0;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                if (round.IsInk(x, y, 128)) inked++;
        sw.Stop();

        score.Metrics.Add(new Metric("worst_tone_error", Math.Round(worstToneError, 1), "%", Lower(worstToneError, 1.5, 8), 3, "أكبر فرق بين الدرجة المطلوبة والمطبوعة (٥ أشكال × ١٣ درجة)"));
        score.Metrics.Add(new Metric("mean_tone_error", Math.Round(totalToneError / toneSamples, 2), "%", Lower(totalToneError / toneSamples, 0.6, 4), 2, "متوسط فرق الدرجة"));
        score.Metrics.Add(new Metric("monotonic_breaks", monotonicBreaks, "حالة", Higher(-monotonicBreaks, -3, 0), 2, "الدرجة بتنزل لما تزيد (تدريج مقلوب) أو ٠/١٠٠٪ مش مضبوطين"));
        score.Metrics.Add(new Metric("worst_angle_error", Math.Round(worstAngleError, 2), "°", Lower(worstAngleError, 1.0, 6), 1.5, "فرق الزاوية الفعلية عن المطلوبة"));
        score.Metrics.Add(new Metric("worst_lpi_error", Math.Round(worstLpiError, 1), "%", Lower(worstLpiError, 4, 15), 1.5, "فرق عدد الخطوط الفعلي عن المطلوب"));
        score.Metrics.Add(new Metric("ink_at_2pct", Math.Round(inkAt2 * 100, 2), "%", Higher(inkAt2 * 100, 0.0, 1.4), 1.5, "أصغر نقطة: هل ٢٪ بتطبع فعلًا"));
        score.Metrics.Add(new Metric("ink_at_1pct", Math.Round(inkAt1 * 100, 2), "%", Higher(inkAt1 * 100, 0.0, 0.6), 1, "هل ١٪ بتختفي (مطلوب تختفي عشان متتسدش)"));
        score.Metrics.Add(new Metric("ink_at_50pct", Math.Round(plain50, 1), "%", 100, 0, "اللي بيطبع فعلًا عند طلب ٥٠٪ من غير تعويض"));
        score.Metrics.Add(new Metric("ink_at_50pct_gain20", Math.Round(gained50, 1), "%", 100, 0, "نفس الطلب مع تضخيم نقطة ٢٠٪ — الفرق بين الرقمين هو تحكّم قوة النقطة"));
        score.Metrics.Add(new Metric("ms_per_mp", Math.Round(sw.Elapsed.TotalMilliseconds, 0), "ms/MP", Lower(sw.Elapsed.TotalMilliseconds, 40, 200), 1, "سرعة سكرين قناة ١ ميجا"));
        return score;
    }

    /// <summary>يرسم كل قناة (غير الأرضية) كصورة PNG سودا على أبيض — للمراجعة بالعين.</summary>
    private static void RenderChannels(string file)
    {
        var image = Allam.Separation.Import.RasterImporter.Load(file);
        var options = new SeparationOptions { Dpi = 600, TargetChannelCount = 8 };
        options.Garment.Color = Rgb.FromHex("#12121C");
        var result = new SeparationEngine().Separate(image, options);

        foreach (var ch in result.Channels)
        {
            if (ch.Kind == ChannelKind.Underbase) continue;
            var page = new PixelBuffer(ch.Coverage.Width, ch.Coverage.Height, image.Dpi);
            page.Fill(Rgb.White);
            for (int y = 0; y < page.Height; y++)
                for (int x = 0; x < page.Width; x++)
                    if (ch.Coverage[x, y] > 0) page.SetRgb(x, y, Rgb.Black);

            var path = $"/tmp/ch-{ch.Name.Replace(' ', '-')}.png";
            PngExporter.Save(page, path);
            Console.WriteLine($"{path} — {ch.Name}، تغطية {ch.Coverage.CoveragePercent:0.00}%");
        }
    }

    /// <summary>قناة البيضا قبل/بعد التنضيف كصورتين PNG — تأكيد بالعين مش بالرقم.</summary>
    private static void WhiteBeforeAfter(string file)
    {
        var image = Allam.Separation.Import.RasterImporter.Load(file);
        foreach (var despeckle in new[] { false, true })
        {
            var options = new SeparationOptions { Dpi = 600, TargetChannelCount = 8, Despeckle = despeckle };
            options.Garment.Color = Rgb.FromHex("#12121C");
            var result = new SeparationEngine().Separate(image, options);
            var white = result.Channels.FirstOrDefault(c => c.Kind == ChannelKind.White);
            if (white is null) { Console.WriteLine("مفيش قناة بيضا في التصميم ده"); continue; }

            var page = new PixelBuffer(white.Coverage.Width, white.Coverage.Height, image.Dpi);
            page.Fill(Rgb.White);
            for (int y = 0; y < page.Height; y++)
                for (int x = 0; x < page.Width; x++)
                    if (white.Coverage[x, y] > 0) page.SetRgb(x, y, Rgb.Black);

            var path = $"/tmp/white-{(despeckle ? "after" : "before")}.png";
            PngExporter.Save(page, path);
            int frag = CountSmallComponents(white.Coverage.Data, white.Coverage.Width, white.Coverage.Height,
                0.5 / Math.Pow(25.4 / image.Dpi, 2));
            Console.WriteLine($"{path} — تغطية {white.Coverage.CoveragePercent:0.00}%، شظايا {frag}");
        }
    }

    /// <summary>يقيس تصاميم حقيقية من مجلد: قنوات، فاضية، شظايا، وفاء، ΔE، وحبر كل قناة.</summary>
    private static void RunRealDesigns(string directory)
    {
        var files = Directory.EnumerateFiles(directory)
            .Where(f => f.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                        || f.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)
                        || f.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase)
                        || f.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => f)
            .ToList();

        Console.WriteLine($"# تصاميم حقيقية من {directory} — {files.Count} ملف، 600 DPI، قماش غامق #12121C");
        Console.WriteLine();
        var rows = new List<object>();

        foreach (var file in files)
        {
            var image = file.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)
                ? Allam.Separation.Import.SvgImporter.Load(file, 300)
                : Allam.Separation.Import.RasterImporter.Load(file);

            var options = new SeparationOptions { Dpi = 600, TargetChannelCount = 8 };
            options.Garment.Color = Rgb.FromHex("#12121C");

            var sw = Stopwatch.StartNew();
            var result = new SeparationEngine().Separate(image, options);
            sw.Stop();

            var metrics = SeparationMetrics.Compute(result, image, options.Garment.Color);
            int fragments = CountStrayFragments(result, image.Dpi);
            int details = CountDetailComponents(result, image.Dpi);
            double mp = image.Width * (double)image.Height / 1_000_000.0;

            Console.WriteLine($"## {Path.GetFileName(file)}  ({image.Width}×{image.Height} = {mp:0.00} MP)");
            Console.WriteLine($"   القنوات {metrics.ChannelCount} · فاضية {metrics.EmptyChannels} · رقيقة {metrics.ThinChannels} · شظايا {fragments} · تفاصيل {details} · وفاء {metrics.FaithfulPercent:0.0}% · ΔE {metrics.MeanDeltaE:0.0} · حبر {metrics.TotalInkPercent:0.0}% · {sw.Elapsed.TotalMilliseconds:0} مللي ({sw.Elapsed.TotalMilliseconds / mp:0} مللي/MP)");
            foreach (var w in result.Warnings.GroupBy(w => w.Code))
                Console.WriteLine($"   ⚠ {w.Key} ×{w.Count()}: {w.First().Message}");
            foreach (var ch in metrics.Channels)
            {
                var source = result.Channels.First(c => c.Name == ch.Name);
                int frag = CountSmallComponents(source.Coverage.Data, source.Coverage.Width, source.Coverage.Height,
                    0.5 / Math.Pow(25.4 / image.Dpi, 2));
                var sizes = SmallComponentSizes(source.Coverage.Data, source.Coverage.Width, source.Coverage.Height,
                    0.5 / Math.Pow(25.4 / image.Dpi, 2));
                string dist = sizes.Count == 0 ? "" : $"  أحجام: وسط {sizes[sizes.Count / 2]}، أكبر ١٠٪ ≤ {sizes[(int)(sizes.Count * 0.9)]}، أقصى {sizes[^1]} بكسل";
                Console.WriteLine($"     - {ch.Name,-14} {ch.InkHex}  {ch.Style,-8} {ch.CoveragePercent,6:0.0}%  {ch.InkGrams,8:0.000} جم  شظايا {frag}{dist}");
            }

            rows.Add(new
            {
                file = Path.GetFileName(file),
                width = image.Width,
                height = image.Height,
                mp = Math.Round(mp, 3),
                channels = metrics.ChannelCount,
                empty = metrics.EmptyChannels,
                thin = metrics.ThinChannels,
                fragments,
                detail_components = details,
                faithful_pct = Math.Round(metrics.FaithfulPercent, 1),
                mean_delta_e = Math.Round(metrics.MeanDeltaE, 1),
                ink_percent = Math.Round(metrics.TotalInkPercent, 1),
                ms = Math.Round(sw.Elapsed.TotalMilliseconds, 0),
                ms_per_mp = Math.Round(sw.Elapsed.TotalMilliseconds / mp, 0),
                per_channel = metrics.Channels.Select(c => new
                {
                    name = c.Name,
                    hex = c.InkHex,
                    style = c.Style.ToString(),
                    coverage_pct = c.CoveragePercent,
                    grams = c.InkGrams,
                }),
            });
            Console.WriteLine();
        }

        var outPath = "/tmp/real-designs.json";
        File.WriteAllText(outPath, JsonSerializer.Serialize(rows, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"# JSON: {outPath}");
    }

    private static void HalftoneDiag()
    {
        const int dpi = 1200;
        int[] levels = { 2, 5, 10, 20, 30, 40, 50, 60, 70, 80, 90, 95, 98 };
        Console.WriteLine("LEVEL  " + string.Join(" ", Enum.GetNames<DotShape>().Select(n => n.PadLeft(9))));
        foreach (var level in levels)
        {
            byte coverage = (byte)Math.Round(level / 100.0 * 255);
            var row = Enum.GetValues<DotShape>().Select(shape =>
            {
                var sc = new HalftoneScreen(dpi, 45, 45, shape);
                double measured = InkShare(sc, coverage) * 100;
                return (measured.ToString("0.0") + (Math.Abs(measured - level) > 2 ? "*" : " ")).PadLeft(9);
            });
            Console.WriteLine($"{level,4}%  " + string.Join(" ", row));
        }

        Console.WriteLine("\nLPI / ANGLE (dpi 1200)");
        Console.WriteLine("want angle |  effLpi   err%  | effAngle  err°");
        foreach (var target in new double[] { 35, 40, 45, 50, 55, 65 })
            foreach (var angle in new double[] { 0, 15, 45, 75, 90 })
            {
                var sc = new HalftoneScreen(dpi, target, angle, DotShape.Round);
                double d = Math.Abs(sc.EffectiveAngleDegrees - angle);
                if (d > 90) d = 180 - d;
                Console.WriteLine($"{target,4} {angle,5} | {sc.EffectiveLpi,7:0.0} {Math.Abs(sc.EffectiveLpi - target) / target * 100,5:0.0} | {sc.EffectiveAngleDegrees,8:0.00} {d,5:0.00}   vec {sc.VectorA},{sc.VectorB}");
            }
    }

    private static double InkShare(HalftoneScreen screen, byte coverage, int size = 240)
    {
        int inked = 0;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                if (screen.IsInk(x, y, coverage)) inked++;
        return inked / (double)(size * size);
    }

    // ---------------------------------------------------------------- 3. cost

    private static EngineScore ScoreCost()
    {
        var score = new EngineScore { Engine = "cost", Arabic = "محرك التكلفة" };
        var random = new Random(20261224);
        double maxDiff = 0, maxInvariant = 0, totalJobs = 0;
        int throws = 0;

        for (int i = 0; i < 400; i++)
        {
            int colors = random.Next(1, 6);
            var list = new List<InkColorInput>();
            for (int c = 0; c < colors; c++)
            {
                list.Add(new InkColorInput(
                    c + 1,
                    $"حبر {c + 1}",
                    (decimal)Math.Round(random.NextDouble() * 900, 2),
                    (decimal)Math.Round(random.NextDouble() * 100, 2),
                    (decimal)Math.Round(0.004 + random.NextDouble() * 0.02, 4),
                    (decimal)Math.Round(120 + random.NextDouble() * 600, 2)));
            }

            int qty = random.Next(1, 5000);
            int printed = random.Next(0, 2) == 0 ? 0 : qty + random.Next(-50, 50);
            int defects = random.Next(0, 40);
            decimal film = (decimal)Math.Round(random.NextDouble() * 120, 2);
            decimal emulsion = (decimal)Math.Round(random.NextDouble() * 150, 2);
            decimal wage = (decimal)Math.Round(random.NextDouble() * 6, 3);
            decimal energy = (decimal)Math.Round(random.NextDouble() * 2, 3);
            decimal solvent = (decimal)Math.Round(random.NextDouble() * 1.5, 3);
            decimal other = (decimal)Math.Round(random.NextDouble() * 3, 3);
            decimal waste = (decimal)Math.Round(random.NextDouble() * 400, 2);
            decimal sale = (decimal)Math.Round(5 + random.NextDouble() * 60, 2);

            var input = new PrintingCostInput(qty, Math.Max(printed, 0), defects, list, film, emulsion,
                colors, colors, wage, energy, solvent, other, waste, sale);

            PrintingCostResult result;
            try { result = PrintingCostingService.Calculate(input); }
            catch { throws++; continue; }
            totalJobs++;

            // مرجع مستقل: نفس المعادلة من غير أي تقريب وسطي
            decimal inkPerPiece = 0m, inkTotal = 0m;
            int pieces = Math.Max(input.QtyPrinted, input.QtyRequired);
            foreach (var c in list)
            {
                decimal grams = c.PrintAreaCm2 * (c.CoveragePct / 100m) * c.GramsPerCm2;
                inkPerPiece += grams / 1000m * c.InkPricePerKg;
                inkTotal += grams * pieces / 1000m * c.InkPricePerKg;
            }
            decimal fixedCost = film * colors + emulsion * colors;
            decimal variable = inkPerPiece + wage + energy + solvent + other;
            decimal expectedTotal = fixedCost + variable * pieces + waste;

            maxDiff = Math.Max(maxDiff, (double)Math.Abs(result.TotalCost - expectedTotal));

            // الثوابت الداخلية: الإجمالي = الثابت + المتغير × الكمية + الهوالك
            decimal rebuilt = result.FixedSetupCost + result.VariableCostPerPiece * pieces + result.WasteMaterialsCost;
            maxInvariant = Math.Max(maxInvariant, (double)Math.Abs(rebuilt - result.TotalCost) / Math.Max(1, pieces));

            // تكلفة القطعة السليمة × عددها = الإجمالي (في حدود قرش لكل قطعة)
            if (result.GoodQty > 0)
                maxInvariant = Math.Max(maxInvariant, (double)Math.Abs(result.CostPerGoodPiece * result.GoodQty - result.TotalCost) / Math.Max(1, result.GoodQty));
        }

        var sw = Stopwatch.StartNew();
        int runs = 0;
        for (int i = 0; i < 20000; i++)
        {
            PrintingCostingService.Calculate(new PrintingCostInput(1000, 1000, 20,
                new[] { new InkColorInput(1, "أسود", 120m, 40m, 0.012m, 350m) },
                50m, 70m, 1, 1, 3.5m, 0.5m, 0.4m, 0.6m, 150m, 22m));
            runs++;
        }
        sw.Stop();
        double perSec = runs / sw.Elapsed.TotalSeconds;

        score.Metrics.Add(new Metric("reference_max_diff", Math.Round(maxDiff, 4), "جنيه", Lower(maxDiff, 0.02, 5), 3, "أكبر فرق عن حساب مرجعي مستقل على ٤٠٠ أمر"));
        score.Metrics.Add(new Metric("invariant_max_diff", Math.Round(maxInvariant, 4), "جنيه", Lower(maxInvariant, 0.001, 0.5), 2.5, "الإجمالي = الثابت + المتغير×الكمية + الهوالك"));
        score.Metrics.Add(new Metric("jobs_per_sec", Math.Round(perSec, 0), "أمر/ث", Higher(perSec, 2000, 60000), 1.5, "سرعة الحساب"));
        score.Metrics.Add(new Metric("throwing_inputs", throws, "مدخل", Higher(-throws, -5, 0), 1, "مدخلات صحيحة اترفضت"));
        return score;
    }

    // ---------------------------------------------------------------- 4. inventory

    private static EngineScore ScoreInventory()
    {
        var score = new EngineScore { Engine = "inventory", Arabic = "المخزن" };
        var random = new Random(77);
        double worstDrift = 0;

        for (int run = 0; run < 20; run++)
        {
            decimal qty = (decimal)Math.Round(random.NextDouble() * 500, 3);
            decimal avg = (decimal)Math.Round(10 + random.NextDouble() * 90, 4);
            decimal exactValue = qty * avg; // قيمة مرجعية بدقة ١٠ منازل
            decimal exactQty = qty;

            for (int step = 0; step < 200; step++)
            {
                decimal incoming = (decimal)Math.Round(random.NextDouble() * 300, 3);
                decimal cost = (decimal)Math.Round(5 + random.NextDouble() * 150, 4);
                avg = WacCalculator.NewAverage(qty, avg, incoming, cost);
                exactValue += incoming * cost;
                exactQty += incoming;
                qty += incoming;
            }

            decimal bookValue = WacCalculator.StockValue(qty, avg);
            double drift = exactQty == 0 ? 0 : (double)Math.Abs(bookValue - exactValue) / (double)exactValue * 100;
            worstDrift = Math.Max(worstDrift, drift);
        }

        bool rejectsNegative = false;
        try { WacCalculator.NewAverage(10, 5, -1, 5); } catch { rejectsNegative = true; }
        bool rejectsNegativeCost = false;
        try { WacCalculator.NewAverage(10, 5, 1, -5); } catch { rejectsNegativeCost = true; }

        var sw = Stopwatch.StartNew();
        decimal q = 0, a = 0;
        for (int i = 0; i < 200000; i++)
        {
            a = WacCalculator.NewAverage(q, a, 10, 12.5m);
            q += 10;
        }
        sw.Stop();

        score.Metrics.Add(new Metric("value_drift_200_moves", Math.Round(worstDrift, 3), "%", Lower(worstDrift, 0.02, 1.0), 3, "انحراف قيمة المخزن عن الحساب الدقيق بعد ٢٠٠ حركة"));
        score.Metrics.Add(new Metric("rejects_negative_qty", rejectsNegative ? 1 : 0, "0/1", rejectsNegative ? 100 : 0, 2, "كمية واردة سالبة"));
        score.Metrics.Add(new Metric("rejects_negative_cost", rejectsNegativeCost ? 1 : 0, "0/1", rejectsNegativeCost ? 100 : 0, 1, "تكلفة سالبة"));
        score.Metrics.Add(new Metric("moves_per_sec", Math.Round(200000 / sw.Elapsed.TotalSeconds, 0), "حركة/ث", Higher(200000 / sw.Elapsed.TotalSeconds, 100000, 2000000), 1, "سرعة المتوسط المرجح"));
        return score;
    }

    // ---------------------------------------------------------------- 5. invoices + ETA

    private static EngineScore ScoreInvoice()
    {
        var score = new EngineScore { Engine = "invoice", Arabic = "الفواتير والـETA" };
        var random = new Random(1234);
        double maxTotalGap = 0, maxLineGap = 0, maxDiscountGap = 0;
        int defaultRateUsed = 0, invoices = 0;

        for (int i = 0; i < 300; i++)
        {
            int count = random.Next(1, 9);
            var lines = new List<InvoiceLineInput>();
            for (int l = 0; l < count; l++)
            {
                decimal price = (decimal)Math.Round(5 + random.NextDouble() * 500, 2);
                decimal qty = (decimal)Math.Round(1 + random.NextDouble() * 40, 3);
                decimal discount = random.Next(0, 3) == 0 ? (decimal)Math.Round((decimal)random.NextDouble() * price, 2) : 0m;
                decimal? rate = random.Next(0, 4) switch { 0 => (decimal?)null, 1 => 5m, 2 => 14m, _ => 14m };
                lines.Add(new InvoiceLineInput(l + 1, qty, price, discount, rate));
            }

            var kind = random.Next(0, 3) switch { 0 => DiscountKind.None, 1 => DiscountKind.Percent, _ => DiscountKind.Amount };
            decimal discountValue = kind switch
            {
                DiscountKind.Percent => (decimal)Math.Round(random.NextDouble() * 15, 2),
                DiscountKind.Amount => (decimal)Math.Round(random.NextDouble() * 200, 2),
                _ => 0m,
            };
            decimal addition = (decimal)Math.Round(random.NextDouble() * 60, 2);

            InvoiceResult result;
            try { result = InvoiceCalculator.Calculate(lines, kind, discountValue, addition, 14m, 14m); }
            catch { continue; }
            invoices++;

            maxLineGap = Math.Max(maxLineGap, (double)Math.Abs(result.Lines.Sum(l => l.Net) - result.Subtotal));
            maxLineGap = Math.Max(maxLineGap, (double)Math.Abs(result.Lines.Sum(l => l.Vat) + result.AdditionVat - result.VatAmount));
            maxTotalGap = Math.Max(maxTotalGap, (double)Math.Abs(result.Subtotal + result.AdditionAmount + result.VatAmount - result.Total));
            maxDiscountGap = Math.Max(maxDiscountGap, (double)Math.Abs(result.Lines.Sum(l => l.InvoiceDiscountShare) - result.InvoiceDiscountAmount));

            // هل بارامتر النسبة الافتراضية بيتطبّق أصلًا؟
            if (lines.Any(l => l.VatRatePct is null) && addition == 0m)
            {
                var withDefault = InvoiceCalculator.Calculate(lines, kind, discountValue, addition, 14m, 14m);
                var withoutDefault = InvoiceCalculator.Calculate(lines, kind, discountValue, addition, 14m, 0m);
                if (withDefault.Total != withoutDefault.Total) defaultRateUsed++;
            }
        }

        // فاتورة كل بنودها من غير نسبة: المفروض تاخد الافتراضي ١٤٪
        var zeroRated = InvoiceCalculator.Calculate(
            new[] { new InvoiceLineInput(1, 2m, 100m, 0m, null) }, DiscountKind.None, 0m, 0m, 14m, 14m);
        bool defaultApplied = zeroRated.VatAmount > 0m;

        score.Metrics.Add(new Metric("total_identity_gap", Math.Round(maxTotalGap, 6), "جنيه", Lower(maxTotalGap, 0.0001, 0.01), 3, "الأساس + الإضافة + الضريبة = الإجمالي"));
        score.Metrics.Add(new Metric("line_sum_gap", Math.Round(maxLineGap, 6), "جنيه", Lower(maxLineGap, 0.0001, 0.01), 3, "مجموع البنود = الأساس والضريبة"));
        score.Metrics.Add(new Metric("discount_allocation_gap", Math.Round(maxDiscountGap, 6), "جنيه", Lower(maxDiscountGap, 0.0001, 0.01), 2, "توزيع خصم الفاتورة على البنود"));
        score.Metrics.Add(new Metric("default_vat_rate_applied", defaultApplied ? 1 : 0, "0/1", defaultApplied ? 100 : 0, 3, "فاتورة بنسبة ٠٪ المفروض تاخد نسبة النظام الافتراضية ١٤٪"));
        score.Metrics.Add(new Metric("invoices_measured", invoices, "فاتورة", 100, 0, "عدد الفواتير اللي اتقاست"));
        return score;
    }

    // ---------------------------------------------------------------- 6. reports

    private static EngineScore ScoreReports()
    {
        var score = new EngineScore { Engine = "reports", Arabic = "التقارير" };
        var random = new Random(9);

        // قيود متوازنة: كل قيد مدين = دائن
        var lines = new List<(string Code, decimal Debit, decimal Credit)>();
        decimal totalDebit = 0, totalCredit = 0;
        string[] debitCodes = { "1210", "1301", "1101", "5101", "5201", "4201" };
        string[] creditCodes = { "4101", "2101", "1101" };
        for (int i = 0; i < 50000; i++)
        {
            decimal amount = (decimal)Math.Round(1 + random.NextDouble() * 5000, 2);
            string debit = debitCodes[random.Next(debitCodes.Length)];
            string credit = creditCodes[random.Next(creditCodes.Length)];
            lines.Add((debit, amount, 0m));
            lines.Add((credit, 0m, amount));
            totalDebit += amount;
            totalCredit += amount;
        }

        var sw = Stopwatch.StartNew();
        var statement = FinancialStatements.Summarize(lines, 30);
        sw.Stop();

        decimal expectedNetProfit = statement.NetRevenue - statement.CostOfSales - statement.OperatingExpenses;
        double profitGap = (double)Math.Abs(statement.NetProfit - expectedNetProfit);

        // أعمار الديون: الحدود ٣٠/٦٠/٩٠ والجمع
        var asOf = new DateOnly(2026, 12, 24);
        var documents = new List<(DateOnly?, decimal)>
        {
            (null, 100m), (asOf, 50m), (asOf.AddDays(-30), 70m), (asOf.AddDays(-31), 80m),
            (asOf.AddDays(-60), 90m), (asOf.AddDays(-61), 110m), (asOf.AddDays(-90), 120m),
            (asOf.AddDays(-91), 130m), (asOf.AddDays(5), 60m), (asOf.AddDays(-10), -40m),
        };
        var aging = PartyAging.Bucket(documents, asOf);
        decimal expectedAging = 100 + 50 + 70 + 80 + 90 + 110 + 120 + 130 + 60;
        double agingGap = (double)Math.Abs(aging.Total - expectedAging);
        bool bucketsRight = aging.Current == 210m && aging.Days1To30 == 70m && aging.Days31To60 == 170m
                            && aging.Days61To90 == 230m && aging.Over90 == 130m;

        score.Metrics.Add(new Metric("trial_balance_gap", (double)Math.Abs(totalDebit - totalCredit), "جنيه", Lower((double)Math.Abs(totalDebit - totalCredit), 0.0001, 1), 2, "مدين = دائن على ١٠٠ ألف سطر"));
        score.Metrics.Add(new Metric("net_profit_gap", Math.Round(profitGap, 6), "جنيه", Lower(profitGap, 0.0001, 0.01), 2, "صافي الربح = الإيراد − التكلفة − المصاريف"));
        score.Metrics.Add(new Metric("aging_bucket_gap", Math.Round(agingGap, 4), "جنيه", Lower(agingGap, 0.0001, 1), 2, "مجموع الخانات = إجمالي المديونية"));
        score.Metrics.Add(new Metric("aging_boundaries", bucketsRight ? 1 : 0, "0/1", bucketsRight ? 100 : 0, 2, "٣٠/٦٠/٩٠ يوم على الحدود بالظبط"));
        score.Metrics.Add(new Metric("statement_ms_100k_lines", Math.Round(sw.Elapsed.TotalMilliseconds, 0), "ms", Lower(sw.Elapsed.TotalMilliseconds, 120, 1500), 1.5, "سرعة قائمة الدخل على ١٠٠ ألف سطر"));
        return score;
    }

    // ---------------------------------------------------------------- 7. paper + printing

    private static EngineScore ScorePrint()
    {
        var score = new EngineScore { Engine = "print", Arabic = "الورق والطباعة" };
        var sizes = new (double W, double H)[] { (200, 300), (280, 380), (400, 500), (600, 900), (1000, 1400), (297, 420) };
        int checks = 0, failures = 0;
        var problems = new List<string>();

        foreach (var (dw, dh) in sizes)
        {
            var options = new SeparationOptions { Dpi = 600 };
            var warnings = new List<SeparationWarning>();
            FilmLayout layout;
            try { layout = FilmLayout.Create(dw, dh, options, warnings); }
            catch (Exception ex) { failures++; problems.Add($"{dw}×{dh}: {ex.GetType().Name}"); continue; }

            double margin = options.Film.MarginMm;
            void Check(bool ok, string what)
            {
                checks++;
                if (!ok) { failures++; problems.Add($"{dw}×{dh}: {what}"); }
            }

            Check(layout.PageWidthPx == (int)Math.Round(layout.PageWidthMm * layout.Dpi / 25.4), "أبعاد الصفحة بالبكسل");
            foreach (var tile in layout.Tiles)
            {
                Check(tile.PrintXmm >= margin - 0.01, "التصميم طالع بره الهامش يسار");
                Check(tile.PrintXmm + tile.PrintWidthMm <= layout.PageWidthMm - margin + 0.01, "التصميم طالع بره الهامش يمين");
                Check(tile.PrintYmm >= margin - 0.01, "التصميم طالع بره الهامش فوق");
                Check(tile.PrintYmm + tile.PrintHeightMm <= layout.PageHeightMm - margin + 0.01, "التصميم طالع بره الهامش تحت");
                Check(tile.Marks.Count >= 2, "أقل من علامتين ريجستري");
                foreach (var mark in tile.Marks)
                    Check(mark.CenterXmm >= 0 && mark.CenterXmm <= layout.PageWidthMm
                          && mark.CenterYmm >= 0 && mark.CenterYmm <= layout.PageHeightMm, "علامة ريجستري بره الصفحة");
            }

            // البلاطات بتغطي التصميم كله من غير فجوة
            var columns = layout.Tiles.OrderBy(t => t.Column).ThenBy(t => t.SourceXmm).ToList();
            double coveredTo = 0;
            foreach (var tile in columns.Where(t => t.Row == columns[0].Row))
            {
                Check(tile.SourceXmm <= coveredTo + 0.01, "فجوة بين بلاطتين");
                coveredTo = Math.Max(coveredTo, tile.SourceXmm + tile.SourceWidthMm);
            }
            Check(coveredTo >= dw - 0.5, "التغطية أقل من عرض التصميم");
        }

        // صفحة فيلم حقيقية: الأبعاد + إن الحبر جوه منطقة الطباعة
        var opts = new SeparationOptions { Dpi = 600, RemoveBackground = false };
        var image = Design(400, 400, 300, img => Rect(img, 60, 60, 280, 280, Rgb.FromHex("#1E88E5")));
        var result = new SeparationEngine().Separate(image, opts);
        var channel = result.Channels.First(c => c.Kind != ChannelKind.Underbase);
        var film = FilmRenderer.Render(channel, result.Layout, result.Options);
        checks++;
        if (film.Width != result.Layout.PageWidthPx || film.Height != result.Layout.PageHeightPx)
        { failures++; problems.Add("صفحة الفيلم مقاسها غلط"); }

        // حبر بره منطقة الطباعة (ما عدا علامات الريجستري والليبل)
        int outside = 0;
        int x0 = result.Layout.PrintXPx, y0 = result.Layout.PrintYPx;
        int x1 = x0 + result.Layout.PrintWidthPx, y1 = y0 + result.Layout.PrintHeightPx;
        double pxPerMm = film.Width / result.Layout.PageWidthMm;
        var marks = result.Layout.Marks.Select(m => (X: m.CenterXmm * pxPerMm, Y: m.CenterYmm * pxPerMm)).ToList();
        double marksRadius = (result.Options.Registration.MarkSizeMm + 8) * pxPerMm / 2.0;
        for (int y = 0; y < film.Height; y += 3)
            for (int x = 0; x < film.Width; x += 3)
            {
                if (x >= x0 && x < x1 && y >= y0 && y < y1) continue;
                if (marks.Any(m => Math.Abs(m.X - x) <= marksRadius && Math.Abs(m.Y - y) <= marksRadius)) continue;
                // الليبل في الركن الأعلى شمال
                if (x < 40 * pxPerMm && y < 12 * pxPerMm) continue;
                var c = film.GetRgb(x, y);
                if (c.R < 200 || c.G < 200 || c.B < 200) outside++;
            }
        checks++;
        if (outside > 4000) { failures++; problems.Add($"حبر بره منطقة الطباعة: {outside} بكسل"); }

        double passRate = checks == 0 ? 0 : (checks - failures) * 100.0 / checks;
        score.Metrics.Add(new Metric("layout_checks_passed", Math.Round(passRate, 1), "%", Higher(passRate, 85, 100), 3,
            problems.Count == 0 ? "كل الفحوص نجحت" : string.Join(" · ", problems.Take(4))));
        score.Metrics.Add(new Metric("failures", failures, "فحص", Higher(-failures, -6, 0), 2, "فحوص الورق والطباعة الفاشلة"));
        score.Metrics.Add(new Metric("pixels_outside_print", outside, "بكسل", Higher(-outside, -4000, 0), 1, "حبر بره منطقة الطباعة (كل ٣ بكسل)"));
        return score;
    }
}
