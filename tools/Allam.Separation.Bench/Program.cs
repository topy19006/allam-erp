using System.Diagnostics;
using System.Globalization;
using Allam.Separation.Colors;
using Allam.Separation.Core;
using Allam.Separation.Separation;
using Allam.Separation.Trace;

namespace Allam.Separation.Bench;

/// <summary>
/// حزمة قياس محرك فصل التصميمات. كل تشغيل بيقيس مقاس واحد (عملية واحدة) عشان
/// PeakWorkingSet64 يبقى رقم العملية ده بس، مش أقصى حاجة حصلت في مقاس أكبر قبله.
///
///   dotnet run -c Release --project tools/Allam.Separation.Bench -- --mp 21
///   dotnet run -c Release --project tools/Allam.Separation.Bench -- --mp 57 --budget-mb 512
///   dotnet run -c Release --project tools/Allam.Separation.Bench -- --size 8400x6800 --stage separate
/// </summary>
public static class Program
{
    public static int Main(string[] args)
    {
        var cli = Cli.Parse(args);
        if (!string.IsNullOrWhiteSpace(cli.ImagePath)) return RunImage(cli);
        if (cli.Help)
        {
            Console.WriteLine(Cli.Usage);
            return 0;
        }

        double mp = cli.Megapixels;
        (int width, int height) = SizeFor(mp, cli.Width, cli.Height);
        long pixels = (long)width * height;
        double dpi = cli.Dpi;

        long availableBytes = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        long limitBytes = cli.BudgetMb > 0 ? cli.BudgetMb * 1024L * 1024L : availableBytes;

        Console.WriteLine($"# مقاس {width}×{height} = {Mp(pixels):0.0} مليون بكسل، {dpi:0} DPI، تصميم {width / dpi * 25.4:0}×{height / dpi * 25.4:0} مم");
        Console.WriteLine($"# ميزانية الذاكرة: {(cli.BudgetMb > 0 ? cli.BudgetMb + " ميجا (صريحة)" : "المتاح على الجهاز " + Mb(availableBytes) + " ميجا")}");

        var image = BenchDesign.Create(width, height, dpi, cli.Colors);
        Console.WriteLine($"# التصميم اتولّد: {BenchDesign.ShapeCount} شكل، {BenchDesign.PathCount} مسار، ذاكرة العملية {Mb(Environment.WorkingSet)} ميجا");

        int paths = -1, channels = -1;
        string? traceNote = null, separateNote = null;
        long traceMs = 0, separateMs = 0;
        long reservedPeakMb = 0, measuredPeakMb = 0;
        bool budgetHit = false;

        if (cli.Stage is "trace" or "both")
        {
            var sw = Stopwatch.StartNew();
            try
            {
                var trace = AutoTracer.Trace(image, new AutoTraceOptions
                {
                    MaxColors = cli.Colors,
                    MemoryBudgetMb = cli.BudgetMb,
                    DetectGradient = false,
                });
                paths = trace.PathCount;
                traceNote = $"{trace.ColorCount} لون، {trace.ShapeCount} شكل";
            }
            catch (Exception ex) when (IsBudgetException(ex))
            {
                budgetHit = true;
                traceNote = "BUDGET: " + ex.Message;
            }
            traceMs = sw.ElapsedMilliseconds;
            Console.WriteLine($"# التتبع: {traceMs} ms، مسارات {paths}{(traceNote is null ? "" : "، " + traceNote)}، ذاكرة {Mb(Environment.WorkingSet)} ميجا");
        }

        if (cli.Stage is "separate" or "both")
        {
            var options = new SeparationOptions
            {
                Dpi = dpi,
                TargetChannelCount = cli.Colors,
                MemoryBudgetMb = cli.BudgetMb,
                DetectGradient = false,
            };
            options.Garment.Color = new Rgb(18, 18, 28);   // خام غامق: الأرضية والتخويش شغالين
            options.Underbase.Enabled = true;
            options.Choke.Enabled = true;

            var sw = Stopwatch.StartNew();
            try
            {
                var result = new SeparationEngine().Separate(image, options);
                channels = result.Channels.Count;
                long inked = result.Channels.Sum(c => c.InkedPixels);
                if (result.Memory is { } memory)
                {
                    reservedPeakMb = (long)memory.PeakMegabytes;
                    measuredPeakMb = memory.MeasuredPeakBytes / (1024 * 1024);
                }
                separateNote = $"{channels} قناة ({inked:N0} بكسل حبر){(result.Underbase is null ? "" : " + أرضية")}" +
                                $"، العدّاد حجز {reservedPeakMb} ميجا (فعلي {measuredPeakMb} ميجا)";
            }
            catch (Exception ex) when (IsBudgetException(ex))
            {
                budgetHit = true;
                separateNote = "BUDGET: " + ex.Message;
            }
            separateMs = sw.ElapsedMilliseconds;
            Console.WriteLine($"# الفصل: {separateMs} ms، {separateNote}، ذاكرة {Mb(Environment.WorkingSet)} ميجا");
        }

        var process = Process.GetCurrentProcess();
        process.Refresh();
        long peak = process.PeakWorkingSet64;
        long totalMs = traceMs + separateMs;
        bool withinCap = !budgetHit && (limitBytes <= 0 || peak <= limitBytes);

        Console.WriteLine();
        Console.WriteLine("| المقاس (بكسل) | مليون بكسل | المسارات | القنوات | الزمن (ث) | أقصى ذاكرة فعلية (ميجا) | السقف |");
        Console.WriteLine("| --- | --- | --- | --- | --- | --- | --- |");
        Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
            "| {0}×{1} | {2:0.0} | {3} | {4} | {5:0.0} | {6} | {7} |",
            width, height, Mp(pixels),
            paths >= 0 ? paths.ToString(CultureInfo.InvariantCulture) : (budgetHit ? "سقف" : "-"),
            channels >= 0 ? channels.ToString(CultureInfo.InvariantCulture) : (budgetHit ? "سقف" : "-"),
            totalMs / 1000.0, Mb(peak),
            limitBytes > 0 ? Mb(limitBytes) + (withinCap ? " ✓" : " ✗") : "-"));

        if (cli.Json)
            Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new
            {
                width,
                height,
                pixels,
                megapixels = Math.Round(Mp(pixels), 2),
                dpi,
                paths,
                channels,
                traceMs,
                separateMs,
                totalMs,
                peakWorkingSetMb = Mb(peak),
                reservedPeakMb,
                measuredPeakMb,
                budgetMb = cli.BudgetMb > 0 ? cli.BudgetMb : (int)(availableBytes / (1024 * 1024)),
                budgetHit,
                withinCap,
                traceNote,
                separateNote,
            }));

        // السقف عدّى = نتيجة مقبولة (استثناء واضح)، مش فشل تشغيل.
        return 0;
    }

    /// <summary>تشغيل على صورة حقيقية: جدول القنوات + عدد الأقواس في كل قناة (تقطّع الحلقة).</summary>
    private static int RunImage(Cli cli)
    {
        var image = Allam.Separation.Import.RasterImporter.Load(cli.ImagePath!, cli.Dpi > 0 ? cli.Dpi : null);
        Console.WriteLine($"# صورة {image.Width}×{image.Height}، {image.Dpi:0} DPI، {image.WidthMm:0}×{image.HeightMm:0} مم");

        var options = new SeparationOptions
        {
            Dpi = cli.Dpi > 0 ? cli.Dpi : 300,
            TargetChannelCount = cli.Colors,
            MemoryBudgetMb = cli.BudgetMb,
            DetectGradient = false,
        };
        options.Garment.Color = new Rgb(240, 240, 240);

        var result = new SeparationEngine().Separate(image, options);
        Console.WriteLine();
        Console.WriteLine("| القناة | النوع | بكسل الحبر | الأقواس | أكبر قوس |");
        Console.WriteLine("| --- | --- | --- | --- | --- |");
        foreach (var channel in result.Channels)
        {
            var contours = Allam.Separation.Trace.ContourTracer.Trace(channel.Coverage, 4);
            var arcs = contours.Where(c => !c.IsHole).ToList();
            double largest = arcs.Count == 0 ? 0 : arcs.Max(a => a.AreaPx2);
            Console.WriteLine($"| {channel.Name} | {channel.Kind} | {channel.InkedPixels:N0} | {arcs.Count} | {largest:N0} |");
        }
        Console.WriteLine($"# {result.Channels.Count} قناة، {result.Warnings.Count} تحذير");
        return 0;
    }

    private static bool IsBudgetException(Exception ex) =>
        ex is SeparationMemoryBudgetException ||
        (ex.InnerException is not null && IsBudgetException(ex.InnerException));

    private static (int Width, int Height) SizeFor(double mp, int width, int height)
    {
        if (width > 0 && height > 0) return (width, height);
        long target = (long)Math.Round(mp * 1_000_000);
        // نسبة ٤:٣ زي أغلب تصاميم التيشرتات الكبيرة
        int w = (int)Math.Round(Math.Sqrt(target * 4.0 / 3.0));
        int h = (int)Math.Round((double)target / w);
        return (w, h);
    }

    private static double Mp(long pixels) => pixels / 1_000_000.0;

    private static long Mb(long bytes) => bytes / (1024 * 1024);
}

