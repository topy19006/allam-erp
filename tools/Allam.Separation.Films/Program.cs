using Allam.Separation.Core;
using Allam.Separation.Films;
using Allam.Separation.Import;
using Allam.Separation.Output;
using Allam.Separation.Separation;
using SkiaSharp;

if (args.Length > 0 && args[0] == "label")
{
    var buffer = new PixelBuffer(2400, 420, 600);
    buffer.Fill(Rgb.White);
    using var tr = new Allam.Separation.Output.FilmTextRenderer("/usr/share/fonts/truetype/noto/NotoSansArabic-Regular.ttf", 600, "/usr/share/fonts/truetype/noto/NotoSans-Regular.ttf");
    Console.WriteLine($"الخط متاح: {tr.HasFont}");
    tr.DrawInkLabel(buffer, "أسود", "#121212", 40, 40, 4.0);
    tr.DrawInkLabel(buffer, "أحمر", "#943533", 40, 180, 4.0);
    tr.DrawInkLabel(buffer, "أصفر", "#F2C200", 40, 300, 4.0);
    Save(buffer, "/downloads/label-test.png");
    Console.WriteLine("اتكتب /downloads/label-test.png");
    return;
}

var source = args.Length > 0 ? args[0] : "/downloads/1000419602-2b7e62e6-8f24708c.jpg";
var outDir = args.Length > 1 ? args[1] : "/downloads/new-sep";
Directory.CreateDirectory(outDir);

var image = RasterImporter.Load(source);
var options = new SeparationOptions
{
    GarmentColor = Rgb.White,
    Dpi = 600,
    PrintWidthMm = 280,
};
options.Film.Size = args.Length > 2 ? Enum.Parse<FilmSize>(args[2]) : FilmSize.A4;
if (args.Length > 3) options.Dpi = double.Parse(args[3]);
options.Film.LabelFontPath = "/usr/share/fonts/truetype/noto/NotoSansArabic-Regular.ttf";
options.Film.LabelLatinFontPath = "/usr/share/fonts/truetype/noto/NotoSans-Regular.ttf";

var sw = System.Diagnostics.Stopwatch.StartNew();
var files = new SeparationPipeline().RunToFiles(image, options,
    ch => Path.Combine(outDir, $"{ch.Name}.png"), out var fileNotes);
foreach (var n in fileNotes) Console.WriteLine("  " + n);
foreach (var f in files)
    Console.WriteLine($"  {f.Channel.Name} {f.Channel.InkColor.Hex} {f.Width}×{f.Height} {f.Bytes / 1024} كيلو");
Console.WriteLine($"الزمن {sw.ElapsedMilliseconds} مللي");
return;


new SeparationPipeline().RunStreaming(image, options, f =>
{
    Save(f.Film, Path.Combine(outDir, $"{f.Channel.Name}.png"));
    SaveMask(f.Screen, Path.Combine(outDir, $"screen-{f.Channel.Name}.png"));
    Console.WriteLine($"  {f.Channel.Name} {f.Channel.InkColor.Hex} تغطية {f.Channel.CoveragePercent:0.00}٪ " +
                      $"شبلونة {f.Plate.Width}×{f.Plate.Height} فيلم {f.Film.Width}×{f.Film.Height}");
    var row = (int)(f.Plate.Height * 0.30);
    long plateRow = 0, screenRow = 0;
    for (var x = 0; x < f.Plate.Width; x++)
    {
        if (f.Plate[x, row] >= 128) plateRow++;
        if (f.Screen[x, row] != 0) screenRow++;
    }

    Console.WriteLine($"    صف {row}: الشبلونة {plateRow} بكسل، الشبكة {screenRow} بكسل");

    // أطول مقطع أسود متصل في الصف ده — مقياس «سادة ولا متقطّع»
    static int LongestRun(Func<int, bool> isBlack, int width)
    {
        int best = 0, run = 0;
        for (var x = 0; x < width; x++)
        {
            if (isBlack(x)) { run++; if (run > best) best = run; }
            else run = 0;
        }

        return best;
    }

    var plateRun = LongestRun(x => f.Plate[x, row] >= 128, f.Plate.Width);
    var screenRun = LongestRun(x => f.Screen[x, row] != 0, f.Plate.Width);
    Console.WriteLine($"    أطول مقطع متصل: الشبلونة {plateRun} بكسل، الشبكة {screenRun} بكسل");
}, out var notes);
var films = Array.Empty<SeparationPipeline.ChannelFilm>();
Console.WriteLine($"صورة {image.Width}×{image.Height} — {films.Length} فيلم");
Console.WriteLine($"الخط: {options.Film.LabelFontPath} موجود={File.Exists(options.Film.LabelFontPath ?? "")} مقروء={(SkiaSharp.SKTypeface.FromFile(options.Film.LabelFontPath!) is not null)}");
foreach (var n in notes) Console.WriteLine("  " + n);

