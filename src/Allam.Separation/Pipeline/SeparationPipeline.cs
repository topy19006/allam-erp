using System.Diagnostics;
using System.Globalization;
using System.Text;
using Allam.Separation.Colors;
using Allam.Separation.Core;
using Allam.Separation.Import;
using Allam.Separation.Output;
using Allam.Separation.Separation;
using Allam.Separation.Trace;

namespace Allam.Separation.Pipeline;

/// <summary>خطوات المسار الرسمي — بنفس ترتيب محمد، والنتيجة بتقول كل خطوة اتنفذت ولا لأ.</summary>
public enum SeparationStage
{
    Import,
    Vectorize,
    RemoveBackground,
    CountColors,
    BuildChannels,
    Underbase,
    Choke,
    PressOrder,
    Films,
}

public sealed record SeparationStageResult(
    SeparationStage Stage,
    string Title,
    bool Ran,
    double ElapsedMs,
    string Summary,
    IReadOnlyDictionary<string, string> Data)
{
    public override string ToString() =>
        $"{(Ran ? "✔" : "—")} {Title}: {Summary} ({ElapsedMs:0} ms)";
}

/// <summary>فيلم واحد جاهز: قناة على صفحة فيلم كاملة بالريجستري.</summary>
public sealed record SeparationFilm(string Channel, int PressOrder, int TileIndex, PixelBuffer Page, string? Path)
{
    public int Width => Page.Width;
    public int Height => Page.Height;
}

public sealed class SeparationPipelineOptions
{
    public SeparationOptions Separation { get; set; } = new();
    public AutoTraceOptions Trace { get; set; } = new();
    public VectorBackgroundOptions Background { get; set; } = new();

    /// <summary>عرض التصميم المطبوع بالمليمتر. null = نستخدم DPI الملف (أو ٣٠٠).</summary>
    public double? TargetWidthMm { get; set; }

    /// <summary>
    /// أقل نصيب لحبر عشان ياخد شبلونة لوحده (٠..١). أي لون أقل من كده بيتضم لأقرب لون
    /// بدل ما يبقى قناة فاضية أو شبه فاضية. الافتراضي ١٪ — ده اللي بيمنع ٦–٧ قنوات فيهم فاضي.
    /// </summary>
    public double MinInkShare { get; set; } = 0.01;

    /// <summary>يرسم صفحات الأفلام فعليًا (تقدر تقفلها لو عايز القنوات بس).</summary>
    public bool RenderFilms { get; set; } = true;

    /// <summary>يحفظ كل فيلم PNG في المجلد ده (null = مش بيحفظ).</summary>
    public string? FilmDirectory { get; set; }

    public SeparationPipelineOptions Clone() => new()
    {
        Separation = Separation,
        Trace = Trace,
        Background = Background.Clone(),
        TargetWidthMm = TargetWidthMm,
        MinInkShare = MinInkShare,
        RenderFilms = RenderFilms,
        FilmDirectory = FilmDirectory,
    };
}

public sealed class SeparationPipelineResult
{
    public required PixelBuffer Source { get; init; }
    /// <summary>الفيكتور بعد إزالة الخلفية — هو اللي اتعدّت ألوانه.</summary>
    public required VectorDocument Artwork { get; init; }
    public required SeparationResult Separation { get; init; }
    public required IReadOnlyList<SeparationStageResult> Stages { get; init; }
    public IReadOnlyList<SeparationFilm> Films { get; init; } = Array.Empty<SeparationFilm>();
    public IReadOnlyList<VectorInkGroup> Inks { get; init; } = Array.Empty<VectorInkGroup>();
    public Rgb? BackgroundColor { get; init; }
    public PixelBuffer? Preview { get; init; }

    public IReadOnlyList<SeparationChannel> Channels => Separation.Channels;
    public int FilmCount => Channels.Count;
    public SeparationChannel? Underbase => Separation.Underbase;