internal sealed class Cli
{
    public double Megapixels { get; private set; } = 21;
    public int Width { get; private set; }
    public int Height { get; private set; }
    public double Dpi { get; private set; } = 300;
    public int BudgetMb { get; private set; }
    public int Colors { get; private set; } = 7;
    public string Stage { get; private set; } = "both";
    public bool Json { get; private set; }
    public bool Help { get; private set; }
    public string? ImagePath { get; private set; }

    public const string Usage = """
        حزمة قياس محرك الفصل:
          --mp <رقم>          المقاس بالمليون بكسل (افتراضي 21)
          --size <WxH>        المقاس بالبكسل مباشرة (بيتغلب على --mp)
          --dpi <رقم>         دقة التصميم (افتراضي 300)
          --budget-mb <رقم>   ميزانية الذاكرة بالميجا (0 = المتاح على الجهاز)
          --colors <رقم>      عدد الألوان/الشبلونات المطلوب (افتراضي 7)
          --stage <both|trace|separate>
          --json              طباعة صف JSON كمان
        """;

    public static Cli Parse(string[] args)
    {
        var cli = new Cli();
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--mp": cli.Megapixels = double.Parse(args[++i], CultureInfo.InvariantCulture); break;
                case "--size":
                    var parts = args[++i].Split('x', 'X');
                    cli.Width = int.Parse(parts[0], CultureInfo.InvariantCulture);
                    cli.Height = int.Parse(parts[1], CultureInfo.InvariantCulture);
                    break;
                case "--dpi": cli.Dpi = double.Parse(args[++i], CultureInfo.InvariantCulture); break;
                case "--budget-mb": cli.BudgetMb = int.Parse(args[++i], CultureInfo.InvariantCulture); break;
                case "--colors": cli.Colors = int.Parse(args[++i], CultureInfo.InvariantCulture); break;
                case "--stage": cli.Stage = args[++i]; break;
                case "--image": cli.ImagePath = args[++i]; break;
                case "--json": cli.Json = true; break;
                case "--help" or "-h": cli.Help = true; break;
            }
        }
        return cli;
    }
}

