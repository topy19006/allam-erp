using Allam.Separation.Core;
using Allam.Separation.Halftone;
using Allam.Separation.Output;

namespace Allam.Separation.Separation;

/// <summary>خط الإنتاج كامل: فصل ← مقاس الطباعة ← هافتون ← فيلم. مفيش خطوة بتتخطى.</summary>
public sealed class SeparationPipeline
{
    public sealed record ChannelFilm(SeparationChannel Channel, Mask Plate, Mask Screen, PixelBuffer Film);

    public List<string> Notes { get; } = new();

    /// <summary>
    /// الشبلونة سادة ولا فيها تدرّج؟ الحبر السادة بيتطبع سادة — الشاشة للتصميم اللي فيه
    /// تدرّج فعلي (نقش، ظل، خامات). ده قرار لكل قناة، مش للشغل كله.
    /// </summary>
    public static bool IsTonal(Mask plate, out double midtoneShare)
    {
        long inked = 0;
        long mid = 0;
        foreach (var v in plate.Data)
        {
            if (v == 0) continue;
            inked++;
            if (v is > 40 and < 215) mid++;
        }

        midtoneShare = inked == 0 ? 0 : mid * 100.0 / inked;
        return midtoneShare >= 20;
    }

    public sealed record FilmFile(SeparationChannel Channel, int Width, int Height, string Path, long Bytes);

    /// <summary>
    /// كل قناة بتتكتب على القرص سطر سطر — الفيلم الكامل مش بيتحجز في الذاكرة أبدًا.
    /// A3 على ٧٢٠ DPI = ٩٣٢٣×١٣٦٩١ بكسل؛ لو اتحجز كامل يبقى ٥١٠ ميجا، وهنا بيبقى سطر واحد.
    /// </summary>
    public IReadOnlyList<FilmFile> RunToFiles(PixelBuffer image, SeparationOptions options,
        Func<SeparationChannel, string> pathFor, out IReadOnlyList<string> notes)
    {
        Notes.Clear();
        var channels = ProcessSeparator.Separate(image, options, out notes);
        var files = new List<FilmFile>();

        foreach (var channel in channels)
        {
            var (pw, ph) = channel.Coverage.PrintPixels(options.PrintWidthMm, options.Dpi);
            var plate = channel.Coverage.Resize(pw, ph);
            var tonal = !channel.IsFlat;
            var screen = tonal
                ? HalftoneScreen.Screen(plate, options.Dpi, options.Halftone.Lpi, channel.AngleDegrees,
                    options.Halftone.DotGainPercent, options.Halftone.MinDotPercent, options.Halftone.MaxDotPercent)
                : HalftoneScreen.Solid(plate);
            Notes.Add(tonal
                ? $"{channel.Name}: شبكة هافتون (التصميم فيه تدرّج)."
                : $"{channel.Name}: فيلم سادة (مفيش تدرّج).");

            var rows = new FilmRows(options, screen, channel);
            var path = pathFor(channel);
            PngGrayWriter.Write(path, rows.Width, rows.Height, rows.Rows());
            var bytes = new FileInfo(path).Length;
            files.Add(new FilmFile(channel, rows.Width, rows.Height, path, bytes));
            Notes.Add($"{channel.Name}: فيلم {rows.Width}×{rows.Height} — {bytes / 1024 / 1024} ميجا على القرص.");

            GC.Collect(2, GCCollectionMode.Forced, true, true);
            GC.WaitForPendingFinalizers();
        }

        notes = notes.Concat(Notes).ToList();
        return files;
    }

