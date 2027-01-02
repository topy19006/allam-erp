using Allam.Separation.Core;
using Allam.Separation.Films;
using Allam.Separation.Import;
using Allam.Separation.Output;
using Allam.Separation.Separation;

// أداة التصاميم الذهبية: ١٢ تصميم × كل فيلم، مقارنة ببصمة محفوظة في
// tools/Allam.Separation.Golden/golden/signatures.txt
// الهاش مطابق = ١٠٠٪ بكسل ببكسل، وإلا مقارنة شبكة ١٦×١٦ بحد ٩٩٪.
var writeBaseline = args.Contains("--write");

{
    // ١٢ تصميم ذهبي: كل فيلم بيتقارن ببصمة محفوظة (هاش + شبكة تغطية ١٦×١٦).
    // الهاش مطابق = ١٠٠٪ بكسل ببكسل. لو اختلف، بنقارن الشبكة خلية بخلية والحد ٩٩٪.
    var goldenPath = Path.Combine("tools", "Allam.Separation.Golden", "golden", "signatures.txt");
        var baseline = new Dictionary<string, (string Hash, string Grid)>();
    if (!writeBaseline && File.Exists(goldenPath))
    {
        foreach (var line in File.ReadAllLines(goldenPath))
        {
            // المفتاح = كل الحقول ما عدا آخر اتنين (البصمة والشبكة). القراءة القديمة كانت
            // بتاخد أول حقلين بس، فمفاتيح `cmyk|تصميم|حبر` كانت كلها بتتكدس على `cmyk|تصميم`
            // (آخر حبر بس اللي بيفضل)، والفحص كان بيقول فشل على بصمة كتبها هو نفسه.
            var parts = line.Split('|');
            if (parts.Length < 4) continue;
            var key = string.Join('|', parts[..^2]);
            baseline[key] = (parts[^2], parts[^1]);
        }
    }

    var goldenDesigns = new (string Name, Func<PixelBuffer> Build)[]
    {
        ("silenced.jpg", () => RasterImporter.Load("tools/AllamErp.UiSnapshot/designs/silenced.jpg")),
        ("built-in-the-dark.jpg", () => RasterImporter.Load("tools/AllamErp.UiSnapshot/designs/built-in-the-dark.jpg")),
        ("flat-3", () => Patches(new[] { "#C8102E", "#0033A0", "#F2C200" }, 900, 600)),
        ("close-colours", () => Patches(new[] { "#C0392B", "#C23B2D", "#BE3729" }, 900, 600)),
        ("transparent", () => TransparentCircle()),
        ("thin-lines", () => ThinLines()),
        ("gradient", () => Gradient()),
        ("arabic-strokes", () => ArabicStrokes()),
        ("small-art", () => Patches(new[] { "#1B1B2F", "#E8DCC4" }, 120, 120)),
        ("many-colours", () => Patches(new[] { "#C8102E", "#0033A0", "#F2C200", "#009639", "#1B1B2F", "#8DB9CA", "#DA291C", "#FFFFFF" }, 1200, 600)),
        ("dark-background", () => DarkBackground()),
        ("white-on-dark", () => WhiteOnDark()),
    };

    var goldenDir = Path.Combine(Path.GetTempPath(), $"allam-golden-{Guid.NewGuid():N}");
    Directory.CreateDirectory(goldenDir);
    var lines = new List<string>();
    var totalFilms = 0;
    var passedFilms = 0;
    try
    {
        foreach (var (name, build) in goldenDesigns)
        {
            var gImage = build();
            var gOptions = new SeparationOptions
            {
                Process = SeparationProcess.SpotColor,
                MaxColors = 8,
                Dpi = 300,
                PrintWidthMm = 240,
            };
            gOptions.Cleanup.Enabled = true;
            var pipeline = new SeparationPipeline();
            var gFiles = pipeline.RunToFiles(gImage, gOptions,
                ch => Path.Combine(goldenDir, $"{name}-{ch.Name}.png"), out _, SeparationPipeline.FilmOutputFormat.Png);

            foreach (var file in gFiles)
            {
                var gProbe = PngProbe.Read(file.Path);
                var grid = GoldenGrid(gProbe);
                var hash = GoldenHash(gProbe);
                var key = $"{name}|{file.Channel.Name}";
                lines.Add($"{key}|{hash}|{grid}");

                if (writeBaseline)
                {
                    continue;
                }

                totalFilms++;
                if (!baseline.TryGetValue(key, out var expected))
                {
                    Console.WriteLine($"GOLDEN-CHECK|{name}|ink={file.Channel.Name}|NO_BASELINE");
                    continue;
                }

                var match = string.Equals(expected.Hash, hash, StringComparison.Ordinal)
                    ? 100.0
                    : GridMatchPercent(expected.Grid, grid);
                var passed = match >= 99.0;
                if (passed) passedFilms++;
                Console.WriteLine($"GOLDEN-CHECK|{name}|ink={file.Channel.Name}|hashMatch={(expected.Hash == hash ? "yes" : "no")}|"
                    + $"matchPct={match:0.00}|passed={(passed ? "yes" : "no")}");
            }
        }
    }
    finally
    {
        try { Directory.Delete(goldenDir, true); } catch { }
    }

    if (writeBaseline)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(goldenPath)!);
        File.WriteAllLines(goldenPath, lines);
        Console.WriteLine($"GOLDEN-CHECK|baseline written|designs={goldenDesigns.Length}|films={lines.Count}|path={goldenPath}");
        return;
    }

    var overall = totalFilms == 0 ? 0 : passedFilms * 100.0 / totalFilms;
    Console.WriteLine($"GOLDEN-CHECK|summary|designs={goldenDesigns.Length}|films={totalFilms}|passed={passedFilms}|"
        + $"matchPct={overall:0.00}|passed99={(overall >= 99.0 ? "yes" : "no")}");
    return;
}