/// <summary>
/// تصميم اختبار حتمي: شبكة موتيفات بألوان سادة على خلفية شفافة. الشكل بيتوزّع على مساحة
/// التصميم بنسب ثابتة، فعدد المسارات يفضل هو هو في كل المقاسات — الأرقام تبقى مقارنة زي
/// بعضها، وأي اختلاف في عدد المسارات معناه إن الفصل اتغير.
/// </summary>
internal static class BenchDesign
{
    public const int ShapeCount = 10 * 8 * 2;   // مربعات + حلقات
    public const int PathCount = 10 * 8 * 2 + 1; // + إطار التصميم

    private static readonly Rgb[] Inks =
    {
        new(0, 0, 0),        // أسود
        new(240, 210, 120),  // كريمي
        new(250, 200, 30),   // أصفر
        new(230, 60, 120),   // بمبي
        new(30, 90, 200),    // أزرق
        new(40, 140, 90),    // أخضر
        new(120, 60, 160),   // بنفسجي
        new(200, 40, 40),    // أحمر
    };

    public static PixelBuffer Create(int width, int height, double dpi, int colors)
    {
        var buffer = new PixelBuffer(width, height, dpi);
        // الخلفية شفافة (كل الأصفار) — زي تصميم مصدّر من إليستريتور.
        int cols = 10, rows = 8;
        double cellW = width / (double)cols, cellH = height / (double)rows;
        int inkCount = Math.Clamp(colors, 1, Inks.Length);

        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                var ink = Inks[(r * cols + c) % inkCount];
                int cx = (int)((c + 0.5) * cellW);
                int cy = (int)((r + 0.5) * cellH);
                int box = (int)(Math.Min(cellW, cellH) * 0.56);
                if ((r + c) % 2 == 0)
                {
                    FillRect(buffer, cx - box / 2, cy - box / 2, box, box, ink);
                }
                else
                {
                    // حلقة: فتحة جوّه الشكل (بتختبر الفتحات في التتبع والقنوات في الفصل)
                    FillRing(buffer, cx, cy, box / 2, Math.Max(2, box / 6), ink);
                }
            }
        }

        // إطار رفيع حوالين التصميم
        int margin = Math.Max(2, (int)(Math.Min(width, height) * 0.01));
        int stroke = Math.Max(1, margin / 3);
        FillRect(buffer, margin, margin, width - margin * 2, stroke, Inks[0]);
        FillRect(buffer, margin, height - margin - stroke, width - margin * 2, stroke, Inks[0]);
        FillRect(buffer, margin, margin, stroke, height - margin * 2, Inks[0]);
        FillRect(buffer, width - margin - stroke, margin, stroke, height - margin * 2, Inks[0]);

        return buffer;
    }

    private static void FillRect(PixelBuffer buffer, int x0, int y0, int w, int h, Rgb color)
    {
        int x1 = Math.Min(buffer.Width, x0 + w);
        int y1 = Math.Min(buffer.Height, y0 + h);
        int xs = Math.Max(0, x0), ys = Math.Max(0, y0);
        if (x1 <= xs || y1 <= ys) return;

        var row = new byte[(x1 - xs) * 4];
        for (int i = 0; i < row.Length; i += 4)
        {
            row[i] = color.B;
            row[i + 1] = color.G;
            row[i + 2] = color.R;
            row[i + 3] = 255;
        }
        for (int y = ys; y < y1; y++)
            Buffer.BlockCopy(row, 0, buffer.Data, buffer.Offset(xs, y), row.Length);
    }

    private static void FillRing(PixelBuffer buffer, int cx, int cy, int outer, int thickness, Rgb color)
    {
        int inner = Math.Max(0, outer - thickness);
        int y0 = Math.Max(0, cy - outer), y1 = Math.Min(buffer.Height - 1, cy + outer);
        for (int y = y0; y <= y1; y++)
        {
            int dy = y - cy;
            double outerHalf = Math.Sqrt(Math.Max(0.0, (double)outer * outer - (double)dy * dy));
            double innerHalf = Math.Abs(dy) < inner
                ? Math.Sqrt((double)inner * inner - (double)dy * dy)
                : 0;
            int left = (int)Math.Round(cx - outerHalf), right = (int)Math.Round(cx + outerHalf);
            int gapLeft = (int)Math.Round(cx - innerHalf), gapRight = (int)Math.Round(cx + innerHalf);
            FillRect(buffer, left, y, Math.Max(0, gapLeft - left), 1, color);
            FillRect(buffer, gapRight + 1, y, Math.Max(0, right - gapRight), 1, color);
        }
    }
}