    /// <summary>ملخّص عربي للمسار كله — ده اللي بيتعرض للمستخدم في الشاشة.</summary>
    public string Report()
    {
        var sb = new StringBuilder();
        sb.AppendLine("مسار فصل التصميم — كل خطوة ونتيجتها:");
        foreach (var stage in Stages)
            sb.AppendLine(CultureInfo.InvariantCulture, $"  {(stage.Ran ? "✔" : "—")} {stage.Title}: {stage.Summary} ({stage.ElapsedMs:0} ms)");
        sb.AppendLine();
        sb.AppendLine(CultureInfo.InvariantCulture,
            $"عدد الألوان النهائي: {FilmCount} فيلم (الأرضية {(Underbase is null ? "مقفولة" : "أول فيلم")}).");
        foreach (var channel in Channels)
            sb.AppendLine(CultureInfo.InvariantCulture,
                $"  {channel.PressOrder:00} {channel.Name} {channel.InkColor.ToHex()} — {channel.Style}، تغطية {channel.InkedPixels:N0} بكسل.");
        sb.AppendLine(CultureInfo.InvariantCulture, $"حبر القطعة: {Separation.Ink.TotalInkGrams:0.##} جم على {Separation.Ink.DesignAreaCm2:0.#} سم².");
        return sb.ToString();
    }
}

/// <summary>
/// المسار الكامل من الصورة لآخر فيلم، بالترتيب الرسمي:
/// رفع ← فيكتور ← إزالة خلفية ← عدّ ألوان ← قناة لكل لون ← أرضية أول فيلم (تضييق من المستخدم)
/// ← علامات ريجستري أعلى/أسفل على خط المنتصف ← ترتيب البرس: أرضية ثم ألوان ثم أسود آخر.
/// </summary>
public static class SeparationPipeline
{
    public static SeparationPipelineResult Run(string path, SeparationPipelineOptions? options = null, double? dpiOverride = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        options ??= new SeparationPipelineOptions();
        var image = RasterImporter.Load(path, dpiOverride);
        return Run(image, options, path);
    }