// ===== بند ١٠: التصاميم الذهبية =====
static string GoldenHash(PngProbe probe)
{
    using var sha = System.Security.Cryptography.SHA256.Create();
    var hash = sha.ComputeHash(probe.Pixels);
    return Convert.ToHexString(hash).Substring(0, 16);
}

// شبكة تغطية ١٦×١٦: كل خلية = متوسط الحبر ٠–٢٥٥ كبايت واحد (سطرين hex).
static string GoldenGrid(PngProbe probe)
{
    const int grid = 16;
    var builder = new System.Text.StringBuilder(grid * grid * 2);
    for (var gy = 0; gy < grid; gy++)
    for (var gx = 0; gx < grid; gx++)
    {
        var x0 = gx * probe.Width / grid;
        var x1 = Math.Max(x0 + 1, (gx + 1) * probe.Width / grid);
        var y0 = gy * probe.Height / grid;
        var y1 = Math.Max(y0 + 1, (gy + 1) * probe.Height / grid);
        long sum = 0;
        long count = 0;
        for (var y = y0; y < y1; y++)
        for (var x = x0; x < x1; x++)
        {
            sum += probe.Pixels[y * probe.Width + x];
            count++;
        }
        var mean = count == 0 ? 0 : (int)(sum / count);
        builder.Append(mean.ToString("X2"));
    }
    return builder.ToString();
}

static double GridMatchPercent(string expectedHex, string actualHex)
{
    if (expectedHex.Length != actualHex.Length || expectedHex.Length == 0) return 0;
    var cells = expectedHex.Length / 2;
    var matched = 0;
    for (var i = 0; i < cells; i++)
    {
        var expected = Convert.ToInt32(expectedHex.Substring(i * 2, 2), 16);
        var actual = Convert.ToInt32(actualHex.Substring(i * 2, 2), 16);
        if (Math.Abs(expected - actual) <= 6) matched++;
    }
    return cells == 0 ? 0 : matched * 100.0 / cells;
}

static PixelBuffer Patches(string[] hexes, int width, int height)
{
    var buffer = new PixelBuffer(width, height, 300);
    buffer.Fill(Rgb.White);
    var bandWidth = Math.Max(1, width / hexes.Length);
    for (var y = 0; y < height; y++)
    for (var x = 0; x < width; x++)
    {
        var band = Math.Min(hexes.Length - 1, x / bandWidth);
        buffer.SetRgb(x, y, Rgb.FromHex(hexes[band]));
    }
    return buffer;
}

static PixelBuffer TransparentCircle()
{
    var buffer = new PixelBuffer(800, 800, 300);
    // الخلفية سايبة شفافة افتراضيًا — مفيش Fill.
    const int centre = 400;
    const int radius = 320;
    for (var y = 0; y < 800; y++)
    for (var x = 0; x < 800; x++)
    {
        var dx = x - centre;
        var dy = y - centre;
        if (dx * dx + dy * dy <= radius * radius) buffer.SetRgb(x, y, Rgb.FromHex("#C8102E"));
    }
    return buffer;
}

static PixelBuffer ThinLines()
{
    var buffer = new PixelBuffer(900, 700, 300);
    buffer.Fill(Rgb.White);
    var ink = Rgb.FromHex("#1B1B2F");
    for (var y = 0; y < 700; y++)
    for (var x = 0; x < 900; x++)
        if (x % 40 < 2 || y % 40 < 2) buffer.SetRgb(x, y, ink);
    return buffer;
}

static PixelBuffer Gradient()
{
    var buffer = new PixelBuffer(900, 600, 300);
    for (var y = 0; y < 600; y++)
    for (var x = 0; x < 900; x++)
    {
        var level = (byte)(x * 255 / 899);
        buffer.SetRgb(x, y, new Rgb(level, level, level));
    }
    return buffer;
}

static PixelBuffer ArabicStrokes()
{
    var buffer = new PixelBuffer(900, 600, 300);
    buffer.Fill(Rgb.White);
    var ink = Rgb.FromHex("#0033A0");
    // خطوط أفقية ورأسية متصلة بسماكات مختلفة، زي حروف عربية متصلة.
    for (var stroke = 0; stroke < 6; stroke++)
    {
        var thickness = 3 + stroke * 2;
        var baseline = 80 + stroke * 90;
        for (var x = 60; x < 840; x++)
        for (var t = 0; t < thickness; t++)
            if (baseline + t < 600) buffer.SetRgb(x, baseline + t, ink);
        for (var y = baseline - 40; y < baseline; y++)
        for (var t = 0; t < Math.Max(2, thickness / 2); t++)
            if (60 + stroke * 120 + t < 900) buffer.SetRgb(60 + stroke * 120 + t, y, ink);
    }
    return buffer;
}

static PixelBuffer DarkBackground()
{
    var buffer = new PixelBuffer(900, 600, 300);
    buffer.Fill(Rgb.FromHex("#101018"));
    for (var y = 200; y < 400; y++)
    for (var x = 250; x < 650; x++)
        buffer.SetRgb(x, y, Rgb.FromHex("#F2C200"));
    return buffer;
}

static PixelBuffer WhiteOnDark()
{
    var buffer = new PixelBuffer(900, 600, 300);
    buffer.Fill(Rgb.FromHex("#161022"));
    for (var y = 150; y < 450; y++)
    for (var x = 200; x < 700; x++)
        buffer.SetRgb(x, y, Rgb.White);
    return buffer;
}