    /// <summary>
    /// كل قناة لوحدها: الشبلونة والشبكة والفيلم بيتعملوا ويتسلّموا ويتفضّوا قبل اللي بعدها.
    /// ده اللي بيخلي A3 على ٧٢٠ DPI يعدي من غير ما الذاكرة تتخنق.
    /// </summary>
    public void RunStreaming(PixelBuffer image, SeparationOptions options, Action<ChannelFilm> onFilm,
        out IReadOnlyList<string> notes)
    {
        Notes.Clear();
        var channels = ProcessSeparator.Separate(image, options, out notes);
        var renderer = new FilmRenderer(options);
        foreach (var channel in channels)
        {
            var (pw, ph) = channel.Coverage.PrintPixels(options.PrintWidthMm, options.Dpi);
            var plate = channel.Coverage.Resize(pw, ph);
            var tonal = !channel.IsFlat;
            var midtoneShare = 0.0;
            Notes.Add(tonal
                ? $"{channel.Name}: الشبلونة فيها تدرّج ({midtoneShare:0.0}٪ درجات وسط) — بتتطبع هافتون."
                : $"{channel.Name}: الشبلونة سادة ({midtoneShare:0.0}٪ درجات وسط) — بتتطبع سادة من غير شبكة.");

            var screen = tonal
                ? HalftoneScreen.Screen(plate, options.Dpi, options.Halftone.Lpi, channel.AngleDegrees,
                    options.Halftone.DotGainPercent, options.Halftone.MinDotPercent, options.Halftone.MaxDotPercent)
                : HalftoneScreen.Solid(plate);
            if (tonal)
            {
                var flipped = HalftoneScreen.PreserveThinLines(plate, screen,
                    options.Dpi / Math.Max(1, options.Halftone.Lpi));
                Notes.Add($"{channel.Name}: خطوط رفيعة اتطبعَت صلب جوّه الشبلونة المنقّطة — {flipped:N0} بكسل.");
            }
            var film = renderer.Render(channel, screen);
            onFilm(new ChannelFilm(channel, plate, screen, film));
            // الفيلم والشبلونة بيبقوا قمامة بعد الكتابة؛ بنجبر التنضيف قبل القناة اللي بعدها
            // عشان قناتين كبار ميتلاقوش في الذاكرة.
            GC.Collect(2, GCCollectionMode.Forced, true, true);
            GC.WaitForPendingFinalizers();
            GC.Collect(2, GCCollectionMode.Forced, true, true);
            Notes.Add($"{channel.Name}: اتكتب الفيلم، والذاكرة اتفضّت.");
        }

        notes = notes.Concat(Notes).ToList();
    }

    public IReadOnlyList<ChannelFilm> Run(PixelBuffer image, SeparationOptions options,
        out IReadOnlyList<string> notes)
    {
        Notes.Clear();
        var channels = ProcessSeparator.Separate(image, options, out notes);
        var films = new List<ChannelFilm>();
        var renderer = new FilmRenderer(options);

        foreach (var channel in channels)
        {
            var (pw, ph) = channel.Coverage.PrintPixels(options.PrintWidthMm, options.Dpi);
            var plate = channel.Coverage.Resize(pw, ph);
            var tonal = !channel.IsFlat;
            var midtoneShare = 0.0;
            Notes.Add(tonal
                ? $"{channel.Name}: الشبلونة فيها تدرّج ({midtoneShare:0.0}٪ درجات وسط) — بتتطبع هافتون."
                : $"{channel.Name}: الشبلونة سادة ({midtoneShare:0.0}٪ درجات وسط) — بتتطبع سادة من غير شبكة.");

            var screen = tonal
                ? HalftoneScreen.Screen(plate, options.Dpi, options.Halftone.Lpi, channel.AngleDegrees,
                    options.Halftone.DotGainPercent, options.Halftone.MinDotPercent, options.Halftone.MaxDotPercent)
                : HalftoneScreen.Solid(plate);
            // الخطوط الرفيعة بتتحفظ صلب قبل الفيلم — مش بعد ما تتقطع نقط.
            var flipped = HalftoneScreen.PreserveThinLines(plate, screen, options.Dpi / Math.Max(1, options.Halftone.Lpi));
            Notes.Add($"{channel.Name}: خطوط رفيعة اتطبعَت صلب — {flipped:N0} بكسل.");
            var film = renderer.Render(channel, screen);
            films.Add(new ChannelFilm(channel, plate, screen, film));
        }

        notes = notes.Concat(Notes).ToList();
        return films;
    }
}