foreach (var f in films)
{
    var sourceMmPerPx = options.PrintWidthMm / image.Width;
    var plateMmPerPx = options.PrintWidthMm / f.Plate.Width;
    var src = Measure.Of(f.Channel.Coverage, 128, sourceMmPerPx);
    var plate = Measure.Of(f.Plate, 128, plateMmPerPx);
    var partial = f.Plate.Data.Count(b => b is > 0 and < 128);
    Console.WriteLine($"  قياس {f.Channel.Name}:");
    Console.WriteLine($"    التصميم  {src}");
    Console.WriteLine($"    الشبلونة {plate}");
    Console.WriteLine($"    بكسلات تحت العتبة (٠–١٢٧): {partial:N0} = {partial * 100.0 / f.Plate.Data.Length:0.00}٪");
    var values = f.Plate.Data.Where(b => b > 0).OrderBy(b => b).ToList();
    if (values.Count > 0)
        Console.WriteLine($"    قيم التغطية غير الصفرية: ١٠٪={values[values.Count / 10]} ٥٠٪={values[values.Count / 2]} ٩٠٪={values[values.Count * 9 / 10]} الأقصى={values[^1]}");
    SaveMask(f.Screen, Path.Combine(outDir, $"screen-{f.Channel.Name}.png"));
    // تشخيص الخط الرفيع: نعدّ في نفس الصف بكسل الشبلونة وبكسل الشبكة
    var row = (int)(f.Plate.Height * 0.30);
    long plateRow = 0, screenRow = 0;
    for (var x = 0; x < f.Plate.Width; x++)
    {
        if (f.Plate[x, row] >= 128) plateRow++;
        if (f.Screen[x, row] != 0) screenRow++;
    }

    Console.WriteLine($"    صف {row}: الشبلونة {plateRow} بكسل، الشبكة {screenRow} بكسل");

    // أطول مقطع أسود متصل في الصف ده — مقياس «سادة ولا متقطّع»
    static int LongestRun(Func<int, bool> isBlack, int width)
    {
        int best = 0, run = 0;
        for (var x = 0; x < width; x++)
        {
            if (isBlack(x)) { run++; if (run > best) best = run; }
            else run = 0;
        }

        return best;
    }

    var plateRun = LongestRun(x => f.Plate[x, row] >= 128, f.Plate.Width);
    var screenRun = LongestRun(x => f.Screen[x, row] != 0, f.Plate.Width);
    Console.WriteLine($"    أطول مقطع متصل: الشبلونة {plateRun} بكسل، الشبكة {screenRun} بكسل");
    var path = Path.Combine(outDir, $"{f.Channel.Name}.png");
    Save(f.Film, path);
    SaveMask(f.Screen, Path.Combine(outDir, $"screen-{f.Channel.Name}.png"));
    Console.WriteLine($"{f.Channel.Name} {f.Channel.InkColor.Hex} تغطية {f.Channel.CoveragePercent:0.00}٪ " +
                      $"شبلونة {f.Plate.Width}×{f.Plate.Height} فيلم {f.Film.Width}×{f.Film.Height}");
    GC.Collect();
}

Console.WriteLine($"الزمن {sw.ElapsedMilliseconds} مللي");

static void SaveMask(Allam.Separation.Core.Mask mask, string path)
{
    var buffer = new PixelBuffer(mask.Width, mask.Height);
    buffer.Fill(new Rgb(255, 255, 255));
    for (var y = 0; y < mask.Height; y++)
        for (var x = 0; x < mask.Width; x++)
            if (mask[x, y] != 0) buffer.SetRgb(x, y, Rgb.Black);
    Save(buffer, path);
}

static void Save(PixelBuffer buffer, string path)
{
    var info = new SKImageInfo(buffer.Width, buffer.Height, SKColorType.Bgra8888, SKAlphaType.Opaque);
    using var bitmap = new SKBitmap(info);
    System.Runtime.InteropServices.Marshal.Copy(buffer.Data, 0, bitmap.GetPixels(), buffer.Data.Length);
    using var image = SKImage.FromBitmap(bitmap);
    using var data = image.Encode(SKEncodedImageFormat.Png, 100);
    using var stream = File.Create(path);
    data.SaveTo(stream);
}
