using System.Globalization;
using Allam.Separation.Colors;
using Allam.Separation.Core;
using Allam.Separation.Output;
using Allam.Separation.Pipeline;
using Allam.Separation.Separation;

namespace Allam.Separation.Cli;

/// <summary>
/// أداة سطر أوامر بتشغّل مسار الفصل الكامل على تصميم وتطلّع الأفلام والمعاينة والتقرير.
/// الاستخدام:
///   dotnet run --project src/Allam.Separation.Cli -- --input design.jpg --out out/ [--width-mm 280] [--dpi 300]
///        [--garment #101018] [--choke 0.5] [--colors 6] [--lpi 45]
/// </summary>
public static class Program
{
    public static int Main(string[] args)
    {
        var opts = ParseArgs(args);
        if (!opts.TryGetValue("input", out var input) || string.IsNullOrWhiteSpace(input))
        {
            Console.Error.WriteLine("لازم --input لمسار الصورة.");
            return 2;
        }

        var outDir = opts.GetValueOrDefault("out", Path.Combine(Path.GetTempPath(), "allam-separation"));
        Directory.CreateDirectory(outDir);
        var filmsDir = Path.Combine(outDir, "films");
        Directory.CreateDirectory(filmsDir);

        var options = new SeparationPipelineOptions
        {
            TargetWidthMm = ParseDouble(opts, "width-mm", 280),
            FilmDirectory = filmsDir,
            RenderFilms = true,
        };

        options.Separation.Dpi = ParseDouble(opts, "dpi", 300) ?? 300;
        options.Separation.TargetChannelCount = (int)(ParseDouble(opts, "colors", 6) ?? 6);
        options.Separation.Halftone.Lpi = ParseDouble(opts, "lpi", 45) ?? 45;
        options.Separation.UnderbaseChokeMm = ParseDouble(opts, "choke", SeparationOptions.DefaultUnderbaseChokeMm);
        options.Separation.Garment.Color = Rgb.FromHex(opts.GetValueOrDefault("garment", "#101018")!);
        options.Separation.Garment.AutoUnderbase = true;
        if (string.Equals(opts.GetValueOrDefault("film"), "A3Plus", StringComparison.OrdinalIgnoreCase))
            options.Separation.Film.Size = FilmSizeKind.A3Plus;

        Console.WriteLine($"== {Path.GetFileName(input)} ==");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var result = SeparationPipeline.Run(input!, options);
        clock.Stop();

        File.WriteAllText(Path.Combine(outDir, "report.txt"), result.Report());

        PngExporter.Save(result.Source, Path.Combine(outDir, "01-source.png"));
        if (result.Preview is not null)
            PngExporter.Save(result.Preview, Path.Combine(outDir, "02-preview.png"));

        Console.WriteLine(result.Report());
        Console.WriteLine($"الأفلام: {result.Films.Count} — الزمن الكلي {clock.Elapsed.TotalSeconds:0.0} ثانية");

        double designAreaPx = result.Channels.Count == 0
            ? 1
            : (double)result.Channels[0].Coverage.Width * result.Channels[0].Coverage.Height;
        foreach (var channel in result.Channels)
        {
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "  {0:00} {1,-14} {2}  {3,-8} تغطية {4,6:0.0}%  زاوية {5,5:0.#}°  LPI {6:0}",
                channel.PressOrder, channel.Name, channel.InkColor.ToHex(), channel.Style,
                channel.CoveragePercentOfDesign(designAreaPx), channel.AngleDegrees, channel.Lpi));
        }

        foreach (var warning in result.Separation.Warnings.Where(w => w.Severity != WarningSeverity.Info).Take(12))
            Console.WriteLine($"  ! {warning.Code}: {warning.Message}");
        Console.WriteLine($"  حبر كل فيلم: " + string.Join("، ", result.Channels.Select(c =>
            $"{c.Name} {c.Coverage.CountNonZero() * 100.0 / Math.Max(1, (double)c.Coverage.Width * c.Coverage.Height):0.0}%")));

        Console.WriteLine($"خرج في: {outDir}");
        return 0;
    }

    private static Dictionary<string, string?> ParseArgs(string[] args)
    {
        var map = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (!arg.StartsWith("--", StringComparison.Ordinal)) continue;
            var key = arg[2..];
            string? value = null;
            if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
                value = args[++i];
            map[key] = value;
        }
        return map;
    }

    private static double? ParseDouble(Dictionary<string, string?> map, string key, double? fallback)
        => map.TryGetValue(key, out var raw) && double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            ? value
            : fallback;
}