    public static SeparationPipelineResult Run(byte[] bytes, SeparationPipelineOptions? options = null, string? sourceName = null)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        options ??= new SeparationPipelineOptions();
        var dpi = options.Separation.Dpi;
        var image = RasterImporter.Decode(bytes, dpi);
        return Run(image, options, sourceName);
    }

    public static SeparationPipelineResult Run(PixelBuffer image, SeparationPipelineOptions? options = null, string? sourceName = null)
    {
        ArgumentNullException.ThrowIfNull(image);
        options ??= new SeparationPipelineOptions();
        var sep = options.Separation;
        var stages = new List<SeparationStageResult>();
        var warnings = new List<SeparationWarning>();

        // ١) رفع الصورة
        var clock = Stopwatch.StartNew();
        var source = image;
        if (options.TargetWidthMm is > 0)
        {
            double widthMm = options.TargetWidthMm!.Value;
            double dpi = image.Width * 25.4 / widthMm;
            source = image.WithDpi(dpi);
        }
        clock.Stop();
        stages.Add(Stage(SeparationStage.Import, "١. رفع الصورة", true, clock,
            $"{source.Width}×{source.Height} بكسل عند {source.Dpi:0.#} DPI = {source.WidthMm:0.#}×{source.HeightMm:0.#} مم",
            new Dictionary<string, string>
            {
                ["file"] = sourceName ?? "(ذاكرة)",
                ["pixels"] = $"{source.Width}x{source.Height}",
                ["dpi"] = source.Dpi.ToString("0.#", CultureInfo.InvariantCulture),
                ["widthMm"] = source.WidthMm.ToString("0.#", CultureInfo.InvariantCulture),
                ["heightMm"] = source.HeightMm.ToString("0.#", CultureInfo.InvariantCulture),
            }));

        // ٢) تحويل لفيكتور — قبل إزالة الخلفية (ترتيب محمد)
        clock.Restart();
        var traceOptions = PrepareTraceOptions(options, source);
        var traced = AutoTracer.Trace(source, traceOptions);
        clock.Stop();
        stages.Add(Stage(SeparationStage.Vectorize, "٢. تحويل لفيكتور", true, clock,
            $"{traced.ColorCount} لون، {traced.ShapeCount} شكل، {traced.PathCount} مسار",
            new Dictionary<string, string>
            {
                ["colors"] = traced.ColorCount.ToString(CultureInfo.InvariantCulture),
                ["shapes"] = traced.ShapeCount.ToString(CultureInfo.InvariantCulture),
                ["paths"] = traced.PathCount.ToString(CultureInfo.InvariantCulture),
                ["lineArt"] = traced.LineArtDetected ? "نعم" : "لا",
                ["inkAreaMm2"] = traced.InkAreaMm2.ToString("0.#", CultureInfo.InvariantCulture),
            }));
        foreach (var note in traced.Notes)
            warnings.Add(new SeparationWarning(WarningSeverity.Info, "TRACE_NOTE", note));

        if (traced.Document.Shapes.Count == 0)
            throw new InvalidOperationException("التتبع مطلعش أي شكل — الصورة فاضية أو مش فيها تصميم واضح.");

        // ٣) إزالة الخلفية — على الفيكتور، بعد التتبع
        clock.Restart();
        var background = VectorBackgroundRemover.Remove(traced.Document, source, options.Background);
        clock.Stop();
        var artwork = background.Document;
        stages.Add(Stage(SeparationStage.RemoveBackground, "٣. إزالة الخلفية", background.BackgroundColor is not null, clock,
            background.BackgroundColor is null
                ? "مفيش خلفية سادة اتكشفت — التصميم كامل"
                : $"الخلفية {background.BackgroundColor.Value.ToHex()} — اتشال {background.ShapesRemoved} شكل ({background.RemovedShare:P0} من المساحة)",
            new Dictionary<string, string>
            {
                ["backgroundColor"] = background.BackgroundColor?.ToHex() ?? "(مفيش)",
                ["shapesRemoved"] = background.ShapesRemoved.ToString(CultureInfo.InvariantCulture),
                ["removedShare"] = background.RemovedShare.ToString("P1", CultureInfo.InvariantCulture),
            }));
        foreach (var note in background.Notes)
            warnings.Add(new SeparationWarning(WarningSeverity.Info, "BACKGROUND_NOTE", note));

        // ٤) عدّ الألوان
        clock.Restart();
        var inks = VectorChannelBuilder.CountColors(
            artwork,
            Math.Clamp(sep.TargetChannelCount, 1, sep.MaxChannels),
            Math.Clamp(Math.Max(sep.MinChannelPixelShare, options.MinInkShare), 0, 0.2),
            sep.MergeDeltaEMin,
            warnings);
        clock.Stop();
        stages.Add(Stage(SeparationStage.CountColors, "٤. عدّ الألوان", inks.Count > 0, clock,
            $"{inks.Count} لون: {string.Join("، ", inks.Select(i => $"{i.Color.ToHex()} ({i.Share:P0})"))}",
            new Dictionary<string, string>
            {
                ["inkCount"] = inks.Count.ToString(CultureInfo.InvariantCulture),
                ["inks"] = string.Join(" | ", inks.Select(i => $"{i.Color.ToHex()} {i.Share:P1}")),
            }));

        if (inks.Count == 0)
            throw new InvalidOperationException("بعد إزالة الخلفية مفيش ألوان فاضلة — التصميم كله كان خلفية.");

        // ٥) قناة لكل لون
        clock.Restart();
        var channels = VectorChannelBuilder.BuildChannels(artwork, source, inks, sep, background.Foreground, warnings);
        clock.Stop();
        stages.Add(Stage(SeparationStage.BuildChannels, "٥. قناة لكل لون", channels.Count > 0, clock,
            $"{channels.Count} قناة على {sep.Dpi:0} DPI",
            new Dictionary<string, string>
            {
                ["channels"] = channels.Count.ToString(CultureInfo.InvariantCulture),
                ["dpi"] = sep.Dpi.ToString("0", CultureInfo.InvariantCulture),
            }));

        if (channels.Count == 0)
            throw new InvalidOperationException("كل القنوات طلعت فاضية — مفيش فيلم يتطبع.");

        // ٦-٨) الأرضية والتخويش وترتيب البرس (نفس منطق المحرك)
        clock.Restart();
        var preflight = Preflight.Analyze(source, sep, warnings);
        var result = new SeparationEngine().Finish(source, sep, channels, warnings, preflight);
        clock.Stop();

        double chokeMm = sep.ResolveUnderbaseChokeMm();
        stages.Add(Stage(SeparationStage.Underbase, "٦. الأرضية (أول فيلم)", result.Underbase is not null, clock,
            result.Underbase is null
                ? "الأرضية مقفولة أو الخام فاتح — مفيش أرضية"
                : $"أرضية بيضا بتضييق {chokeMm:0.##} مم — أول فيلم في الترتيب",
            new Dictionary<string, string>
            {
                ["chokeMm"] = chokeMm.ToString("0.##", CultureInfo.InvariantCulture),
                ["underbasePixels"] = (result.Underbase?.InkedPixels ?? 0).ToString(CultureInfo.InvariantCulture),
            }));

        stages.Add(Stage(SeparationStage.Choke, "٧. التخويش تحت الأسود", sep.Choke.Enabled && sep.Choke.UnderBlackMm > 0, clock,
            sep.Choke.Enabled && sep.Choke.UnderBlackMm > 0
                ? $"كل الألوان اتسحبت {sep.Choke.UnderBlackMm:0.##} مم تحت الأسود"
                : "التخويش مقفول",
            new Dictionary<string, string>
            {
                ["underBlackMm"] = sep.Choke.UnderBlackMm.ToString("0.##", CultureInfo.InvariantCulture),
            }));

        var order = string.Join(" → ", result.Channels.Select(c => c.Name));
        bool orderOk = IsOfficialPressOrder(result.Channels);
        stages.Add(Stage(SeparationStage.PressOrder, "٨. ترتيب البرس", true, clock,
            $"{(orderOk ? "مطابق للترتيب الرسمي: " : "تحذير — مش مطابق: ")}{order}",
            new Dictionary<string, string>
            {
                ["order"] = order,
                ["officialOrder"] = orderOk ? "نعم" : "لا",
            }));
        if (!orderOk)
            warnings.Add(new SeparationWarning(WarningSeverity.Warning, "PRESS_ORDER",
                "ترتيب البرس مش مطابق للترتيب الرسمي (أرضية → ألوان → أسود آخر)."));

        // ٩) الأفلام: صفحة لكل قناة + علامات ريجستري أعلى/أسفل على خط المنتصف
        var films = new List<SeparationFilm>();
        clock.Restart();
        if (options.RenderFilms)
        {
            if (!string.IsNullOrWhiteSpace(options.FilmDirectory))
                Directory.CreateDirectory(options.FilmDirectory!);

            foreach (var channel in result.Channels)
            {
                for (int tile = 0; tile < result.Layout.Tiles.Count; tile++)
                {
                    var page = FilmRenderer.Render(channel, result.Layout, sep, new FilmRenderOptions
                    {
                        InkColor = Rgb.Black,
                        DrawRegistration = true,
                        DrawLabel = true,
                    }, tile);

                    string? path = null;
                    if (!string.IsNullOrWhiteSpace(options.FilmDirectory))
                    {
                        path = Path.Combine(options.FilmDirectory!,
                            $"film-{channel.PressOrder:00}-{Sanitize(channel.Name)}" +
                            (result.Layout.IsTiled ? $"-{tile + 1}" : "") + ".png");
                        PngExporter.Save(page, path);
                    }
                    films.Add(new SeparationFilm(channel.Name, channel.PressOrder, tile, page, path));
                }
            }
        }
        clock.Stop();
        stages.Add(Stage(SeparationStage.Films, "٩. الأفلام والريجستري", films.Count > 0, clock,
            films.Count == 0
                ? "رسم الأفلام مقفول"
                : $"{films.Count} فيلم على {result.Layout.PageWidthMm:0}×{result.Layout.PageHeightMm:0} مم، علامات أعلى/أسفل على خط المنتصف في كل فيلم",
            new Dictionary<string, string>
            {
                ["films"] = films.Count.ToString(CultureInfo.InvariantCulture),
                ["pageMm"] = $"{result.Layout.PageWidthMm:0}x{result.Layout.PageHeightMm:0}",
                ["marks"] = result.Layout.Marks.Count.ToString(CultureInfo.InvariantCulture),
            }));

        var preview = CompositeAtChannelResolution(result);

        return new SeparationPipelineResult
        {
            Source = source,
            Artwork = artwork,
            Separation = result,
            Stages = stages,
            Films = films,
            Inks = inks,
            BackgroundColor = background.BackgroundColor,
            Preview = preview,
        };
    }

    /// <summary>الترتيب الرسمي: الأرضية أول، الأسود آخر، وبينهم الألوان.</summary>
    public static bool IsOfficialPressOrder(IReadOnlyList<SeparationChannel> channels)
    {
        if (channels.Count == 0) return false;
        for (int i = 0; i < channels.Count; i++)
        {
            var kind = channels[i].Kind;
            if (kind == ChannelKind.Underbase && i != 0) return false;
            if (kind == ChannelKind.Black && i != channels.Count - 1) return false;
        }
        return true;
    }

    private static AutoTraceOptions PrepareTraceOptions(SeparationPipelineOptions options, PixelBuffer source)
    {
        var trace = options.Trace;
        // التتبع بيمشي على الصورة الكاملة (من غير إزالة خلفية) — الإزالة بتحصل بعدين على الفيكتور.
        trace.RemoveBackground = false;
        trace.MaxColors = Math.Clamp(
            Math.Min(options.Separation.MaxChannels, options.Separation.TargetChannelCount + 2),
            2, 16);

        // تبسيط المسار لازم يكون بمقاس بكسل الصورة على الأقل، وإلا حواف الفيكتور بتطلع
        // سلم بمقاس بكسل الصورة الأصلية (صورة ٧٠ DPI بتطلع حواف متدرّجة على فيلم ٣٠٠ DPI).
        double mmPerPixel = source.Dpi > 0 ? 25.4 / source.Dpi : 0;
        trace.SimplifyToleranceMm = Math.Max(trace.SimplifyToleranceMm, mmPerPixel);
        trace.SmoothIterations = Math.Max(trace.SmoothIterations, 3);
        return trace;
    }

    /// <summary>معاينة مركّبة بدقة القنوات نفسها (مش دقة الصورة الأصلية) عشان العين تشوف الفيلم على الخام.</summary>
    public static PixelBuffer CompositeAtChannelResolution(SeparationResult result, Rgb? garment = null)
    {
        var channels = result.Channels.Where(c => c.Kind != ChannelKind.Underbase && c.Visible)
            .OrderBy(c => c.PressOrder).ToList();
        if (channels.Count == 0) return new PixelBuffer(1, 1);

        int w = channels[0].Coverage.Width, h = channels[0].Coverage.Height;
        var canvas = new PixelBuffer(w, h, result.Dpi);
        canvas.Fill(garment ?? result.Options.Garment.Color);

        foreach (var channel in channels)
        {
            var cov = channel.Coverage;
            int cw = cov.Width, ch = cov.Height;
            for (int y = 0; y < h; y++)
            {
                int cy = Math.Min(ch - 1, (int)((long)y * ch / h));
                for (int x = 0; x < w; x++)
                {
                    int cx = Math.Min(cw - 1, (int)((long)x * cw / w));
                    byte a = cov.Data[cy * cw + cx];
                    if (a == 0) continue;
                    canvas.SetRgb(x, y, Rgb.Lerp(canvas.GetRgb(x, y), channel.InkColor, a / 255.0));
                }
            }
        }
        return canvas;
    }

    private static SeparationStageResult Stage(SeparationStage stage, string title, bool ran, Stopwatch clock,
        string summary, IReadOnlyDictionary<string, string> data) =>
        new(stage, title, ran, clock.Elapsed.TotalMilliseconds, summary, data);

    private static string Sanitize(string name)
    {
        var chars = name.Select(ch => char.IsLetterOrDigit(ch) || ch == '-' || ch == '_' ? ch : '-').ToArray();
        return new string(chars);
    }
}
