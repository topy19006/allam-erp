using Allam.Separation.Core;
using Allam.Separation.Films;
using Allam.Separation.Import;
using Allam.Separation.Output;
using Allam.Separation.Separation;
using Allam.Separation.Halftone;
using SkiaSharp;

if (args.Length > 0 && args[0] == "trap-check")
{
    // قياس الترابينج: نفس التصميم مرة من غير ترابينج ومرة بمقاسات ٠٫١ / ٠٫٢ / ٠٫٥ مم.
    // الرقم المهم هو بكسلات الفجوة (تصميم فيه حبر ومفيش عليه أي حبر في أي قناة).
    var designs = args.Length > 1
        ? args.Skip(1).ToArray()
        : new[]
        {
            "tools/AllamErp.UiSnapshot/designs/silenced.jpg",
            "tools/AllamErp.UiSnapshot/designs/built-in-the-dark.jpg",
            "synthetic",
        };

    foreach (var design in designs)
    {
        Allam.Separation.Core.PixelBuffer trapImage;
        try
        {
            if (string.Equals(design, "synthetic", StringComparison.OrdinalIgnoreCase))
            {
                trapImage = new Allam.Separation.Core.PixelBuffer(1200, 600, 300);
                var patches = new[] { Rgb.FromHex("#C0392B"), Rgb.FromHex("#1F3A93"), Rgb.FromHex("#F2C200") };
                var patchWidth = trapImage.Width / patches.Length;
                for (var p = 0; p < patches.Length; p++)
                for (var y = 0; y < trapImage.Height; y++)
                for (var x = p * patchWidth; x < Math.Min(trapImage.Width, (p + 1) * patchWidth); x++)
                    trapImage.SetRgb(x, y, patches[p]);
            }
            else if (File.Exists(design))
            {
                trapImage = RasterImporter.Load(design);
            }
            else
            {
                Console.WriteLine($"TRAP-CHECK|{design}|MISSING|||||");
                continue;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"TRAP-CHECK|{design}|SKIPPED|{ex.GetType().Name}|||||");
            continue;
        }

        foreach (var mm in new[] { 0.0, 0.1, 0.2, 0.5 })
        {
            var trapOptions = new SeparationOptions
            {
                Process = SeparationProcess.SpotColor,
                MaxColors = 8,
                Dpi = 300,
                PrintWidthMm = 240,
            };
            trapOptions.Trap.Enabled = mm > 0;
            trapOptions.Trap.Mm = mm;
            var trapWatch = System.Diagnostics.Stopwatch.StartNew();
            ProcessSeparator.Separate(trapImage, trapOptions, out _, out _);
            trapWatch.Stop();
            var report = ProcessSeparator.LastTrap;
            Console.WriteLine(
                $"TRAP-CHECK|{Path.GetFileName(design)}|mm={mm:0.0#}|" +
                $"radiusPx={report?.RadiusPx ?? 0}|edges={report?.SharedEdgePixels ?? 0}|" +
                $"trapped={report?.TrappedPixels ?? 0}|haloBefore={report?.HaloPixelsBefore ?? 0}|" +
                $"haloAfter={report?.HaloPixelsAfter ?? 0}|ms={trapWatch.ElapsedMilliseconds}");
        }
    }

    return;
}

if (args.Length > 0 && args[0] == "speed-check")
{
    // السرعة والذاكرة: تصميم ٦٠٠٠×٦٠٠٠ (٣٦ ميجا بكسل) من الفصل لحد الأفلام.
    var speedSide = args.Length > 1 && int.TryParse(args[1], out var parsedSide) ? parsedSide : 6000;
    var speedDesign = new PixelBuffer(speedSide, speedSide, 300);
    var palette = new[]
    {
        Rgb.FromHex("#C8102E"), Rgb.FromHex("#0033A0"), Rgb.FromHex("#F2C200"),
        Rgb.FromHex("#009639"), Rgb.FromHex("#1B1B2F"),
    };
    var bandWidth = Math.Max(1, speedSide / palette.Length);
    for (var y = 0; y < speedSide; y++)
    for (var x = 0; x < speedSide; x++)
    {
        // دوائر وأشرطة عشان الفصل يطلع أحبار حقيقية مش لون واحد.
        var band = Math.Min(palette.Length - 1, x / bandWidth);
        var inside = (x % bandWidth - bandWidth / 2) * (long)(x % bandWidth - bandWidth / 2)
            + (y - speedSide / 2) * (long)(y - speedSide / 2) <= (long)(speedSide / 8) * (speedSide / 8);
        if (inside) speedDesign.SetRgb(x, y, palette[band]);
    }

    var speedOptions = new SeparationOptions
    {
        Process = SeparationProcess.SpotColor,
        MaxColors = 8,
        Dpi = 300,
        PrintWidthMm = 240,
    };
    var speedDir = Path.Combine(Path.GetTempPath(), $"allam-speed-{Guid.NewGuid():N}");
    Directory.CreateDirectory(speedDir);
    var process = System.Diagnostics.Process.GetCurrentProcess();
    GC.Collect();
    var baselineMb = GC.GetTotalMemory(true) / (1024.0 * 1024.0);
    var watch = System.Diagnostics.Stopwatch.StartNew();
    try
    {
        // القياس من غير أي مرور زيادة: الفصل + الهافتون + كتابة الأفلام في نفس الخط.
        var separateWatch = System.Diagnostics.Stopwatch.StartNew();
        var speedPipeline = new SeparationPipeline();
        var speedFiles = speedPipeline.RunToFiles(speedDesign, speedOptions,
            ch => Path.Combine(speedDir, $"{ch.Name}.png"), out _, SeparationPipeline.FilmOutputFormat.Png);
        watch.Stop();
        process.Refresh();
        var peakMb = process.PeakWorkingSet64 / (1024.0 * 1024.0);
        var managedMb = GC.GetTotalMemory(false) / (1024.0 * 1024.0);
        Console.WriteLine($"SPEED-CHECK|side={speedSide}|px={(long)speedSide * speedSide}|films={speedFiles.Count}|"
            + $"seconds={watch.Elapsed.TotalSeconds:0.00}|managedMb={managedMb:0}|peakMb={peakMb:0}|"
            + $"baselineMb={baselineMb:0}|under15s={(watch.Elapsed.TotalSeconds <= 15 ? "yes" : "no")}|"
            + $"under1gb={(peakMb <= 1024 ? "yes" : "no")}|separateSeconds={separateWatch.Elapsed.TotalSeconds:0.00}");
    }
    catch (Exception ex)
    {
        watch.Stop();
        Console.WriteLine($"SPEED-CHECK|side={speedSide}|FAILED|{ex.GetType().Name}: {ex.Message}|"
            + $"seconds={watch.Elapsed.TotalSeconds:0.00}");
    }
    finally
    {
        try { Directory.Delete(speedDir, true); } catch { }
    }

    return;
}

if (args.Length > 0 && args[0] == "measure-check")
{
    // قياس الفيلم ±٠٫١ مم: المفروض من العرض المطلوب، والفعلي من بكسلات الملف والـDPI.
    var measureDesign = args.Length > 1 ? args[1] : "tools/AllamErp.UiSnapshot/designs/silenced.jpg";
    if (!File.Exists(measureDesign))
    {
        Console.WriteLine($"MEASURE-CHECK|{measureDesign}|MISSING");
        return;
    }

    var measureImage = RasterImporter.Load(measureDesign);
    var tempDir = Path.Combine(Path.GetTempPath(), $"allam-measure-{Guid.NewGuid():N}");
    Directory.CreateDirectory(tempDir);
    try
    {
        foreach (var (dpi, printWidth) in new[] { (300.0, 240.0), (720.0, 240.0), (300.0, 120.0) })
        {
            var measureOptions = new SeparationOptions
            {
                Process = SeparationProcess.SpotColor,
                MaxColors = 8,
                Dpi = dpi,
                PrintWidthMm = printWidth,
            };
            var measurePipeline = new SeparationPipeline();
            var measureFiles = measurePipeline.RunToFiles(measureImage, measureOptions,
                ch => Path.Combine(tempDir, $"{ch.Name}-{dpi:0}-{printWidth:0}.png"), out _,
                SeparationPipeline.FilmOutputFormat.Png);
            var report = measurePipeline.Measure;
            if (report is null)
            {
                Console.WriteLine($"MEASURE-CHECK|{Path.GetFileName(measureDesign)}|dpi={dpi:0}|width={printWidth:0}|NOREPORT");
                continue;
            }

            foreach (var film in report.Films)
            {
                // القياس من الملف المكتوب: الـDPI من pHYs/وسوم TIFF/الـMediaBox، مش من الإعدادات.
                Console.WriteLine(
                    $"MEASURE-CHECK|{Path.GetFileName(measureDesign)}|dpi={dpi:0}|printMm={printWidth:0}|" +
                    $"ink={film.Channel}|expected={film.ExpectedWidthMm:0.00}x{film.ExpectedHeightMm:0.00}|" +
                    $"fileDpi={film.Dpi:0.0}|source={film.Source}|" +
                    $"actual={film.ActualWidthMm:0.00}x{film.ActualHeightMm:0.00}|" +
                    $"errMm={film.WidthErrorMm:+0.000;-0.000;0.000}/{film.HeightErrorMm:+0.000;-0.000;0.000}|" +
                    $"sheetErrMm={(film.SheetErrorMm ?? 0):0.000}|measured={(film.Measured ? "yes" : "no")}|" +
                    $"within={(film.WithinTolerance ? "yes" : "no")}");
            }

            Console.WriteLine($"MEASURE-CHECK|{Path.GetFileName(measureDesign)}|dpi={dpi:0}|printMm={printWidth:0}|"
                + $"films={report.Films.Count}|maxErrMm={report.MaxErrorMm:0.000}|outOfTolerance={report.OutOfTolerance}");
        }
        // اختبار سلبي: فيلم مكتوب بـ٩٦ DPI — لازم القياس يرفضه، وإلا يبقى الفحص مش بيثبت حاجة.
        foreach (var dpi in new[] { 96.0, 150.0 })
        {
            var negLayout = FilmLayout.Compute(new SeparationOptions { Dpi = 300, PrintWidthMm = 240 }, 2835, 5037);
            var negPath = Path.Combine(tempDir, $"negative-{dpi:0}.png");
            var negRow = new byte[2835];
            Array.Fill(negRow, (byte)255);
            PngGrayWriter.Write(negPath, 2835, 5037, dpi, Enumerable.Repeat(negRow, 5037));
            var neg = FilmMeasure.MeasureFile("أسود", negLayout, negPath,
                SeparationPipeline.FilmOutputFormat.Png, 2835, 5037, 2835, 5037, 2835, 5037);
            Console.WriteLine($"MEASURE-NEGATIVE|fileDpi={dpi:0}|errMm={neg.MaxErrorMm:0.000}|"
                + $"measured={(neg.Measured ? "yes" : "no")}|within={(neg.WithinTolerance ? "yes" : "no")}");
        }
    }
    finally
    {
        try { Directory.Delete(tempDir, true); } catch { }
    }

    return;
}

if (args.Length > 0 && args[0] == "pantone-check")
{
    // أقرب Pantone لكل حبر بـΔE2000 + الألوان اللي مالهاش مطابق قريب.
    var pantoneDesigns = args.Length > 1
        ? args.Skip(1).ToArray()
        : new[]
        {
            "tools/AllamErp.UiSnapshot/designs/silenced.jpg",
            "tools/AllamErp.UiSnapshot/designs/built-in-the-dark.jpg",
            "synthetic",
        };

    Console.WriteLine($"PANTONE-LIB|count={PantoneLibrary.Count}");
    foreach (var design in pantoneDesigns)
    {
        PixelBuffer pantoneImage;
        try
        {
            if (string.Equals(design, "synthetic", StringComparison.OrdinalIgnoreCase))
            {
                pantoneImage = new PixelBuffer(600, 400, 300);
                var patches = new[] { Rgb.FromHex("#C8102E"), Rgb.FromHex("#0033A0"), Rgb.FromHex("#8DB9CA") };
                var width = pantoneImage.Width / patches.Length;
                for (var p = 0; p < patches.Length; p++)
                for (var y = 0; y < pantoneImage.Height; y++)
                for (var x = p * width; x < Math.Min(pantoneImage.Width, (p + 1) * width); x++)
                    pantoneImage.SetRgb(x, y, patches[p]);
            }
            else if (File.Exists(design))
            {
                pantoneImage = RasterImporter.Load(design);
            }
            else
            {
                Console.WriteLine($"PANTONE-CHECK|{design}|MISSING");
                continue;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"PANTONE-CHECK|{design}|SKIPPED|{ex.GetType().Name}");
            continue;
        }

        var pantoneOptions = new SeparationOptions
        {
            Process = SeparationProcess.SpotColor,
            MaxColors = 8,
            Dpi = 300,
            PrintWidthMm = 240,
        };
        var pantoneChannels = ProcessSeparator.Separate(pantoneImage, pantoneOptions, out _, out _);
        var pantoneReport = PantoneMatcher.Build(pantoneChannels);
        foreach (var match in pantoneReport.Matches)
        {
            Console.WriteLine(
                $"PANTONE-CHECK|{Path.GetFileName(design)}|ink={match.InkName}|colour={match.InkColour.Hex}|" +
                $"pantone={match.PantoneName}|pantoneHex={match.PantoneColour.Hex}|dE={match.DeltaE:0.00}|" +
                $"covered={(match.Covered(pantoneReport.Threshold) ? "yes" : "no")}");
        }

        Console.WriteLine($"PANTONE-CHECK|{Path.GetFileName(design)}|uncovered={pantoneReport.Uncovered.Count}|"
            + $"covered={pantoneReport.CoveredCount}|total={pantoneReport.Matches.Count}");
        Console.WriteLine("   " + pantoneReport.Summary);
    }

    return;
}

if (args.Length > 0 && args[0] == "layers-check")
{
    // قراءة طبقات PSD: كل طبقة باسمها — الاسم ده هو اللي بيبقى اسم الحبر.
    var psd = args.Length > 1 ? args[1] : "";
    if (string.Equals(psd, "demo", StringComparison.OrdinalIgnoreCase))
    {
        psd = PsdWriter.WriteDemo(Path.Combine(Path.GetTempPath(), "allam-layers-demo.psd"));
    }
    else if (string.Equals(psd, "demo-pdf", StringComparison.OrdinalIgnoreCase))
    {
        psd = PdfLayerProbe.WriteDemo(Path.Combine(Path.GetTempPath(), "allam-layers-demo.pdf"));
    }

    if (!File.Exists(psd))
    {
        Console.WriteLine($"LAYERS-CHECK|{psd}|MISSING");
        return;
    }

    if (psd.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) || psd.EndsWith(".ai", StringComparison.OrdinalIgnoreCase))
    {
        var probe = PdfLayerProbe.Probe(psd);
        Console.WriteLine($"LAYERS-CHECK|{Path.GetFileName(psd)}|isPdf={(probe.IsPdf ? "yes" : "no")}|"
            + $"hasLayers={(probe.HasLayers ? "yes" : "no")}|count={probe.Names.Count}|"
            + $"names={string.Join(",", probe.Names)}");
        return;
    }

    try
    {
        var layers = PsdReader.ReadLayers(psd);
        Console.WriteLine($"LAYERS-CHECK|{Path.GetFileName(psd)}|layers={layers.Count}");
        for (var i = 0; i < layers.Count; i++)
        {
            var layer = layers[i];
            long inked = 0;
            for (var y = 0; y < layer.Image.Height; y++)
            for (var x = 0; x < layer.Image.Width; x++)
                if (layer.Image.GetAlpha(x, y) > 8) inked++;
            var share = layer.Width * layer.Height == 0 ? 0 : inked * 100.0 / (layer.Width * layer.Height);
            Console.WriteLine($"LAYERS-CHECK|{Path.GetFileName(psd)}|layer={i + 1}|name={layer.Name}|"
                + $"size={layer.Width}x{layer.Height}|at={layer.Left},{layer.Top}|inkPct={share:0.0}");
        }

        // نفس الملف كمحرك: كل طبقة لازم تطلع حبر باسمها.
        var layerOptions = new SeparationOptions
        {
            Process = SeparationProcess.SpotColor,
            Dpi = 300,
            PrintWidthMm = 240,
            Layers = layers,
        };
        var document = PsdReader.Read(psd);
        var flattened = document.Flatten();
        var layerChannels = ProcessSeparator.Separate(flattened, layerOptions, out _, out _);
        Console.WriteLine($"LAYERS-CHECK|{Path.GetFileName(psd)}|channels={layerChannels.Count}");
        foreach (var channel in layerChannels)
        {
            Console.WriteLine($"LAYERS-CHECK|{Path.GetFileName(psd)}|ink={channel.Name}|colour={channel.InkColor.Hex}|"
                + $"coveragePct={channel.CoveragePercent:0.0}|flat={(channel.IsFlat ? "yes" : "no")}");
        }
    }
    catch (Exception ex)
    {
        Console.WriteLine($"LAYERS-CHECK|{Path.GetFileName(psd)}|FAILED|{ex.GetType().Name}: {ex.Message}");
    }

    return;
}

if (args.Length > 0 && args[0] == "fragment-check")
{
    // صفر شظايا: عدد الجزر والبكسل قبل/بعد تنضيف الجزر الصغيرة على كل تصميم.
    var fragmentDesigns = args.Length > 1
        ? args.Skip(1).ToArray()
        : new[]
        {
            "tools/AllamErp.UiSnapshot/designs/silenced.jpg",
            "tools/AllamErp.UiSnapshot/designs/built-in-the-dark.jpg",
        };

    foreach (var design in fragmentDesigns)
    {
        if (!File.Exists(design))
        {
            Console.WriteLine($"FRAGMENT-CHECK|{design}|MISSING");
            continue;
        }

        var fragmentImage = RasterImporter.Load(design);
        foreach (var cleanup in new[] { false, true })
        {
            var fragmentOptions = new SeparationOptions
            {
                Process = SeparationProcess.SpotColor,
                MaxColors = 8,
                Dpi = 300,
                PrintWidthMm = 240,
            };
            fragmentOptions.Cleanup.Enabled = cleanup;
            var fragmentChannels = ProcessSeparator.Separate(fragmentImage, fragmentOptions, out _, out _);
            var report = ProcessSeparator.LastFragments;
            // القياس لازم يبقى موجود في الحالتين: بنعد الجزر بنفس الأداة لما التنضيف مقفول.
            if (report is null)
            {
                var islands = 0;
                long pixels = 0;
                foreach (var channel in fragmentChannels)
                {
                    pixels += channel.Coverage.CountNonZero();
                    FragmentCleaner.Clean(channel.Coverage, 1, false, out var inCount, out _, out _);
                    islands += inCount;
                }

                report = new FragmentCleaner.FragmentReport(fragmentChannels.Count, pixels, pixels,
                    islands, islands, 0, 0, 0);
            }

            Console.WriteLine(
                $"FRAGMENT-CHECK|{Path.GetFileName(design)}|cleanup={(cleanup ? "on" : "off")}|" +
                $"channels={report.Channels}|islandsBefore={report.IslandsBefore}|islandsAfter={report.IslandsAfter}|" +
                $"islandsRemoved={report.IslandsRemoved}|pixelsBefore={report.PixelsBefore}|" +
                $"pixelsAfter={report.PixelsAfter}|pixelsRemoved={report.PixelsRemoved}|" +
                $"minIsland={report.MinIslandPixels}");
        }
    }

    return;
}

if (args.Length > 0 && args[0] == "halftone-check")
{
    // قياس الهافتون: زوايا ٢٢٫٥/٦٧٫٥ و٤٥/٧٥، LPI ٢٥–٦٥، نقطة دايرة وبيضاوية،
    // وكمية الحبر (كثافة الحبر) وفرق تغطية الشاشة عن القناع لكل حالة.
    var halftoneDesign = args.Length > 1 ? args[1] : "synthetic-tonal";
    PixelBuffer halftoneImage;
    try
    {
        if (string.Equals(halftoneDesign, "synthetic-tonal", StringComparison.OrdinalIgnoreCase))
        {
            // تدرّج حقيقي: كل بكسل لونه بيتغير — ده اللي بيطلع قنوات فيها تدرّج فبتتحوّل هافتون.
            halftoneImage = new PixelBuffer(900, 600, 300);
            for (var y = 0; y < halftoneImage.Height; y++)
            for (var x = 0; x < halftoneImage.Width; x++)
            {
                var t = x / (double)(halftoneImage.Width - 1);
                var v = y / (double)(halftoneImage.Height - 1);
                var r = (byte)Math.Round(40 + 200 * t);
                var g = (byte)Math.Round(30 + 120 * v + 60 * t);
                var b = (byte)Math.Round(160 - 120 * t + 40 * v);
                halftoneImage.SetRgb(x, y, new Rgb(r, g, b));
            }
        }
        else
        {
            halftoneImage = File.Exists(halftoneDesign)
                ? RasterImporter.Load(halftoneDesign)
                : throw new FileNotFoundException(halftoneDesign);
        }
    }
    catch (Exception ex)
    {
        Console.WriteLine($"HALFTONE-CHECK|{halftoneDesign}|SKIPPED|{ex.GetType().Name}");
        return;
    }

    foreach (var preset in new[] { "pair22", "pair45" })
    foreach (var lpi in new[] { 25, 45, 65 })
    foreach (var shape in new[] { "round", "oval" })
    {
        var halftoneOptions = new SeparationOptions
        {
            Process = SeparationProcess.SpotColor,
            MaxColors = 8,
            Dpi = 300,
            PrintWidthMm = 240,
        };
        halftoneOptions.Halftone.Lpi = lpi;
        halftoneOptions.Halftone.DotShape = shape;
        halftoneOptions.Halftone.AnglePreset = preset;
        var halftoneChannels = ProcessSeparator.Separate(halftoneImage, halftoneOptions, out _, out var halftoneQuality);

        foreach (var channel in halftoneChannels.Where(c => !c.IsFlat))
        {
            var plate = channel.Coverage;
            var screen = HalftoneScreen.Screen(plate, 300, halftoneOptions.Halftone.EffectiveLpi,
                channel.AngleDegrees, halftoneOptions.Halftone.DotGainPercent,
                halftoneOptions.Halftone.MinDotPercent, halftoneOptions.Halftone.MaxDotPercent,
                halftoneOptions.Halftone.DotShape, halftoneOptions.Halftone.OvalRatio);
            double plateInk = plate.Data.Sum(v => (long)v) * 100.0 / (plate.Data.Length * 255.0);
            double screenInk = screen.Data.Sum(v => (long)v) * 100.0 / (screen.Data.Length * 255.0);
            Console.WriteLine(
                $"HALFTONE-CHECK|{Path.GetFileName(halftoneDesign)}|preset={preset}|lpi={lpi}|" +
                $"lpiUsed={halftoneOptions.Halftone.EffectiveLpi}|shape={shape}|channel={channel.Name}|" +
                $"angle={channel.AngleDegrees:0.0}|inkDensityPct={plateInk:0.00}|" +
                $"screenDensityPct={screenInk:0.00}|densityErrPct={Math.Abs(screenInk - plateInk):0.00}|" +
                $"plateCoveragePct={channel.CoveragePercent:0.00}|" +
                $"dEmean={halftoneQuality?.MeanDeltaE ?? 0:0.00}|dEmax={halftoneQuality?.MaxDeltaE ?? 0:0.00}");
        }
    }

    return;
}

if (args.Length > 0 && args[0] == "underbase-check")
{
    // قياس الأرضية البيضا الأوتوماتيك: تصميم بخلفية شفافة (صناعي) + التصميمات الحقيقية.
    // الرقم اللي بيهم: عدد أفلام الأرضية قبل/بعد، والبكسل اللي اتشال بالشوك ١ مم.
    var underbaseDesigns = args.Length > 1
        ? args.Skip(1).ToArray()
        : new[]
        {
            "synthetic-transparent",
            "tools/AllamErp.UiSnapshot/designs/silenced.jpg",
            "tools/AllamErp.UiSnapshot/designs/built-in-the-dark.jpg",
        };

    var garments = new[]
    {
        ("غامق", Rgb.FromHex("#1B1B2F")),
        ("فاتح", Rgb.FromHex("#FFFFFF")),
    };

    foreach (var design in underbaseDesigns)
    {
        PixelBuffer underbaseImage;
        try
        {
            if (string.Equals(design, "synthetic-transparent", StringComparison.OrdinalIgnoreCase))
            {
                // خلفية شفافة تمامًا + شكلين متلاصقين بحبر غامق.
                underbaseImage = new PixelBuffer(900, 900, 300);
                var dark = Rgb.FromHex("#B0202E");
                var blue = Rgb.FromHex("#1F3A93");
                for (var y = 0; y < underbaseImage.Height; y++)
                for (var x = 0; x < underbaseImage.Width; x++)
                {
                    var dx = x - 450;
                    var dy = y - 450;
                    var inside = dx * dx + dy * dy <= 300 * 300;
                    if (!inside) continue;
                    underbaseImage.SetRgb(x, y, x < 450 ? dark : blue);
                }
            }
            else if (File.Exists(design))
            {
                underbaseImage = RasterImporter.Load(design);
            }
            else
            {
                Console.WriteLine($"UNDERBASE-CHECK|{design}|MISSING");
                continue;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"UNDERBASE-CHECK|{design}|SKIPPED|{ex.GetType().Name}");
            continue;
        }

        foreach (var (garmentName, garment) in garments)
        {
            // تلات حالات: مقفول · شوك ١ مم بالظبط · شوك ١ مم مع حد أدنى للمساحة ٥٠٪.
            foreach (var (modeName, auto, floorPercent, shrinkMm) in new[]
                     { ("off", false, 0, 1.0), ("on", true, 0, 1.0), ("on-floor50", true, 50, 1.0),
                       ("on-shrink0.5", true, 0, 0.5) })
            {
                var underbaseOptions = new SeparationOptions
                {
                    Process = SeparationProcess.SpotColor,
                    MaxColors = 8,
                    Dpi = 300,
                    PrintWidthMm = 240,
                    GarmentColor = garment,
                };
                underbaseOptions.Underbase.AutoFromTransparency = auto;
                underbaseOptions.Underbase.MinAreaPercent = floorPercent;
                underbaseOptions.Underbase.AutoShrinkMm = shrinkMm;
                var underbaseChannels = ProcessSeparator.Separate(underbaseImage, underbaseOptions, out _, out _);
                var underbasePlates = underbaseChannels.Count(c => c.Kind == ChannelKind.Underbase);
                var report = ProcessSeparator.LastUnderbase;
                Console.WriteLine(
                    $"UNDERBASE-CHECK|{Path.GetFileName(design)}|garment={garmentName}:{garment.Hex}|" +
                    $"lum={garment.Luminance * 255:0}|mode={modeName}|" +
                    $"transparent={(report?.HasTransparency == true ? "yes" : "no")}|" +
                    $"transparentPct={100 * (report?.TransparentShare ?? 0):0.0}|" +
                    $"applied={(report?.Applied == true ? "yes" : "no")}|" +
                    $"silhouettePx={report?.SilhouettePixels ?? 0}|underbasePx={report?.ShrunkPixels ?? 0}|" +
                    $"removedPx={report?.ShrinkRemovedPixels ?? 0}|shrinkMm={report?.ShrinkMm ?? 0:0.0#}|" +
                    $"shrinkPx={report?.ShrinkPx ?? 0}|effectivePx={report?.EffectiveShrinkPx ?? 0}|floorPct={report?.FloorPercent ?? 0}|"
                    + $"removedShare={100 * (report?.ShrinkRemovedShare ?? 0):0}%|thinLineRisk={(report?.ThinLineRisk == true ? "yes" : "no")}|"
                    + $"plates={underbasePlates}|channels={underbaseChannels.Count}");
            }
        }
    }

    return;
}

if (args.Length > 0 && args[0] == "color-check")
{
    // قياس تقليل الألوان: نفس التصميم بيتفصل مرتين — قبل الدمج (MergeDeltaE = 0)
    // وبعد الدمج (٣). بنطبع عدد الألوان والأحبار وخطأ ΔE2000 في الحالتين.
    var designs = args.Length > 1
        ? args.Skip(1).ToArray()
        : new[]
        {
            "tools/AllamErp.UiSnapshot/designs/silenced.jpg",
            "tools/AllamErp.UiSnapshot/designs/built-in-the-dark.jpg",
            "synthetic",
            "synthetic-close",
        };

    foreach (var design in designs)
    {
        if (!design.StartsWith("synthetic", StringComparison.OrdinalIgnoreCase) && !File.Exists(design))
        {
            Console.WriteLine($"COLOR-CHECK|{design}|MISSING|||||");
            continue;
        }

        Allam.Separation.Core.PixelBuffer checkImage;
        try
        {
            // تصميم صناعي: ٤ درجات حمراء متقاربة (ΔE صغير) + درجتين أزرق متقاربين،
            // عشان قاعدة الدمج تتحقق بالأرقام مش بالكلام.
            if (string.Equals(design, "synthetic", StringComparison.OrdinalIgnoreCase)
                || string.Equals(design, "synthetic-close", StringComparison.OrdinalIgnoreCase))
            {
                checkImage = new Allam.Separation.Core.PixelBuffer(1200, 600, 300);
                // synthetic: درجات حمراء متقاربة + درجتين أزرق (نفس الصبغة).
                // synthetic-close: لونين صبغتهم مختلفة (أحمر باهت مقابل أخضر باهت) لكن
                // ΔE بينهم أقل من ٣ — دي الحالة اللي دمج ΔE بيمسكها ومجموعات الصبغة مش بتمسكها.
                var patches = string.Equals(design, "synthetic-close", StringComparison.OrdinalIgnoreCase)
                    ? new[]
                    {
                        Rgb.FromLab(55, 13, 2), Rgb.FromLab(55, 12, -3),
                        Rgb.FromLab(40, 10, 1), Rgb.FromLab(40, 9, -4),
                    }
                    : new[]
                    {
                        Rgb.FromHex("#C0392B"), Rgb.FromHex("#C23B2D"), Rgb.FromHex("#BE3729"),
                        Rgb.FromHex("#C13A2B"), Rgb.FromHex("#1F3A93"), Rgb.FromHex("#1F3A95"),
                    };
                var patchWidth = checkImage.Width / patches.Length;
                for (var p = 0; p < patches.Length; p++)
                for (var y = 0; y < checkImage.Height; y++)
                for (var x = p * patchWidth; x < Math.Min(checkImage.Width, (p + 1) * patchWidth); x++)
                    checkImage.SetRgb(x, y, patches[p]);
            }
            else
            {
                checkImage = RasterImporter.Load(design);
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"COLOR-CHECK|{Path.GetFileName(design)}|SKIPPED|{ex.GetType().Name}|||||");
            continue;
        }

        foreach (var merge in new[] { 0.0, 3.0 })
        {
            var checkOptions = new SeparationOptions
            {
                Process = SeparationProcess.SpotColor,
                MaxColors = 8,
                Dpi = 300,
                PrintWidthMm = 240,
            };
            checkOptions.Spot.MergeDeltaE = merge;
            var checkWatch = System.Diagnostics.Stopwatch.StartNew();
            var channels = SpotSeparator.Separate(checkImage, checkOptions, out _, out var quality);
            checkWatch.Stop();
            Console.WriteLine(
                $"COLOR-CHECK|{Path.GetFileName(design)}|merge={merge:0.#}|" +
                $"colors={quality.ColorsInFile}|inksBefore={quality.InksBeforeMerge}|" +
                $"inksAfter={quality.InksAfterMerge}|mean={quality.MeanDeltaE:0.000}|" +
                $"p95={quality.P95DeltaE:0.000}|max={quality.MaxDeltaE:0.000}|" +
                $"over3={quality.ShareOverThreePercent:0.00}|ms={checkWatch.ElapsedMilliseconds}|" +
                $"channels={channels.Count}");
            Console.WriteLine("   " + quality.Summary);
        }
    }

    return;
}

if (args.Length > 0 && args[0] == "color-buckets")
{
    // تشخيص: فين البكسلات اللي فوق ΔE ٣؟ بنعيد بناء اللون المطبوع من تغطية القنوات
    // بالترتيب على لون القماش، وبنقسّم الخطأ على نطاقات إضاءة L* في التصميم.
    var designs = args.Length > 1 ? args.Skip(1).ToArray() : new[] { "tools/AllamErp.UiSnapshot/designs/silenced.jpg" };
    foreach (var design in designs)
    {
        if (!File.Exists(design)) { Console.WriteLine($"BUCKET-CHECK|{design}|MISSING"); continue; }
        var bucketImage = RasterImporter.Load(design);
        var bucketOptions = new SeparationOptions
        {
            Process = SeparationProcess.SpotColor,
            MaxColors = 8,
            Dpi = 300,
            PrintWidthMm = 240,
        };
        var channels = SpotSeparator.Separate(bucketImage, bucketOptions, out _, out _);
        var garment = bucketOptions.GarmentColor;
        var bands = new long[5];
        var bandsOver = new long[5];
        var bandSum = new double[5];
        long total = 0, over = 0;
        for (var y = 0; y < bucketImage.Height; y++)
        for (var x = 0; x < bucketImage.Width; x++)
        {
            if (bucketImage.GetAlpha(x, y) < 8) continue;
            var original = bucketImage.GetRgb(x, y);
            if (Rgb.Distance(original, garment) <= 6) continue;
            var printed = garment;
            foreach (var channel in channels.OrderBy(c => c.PressOrder))
            {
                var coverage = channel.Coverage[x, y] / 255.0;
                if (coverage <= 0) continue;
                printed = new Rgb(
                    (byte)Math.Round(printed.R + (channel.InkColor.R - printed.R) * coverage),
                    (byte)Math.Round(printed.G + (channel.InkColor.G - printed.G) * coverage),
                    (byte)Math.Round(printed.B + (channel.InkColor.B - printed.B) * coverage));
            }

            var delta = ColorDifference.DeltaE2000(original, printed);
            var (l, _, _) = Rgb.ToLab(original);
            var band = Math.Clamp((int)(l / 20), 0, 4);
            bands[band]++;
            bandSum[band] += delta;
            total++;
            if (delta > 3) { bandsOver[band]++; over++; }
        }

        Console.WriteLine($"BUCKET-CHECK|{Path.GetFileName(design)}|channels={channels.Count}|total={total}|over3={over * 100.0 / Math.Max(1, total):0.00}");
        for (var b = 0; b < 5; b++)
        {
            if (bands[b] == 0) continue;
            Console.WriteLine($"BUCKET-CHECK|{Path.GetFileName(design)}|L={b * 20}-{b * 20 + 20}|px={bands[b]}" +
                $"|share={(bands[b] * 100.0 / Math.Max(1, total)):0.00}|over3={(bandsOver[b] * 100.0 / Math.Max(1, bands[b])):0.00}" +
                $"|meanDE={bandSum[b] / bands[b]:0.00}|ofOver={(bandsOver[b] * 100.0 / Math.Max(1, over)):0.00}");
        }
    }

    return;
}

if (args.Length > 0 && args[0] == "update-check")
{
    // فحص تحديث حقيقي على endpoint المشروع — بنطبع الحالة والرسالة بالأرقام.
    // مفيش إصدار منشور (٤٠٤) نتيجة عادية مش فشل.
    var endpoint = args.Length > 1 ? args[1] : Allam.Separation.Update.SeparationUpdate.DefaultManifestUrl;
    var current = Allam.Separation.Update.SeparationUpdate.CurrentVersion;
    Console.WriteLine($"update endpoint: {endpoint}");
    Console.WriteLine($"current version: {current}");
    var status = Allam.Separation.Update.SeparationUpdate
        .CheckUrlAsync(current, endpoint)
        .GetAwaiter()
        .GetResult();
    Console.WriteLine($"state: {status.State}");
    Console.WriteLine($"latest: {status.LatestVersion ?? "-"}");
    Console.WriteLine($"message: {status.Message}");
    Console.WriteLine($"url: {status.DownloadUrl ?? "-"}");
    Console.WriteLine($"UPDATE-CHECK|{status.State}|{status.LatestVersion ?? "-"}|{status.Message}");
    return;
}

if (args.Length > 0 && args[0] == "size-check")
{
    // فحص مقاس الفيلم من الملف نفسه: بنرسم PNG وبنقيس عرض التصميم جوّاه بالمليمتر
    // (مش من الشبلونة اللي في الذاكرة)، وبنفحص صفحة الـPDF من الـMediaBox.
    var dpi = args.Length > 1 ? double.Parse(args[1]) : 600.0;
    var printWidthMm = args.Length > 2 ? double.Parse(args[2]) : 280.0;
    var temp = Path.Combine(Path.GetTempPath(), "film-size-check");
    Directory.CreateDirectory(temp);

    var cases = new List<(string Label, FilmSize Size, double CustomW, double CustomH)>
    {
        ("A4", FilmSize.A4, 0, 0),
        ("A3", FilmSize.A3, 0, 0),
        ("A3Plus", FilmSize.A3Plus, 0, 0),
        ("Custom 300×300", FilmSize.Custom, 300, 300),
    };

    Console.WriteLine($"== فحص مقاس الفيلم ١:١ — عرض طباعة {printWidthMm:0.0} مم على {dpi:0} DPI ==");
    foreach (var (label, size, cw, ch) in cases)
    {
        var filmOptions = new SeparationOptions { Dpi = dpi, PrintWidthMm = printWidthMm };
        filmOptions.Film.Size = size;
        if (size == FilmSize.Custom)
        {
            filmOptions.Film.CustomWidthMm = cw;
            filmOptions.Film.CustomHeightMm = ch;
        }

        filmOptions.Registration.Enabled = false;
        filmOptions.Registration.ShowLayerName = false;
        filmOptions.Film.MirrorForExposure = false;

        // شبلونة بعرض الطباعة بالظبط وارتفاع ١٫٢× — تغطية كاملة عشان حدود الحبر = حدود التصميم.
        var (pw, ph) = (new Mask(100, 120)).PrintPixels(printWidthMm, dpi);
        var plate = new Mask(pw, ph);
        Array.Fill(plate.Data, (byte)255);
        var channel = new SeparationChannel { Name = "أسود", InkColor = Rgb.Black, Coverage = plate };

        var rows = new FilmRows(filmOptions, plate, channel);
        var png = Path.Combine(temp, $"size-{label.Replace(' ', '-')}.png");
        PngGrayWriter.Write(png, rows.Width, rows.Height, dpi, rows.Rows());
        var probe = PngProbe.Read(png);
        var bounds = probe.InkBoundsMm();

        Console.WriteLine($"-- الورقة المطلوبة {label} → المستخدمة {rows.Layout.SheetLabel} " +
                          $"({rows.Layout.SheetWidthMm:0.0}×{rows.Layout.SheetHeightMm:0.0} مم)");
        Console.WriteLine($"   الشبلونة {pw}×{ph} بكسل = {printWidthMm:0.0}×{printWidthMm * ph / pw:0.00} مم");
        Console.WriteLine($"   الفيلم {rows.Width}×{rows.Height} بكسل | pHYs {(probe.HasPhys ? probe.PixelsPerMetreX.ToString() : "مفيش")} " +
                          $"بكسل/متر وحدة {probe.UnitSpecifier} = {probe.DpiX:0.00} DPI");
        Console.WriteLine($"   المطبوع من الـPNG: {bounds.Width:0.00}×{bounds.Height:0.00} مم | " +
                          $"الفرق عن المطلوب {bounds.Width - printWidthMm:+0.00;-0.00;0.00} مم | " +
                          $"داخل في الورقة: {(rows.Layout.Fits ? "نعم" : "لأ")}");
        if (rows.Layout.Warning is not null) Console.WriteLine($"   تحذير: {rows.Layout.Warning}");

        var pdf = Path.Combine(temp, $"size-{label.Replace(' ', '-')}.pdf");
        using (var writer = new FilmPdfWriter(pdf))
            writer.AddPage(rows.Layout.SheetWidthMm, rows.Layout.SheetHeightMm, rows.Width, rows.Height,
                rows.Rows(), channel.Name);
        var tif = Path.Combine(temp, $"size-{label.Replace(' ', '-')}.tif");
        FilmTiffWriter.Write(tif, rows.Width, rows.Height, dpi, rows.Rows());
        var tiff = TiffProbe.Read(tif);
        var tiffBounds = tiff.InkBoundsMm();
        Console.WriteLine($"   TIFF: {tiff.Width}×{tiff.Height} بكسل، {tiff.DpiX:0.0} DPI في الوسوم، " +
                          $"المطبوع {tiffBounds.Width:0.00}×{tiffBounds.Height:0.00} مم، " +
                          $"{new FileInfo(tif).Length / 1024} كيلو");
        var (pages, sizes) = PdfProbe.Read(pdf);
        Console.WriteLine($"   PDF: {pages} صفحة، " +
                          $"{string.Join(" / ", sizes.Select(s => $"{s.WidthMm:0.0}×{s.HeightMm:0.0} مم"))}، " +
                          $"{new FileInfo(pdf).Length / 1024} كيلو");
    }

    // الحالة اللي لازم تترفض: تصميم أوسع من أكبر ورقة — مفيش قص ومفيش تقسيم.
    var tooBig = new SeparationOptions { Dpi = dpi, PrintWidthMm = 400 };
    tooBig.Film.Size = FilmSize.Custom;
    tooBig.Film.CustomWidthMm = 300;
    tooBig.Film.CustomHeightMm = 300;
    tooBig.Registration.Enabled = false;
    tooBig.Registration.ShowLayerName = false;
    var bigPlate = new Mask(100, 120);
    var (bw, bh) = bigPlate.PrintPixels(400, dpi);
    var tooBigPlate = new Mask(bw, bh);
    Array.Fill(tooBigPlate.Data, (byte)255);
    var layout = FilmLayout.Compute(tooBig, bw, bh);
    Console.WriteLine($"-- الحالة اللي لازم تترفض: تصميم ٤٠٠ مم على ورقة ٣٠٠×٣٠٠ مخصصة");
    Console.WriteLine($"   داخل: {(layout.Fits ? "نعم" : "لأ")} | مقفول: {(layout.Blocked ? "نعم" : "لأ")}");
    Console.WriteLine($"   التحذير: {layout.Warning}");
    return;
}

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

// حدود التكافؤ: p99.9 ≤ 1.22 بكسل وفرق بكسلات ≤ 0.03%، وأي إزاحة أكبر من 3 بكسل = وقوف.
const double ParityEdgePx = 1.22;
const double ParityPixelShare = 0.0003;
const double ParityStopPx = 3.0;

if (args.Length > 0 && args[0] == "svg-check")
{
    // مقارنة المتجه بالنقطي على نفس التصميم: نفس الفصل، نفس المقاس، والفرق في حِدّة الحافة.
    // الأول: SVG بيترسم على شبكة الفيلم مباشرة (٢٨٠ مم × ٧٢٠ دي بي آي).
    // التاني: نفس التصميم مكبوس PNG على ٣٠٠ دي بي آي (زي ما بيطلع من برنامج الرسم) وبعدين
    // المحرك بيكبّره لشبكة الفيلم — وده اللي بياكل الحواف.
    var svgPath = args.Length > 1 ? args[1] : "tools/AllamErp.UiSnapshot/designs/vector-proof.svg";
    var svgOut = args.Length > 2 ? args[2] : Path.Combine(Path.GetTempPath(), "allam-svg-check");
    Directory.CreateDirectory(svgOut);

    // عرض الطباعة اختياري (البند الرابع): تصميم ٢٨٠ مم على ٧٢٠ دي بي آي = ٦٧ مليون بكسل،
    // وده بيقرب من سقف ذاكرة أي جهاز. القياس بيتعمل على أي عرض بنفس الطريقة.
    var proofWidthMm = args.Length > 3 && double.TryParse(args[3], out var widthArg) ? widthArg : 280;
    const double proofDpi = 720;
    var proofOptions = new SeparationOptions
    {
        Process = SeparationProcess.VectorFlatArt,
        MaxColors = 8,
        Dpi = proofDpi,
        PrintWidthMm = proofWidthMm,
    };

    // قياس الذاكرة والوقت: من غير الساعة دي مفيش رقم «قبل» على الكوميت الحالي.
    var memoryWatch = System.Diagnostics.Stopwatch.StartNew();
    var vector = Allam.Separation.Vector.SvgRasterizer.Render(svgPath,
        new Allam.Separation.Vector.SvgRenderOptions(proofWidthMm, proofDpi));
    memoryWatch.Stop();
    if (!vector.Ok)
    {
        Console.WriteLine($"SVG-CHECK|{Path.GetFileName(svgPath)}|REFUSED|{vector.Message}");
        return;
    }

    // الدقة الفعلية بعد ميزانية البكسل — الفصل بيمشي على نفس الرقم.
    proofOptions.Dpi = vector.EffectiveDpi > 0 ? vector.EffectiveDpi : proofDpi;

    var vectorPipeline = new SeparationPipeline();
    var vectorFilms = vectorPipeline.RunToFiles(vector.Image!, proofOptions,
        ch => Path.Combine(svgOut, $"svg-{ch.Name}.png"), out var vectorNotes,
        SeparationPipeline.FilmOutputFormat.Png);

    // مسار القياس: المتجه بس، من غير نسخة الـPNG ولا مقاييس الحدود — نفس مسار التطبيق الحقيقي.
    // peakMb = أعلى ذاكرة عمل للحاوية (PeakWorkingSet64)، وms = زمن الرسم لوحده.
    var vectorOnly = args.Length > 4 && args[4].Equals("vector-only", StringComparison.OrdinalIgnoreCase);
    if (vectorOnly)
    {
        var peakMb = System.Diagnostics.Process.GetCurrentProcess().PeakWorkingSet64 / (1024.0 * 1024.0);
        Console.WriteLine($"SVG-CHECK|{Path.GetFileName(svgPath)}|vectorOnly|vectorInks={vectorFilms.Count}" +
                          $"|dpi={proofOptions.Dpi:0}|px={vector.Image!.Width}x{vector.Image.Height}" +
                          $"|peakMb={peakMb:0}|ms={memoryWatch.ElapsedMilliseconds}|out={svgOut}");
        return;
    }

    // نسخة PNG كما تُصدَّر من برنامج الرسم: ٣٠٠ دي بي آي.
    var exported = Allam.Separation.Vector.SvgRasterizer.Render(svgPath,
        new Allam.Separation.Vector.SvgRenderOptions(proofWidthMm, Math.Min(300, proofOptions.Dpi)));
    var pngPath = Path.Combine(svgOut, "export-300dpi.png");
    WriteRgbaPng(exported.Image!, pngPath, 300);
    var pngImage = RasterImporter.Load(pngPath);

    var pngPipeline = new SeparationPipeline();
    var pngFilms = pngPipeline.RunToFiles(pngImage, proofOptions,
        ch => Path.Combine(svgOut, $"png-{ch.Name}.png"), out _,
        SeparationPipeline.FilmOutputFormat.Png);

    var palette = new[]
    {
        Rgb.FromHex("#C0392B"), Rgb.FromHex("#F2C200"), Rgb.FromHex("#0A7A3C"), Rgb.FromHex("#111111"),
    };
    // الفرق الحقيقي مش لون مخلوط — الراسم بيسلّم ألوان سادة في الحالتين. الفرق إن حد المتجه
    // بيقع على شبكة ٧٢٠، وحد الـPNG محبوس على شبكة ٣٠٠ (خطوات ٢٫٤ بكسل بعد التكبير).
    // فالمقياس: أكبر قفزة في مكان الحد بين صف وصف، ونصيب الصفوف اللي بتقفز بكسلين أو أكتر.
    var vectorPlate = FirstPlate(vector.Image!, proofOptions);
    var pngPlate = FirstPlate(pngImage, proofOptions);
    var vectorStep = Staircase(vectorPlate);
    var pngStep = Staircase(pngPlate);
    var diffShare = PlateDiff(vectorPlate, pngPlate);
    // الحكم اللي اتفقنا عليه: p99.9 بيحرس تعرّج الحافة، وفرق البكسلات بيحرس الإزاحة الكلية.
    // إزاحة موحّدة ١ بكسل لازم تفشل حتى لو كل حافة نضيفة — ده misregistration مش ضجيج.
    var edgeShift = EdgeShift(vectorPlate, pngPlate);
    var parityPass = edgeShift.P999 <= ParityEdgePx && diffShare.Share <= ParityPixelShare;
    var parity = edgeShift.Max > ParityStopPx ? "STOP" : parityPass ? "PASS" : "FAIL";

    Console.WriteLine(
        $"SVG-CHECK|{Path.GetFileName(svgPath)}|vectorInks={vectorFilms.Count}|pngInks={pngFilms.Count}" +
        $"|vectorMedianRunPx={vectorStep.MedianRun:0.0}|pngMedianRunPx={pngStep.MedianRun:0.0}" +
        $"|vectorRows={vectorStep.Rows}|pngRows={pngStep.Rows}" +
        $"|plateDiffPx={diffShare.Different}|plateDiffShare={diffShare.Share:0.0000}" +
        $"|edgeP999={edgeShift.P999:0.00}|edgeMax={edgeShift.Max:0.00}|edges={edgeShift.Count}" +
        $"|parity={parity}|out={svgOut}");
    foreach (var note in vectorNotes) Console.WriteLine($"SVG-CHECK-NOTE|{note}");
    return;
}

/// <summary>
/// إزاحة الحدود بين فيلمين: لكل تحوّل حبر↔فراغ في الثاني، المسافة لأقرب تحوّل في الأول
/// على نفس الصف (وبعدين نفس العمود). p99.9 بيوصف تعرّج الحافة، وmax بيوصف الإزاحة الكلية.
/// الصفوف اللي ملهاش حدود في الأول بتتخطى — مش بتتحسب صفر.
/// </summary>
static (double P999, double Max, long Count) EdgeShift(Mask a, Mask b)
{
    var distances = new List<double>();
    var height = Math.Min(a.Height, b.Height);
    for (var y = 0; y < height; y++)
        AppendNearest(Transitions(a, y, horizontal: true), Transitions(b, y, horizontal: true), distances);
    var width = Math.Min(a.Width, b.Width);
    for (var x = 0; x < width; x++)
        AppendNearest(Transitions(a, x, horizontal: false), Transitions(b, x, horizontal: false), distances);

    if (distances.Count == 0) return (0, 0, 0);
    distances.Sort();
    var index = Math.Clamp((int)Math.Floor(0.999 * (distances.Count - 1)), 0, distances.Count - 1);
    return (distances[index], distances[^1], distances.Count);
}

/// <summary>مواضع تغيّر الحبر في صف (horizontal) أو عمود، بالبكسل.</summary>
static int[] Transitions(Mask mask, int line, bool horizontal)
{
    var found = new List<int>();
    if (horizontal)
    {
        if (line >= mask.Height) return Array.Empty<int>();
        var previous = mask.Data[line * mask.Width] > 128;
        for (var x = 1; x < mask.Width; x++)
        {
            var current = mask.Data[line * mask.Width + x] > 128;
            if (current != previous) found.Add(x);
            previous = current;
        }
    }
    else
    {
        if (line >= mask.Width) return Array.Empty<int>();
        var previous = mask.Data[line] > 128;
        for (var y = 1; y < mask.Height; y++)
        {
            var current = mask.Data[y * mask.Width + line] > 128;
            if (current != previous) found.Add(y);
            previous = current;
        }
    }
    return found.ToArray();
}

/// <summary>لكل موضع في to، المسافة لأقرب موضع في from (from مفروض مرتب).</summary>
static void AppendNearest(int[] from, int[] to, List<double> distances)
{
    if (to.Length == 0) return;
    if (from.Length == 0) return;
    foreach (var target in to)
    {
        var index = Array.BinarySearch(from, target);
        if (index >= 0) { distances.Add(0); continue; }
        index = ~index;
        var best = double.PositiveInfinity;
        if (index < from.Length) best = Math.Min(best, Math.Abs((double)from[index] - target));
        if (index > 0) best = Math.Min(best, Math.Abs((double)from[index - 1] - target));
        if (!double.IsInfinity(best)) distances.Add(best);
    }
}

/// <summary>أول قناة (أكبر حبر) عند دقة الفيلم، بعتبة ١٢٨ زي مسار المتجه بالظبط.</summary>
static Mask FirstPlate(PixelBuffer image, SeparationOptions options)
{
    var channels = ProcessSeparator.Separate(image, options, out _);
    var first = channels.OrderByDescending(c => c.Coverage.Data.Count(v => v > 128)).First();
    var (width, height) = first.Coverage.PrintPixels(options.PrintWidthMm, options.Dpi);
    var plate = first.Coverage.Resize(width, height);
    for (var i = 0; i < plate.Data.Length; i++) plate.Data[i] = plate.Data[i] >= 128 ? (byte)255 : (byte)0;
    return plate;
}

/// <summary>
/// فرق الفيلمين بكسل ببكسل: كام بكسل حبر في واحد ومش حبر في التاني. الرقم ده هو اللي
/// بيتشاف عند ١:١ على الحدود — وكل ما كان أصغر كان الحدين أقرب لبعض.
/// </summary>
static (long Different, double Share) PlateDiff(Mask a, Mask b)
{
    var width = Math.Min(a.Width, b.Width);
    var height = Math.Min(a.Height, b.Height);
    var different = 0L;
    for (var y = 0; y < height; y++)
    for (var x = 0; x < width; x++)
    {
        var left = a.Data[y * a.Width + x] > 128;
        var right = b.Data[y * b.Width + x] > 128;
        if (left != right) different++;
    }

    var total = (long)width * height;
    return (different, total == 0 ? 0 : different / (double)total);
}

/// <summary>
/// سلّم الحافة: طول القطعة اللي مكان الحد فيها ثابت بالبكسل (median)، ومكان أول بكسل حبر
/// في كل صف. حد مرسوم على شبكة ١ بكسل بيقفز كل صف (طول القطعة ١)، وحد صورة ٣٠٠ دي بي آي
/// مكبّرة ٢٫٤ مرة بيقف ثابت ٢–٣ صفوف ورا بعض — وده اللي بيبان زي سلّم عند ١:١.
/// </summary>
static (int Rows, double MedianRun, int MaxJump) Staircase(Mask plate)
{
    var edges = new List<int>();
    for (var y = 0; y < plate.Height; y++)
    {
        var edge = -1;
        for (var x = 0; x < plate.Width; x++)
            if (plate.Data[y * plate.Width + x] > 128) { edge = x; break; }
        if (edge >= 0) edges.Add(edge);
    }

    if (edges.Count == 0) return (0, 0, 0);

    var runs = new List<int>();
    var current = 1;
    var maxJump = 0;
    for (var i = 1; i < edges.Count; i++)
    {
        var jump = Math.Abs(edges[i] - edges[i - 1]);
        maxJump = Math.Max(maxJump, jump);
        if (jump == 0)
        {
            current++;
        }
        else
        {
            runs.Add(current);
            current = 1;
        }
    }

    runs.Add(current);
    runs.Sort();
    var median = runs[runs.Count / 2];
    return (edges.Count, median, maxJump);
}

/// <summary>
/// عرض شريط الألوان المخلوطة على الحواف بالبكسل: عدد بكسلات الحافة المخلوطة ÷ عدد بكسلات
/// الحدود. الرقم الأصغر = حافة أحدّ. الألوان المخلوطة = أي لون مش من لوحة التصميم ولا الأرضية.
/// </summary>
static (long Blend, long Edges, double Band) EdgeBand(PixelBuffer image, Rgb[] palette, Rgb background)
{
    static bool Near(Rgb a, Rgb b) => Math.Abs(a.R - b.R) <= 10 && Math.Abs(a.G - b.G) <= 10 && Math.Abs(a.B - b.B) <= 10;
    var blend = 0L;
    var edges = 0L;
    for (var y = 1; y < image.Height - 1; y++)
    for (var x = 1; x < image.Width - 1; x++)
    {
        var c = image.GetRgb(x, y);
        var inPalette = palette.Any(p => Near(c, p)) || Near(c, background);
        if (!inPalette) blend++;
        // حدود = بكسل حبر جوه جنبه أرضية أو العكس.
        var isInk = palette.Any(p => Near(c, p));
        var right = image.GetRgb(x + 1, y);
        var rightInk = palette.Any(p => Near(right, p));
        if (isInk != rightInk) edges++;
    }

    return (blend, edges, edges == 0 ? 0 : blend / (double)edges);
}

/// <summary>كاتب PNG ملوّن بسيط (RGBA ٨ بت) عشان ملف التصدير يبقى ملف حقيقي على القرص.</summary>
static void WriteRgbaPng(PixelBuffer image, string path, double dpi)
{
    using var file = File.Create(path);
    file.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
    var header = new byte[13];
    WriteBig(header, 0, image.Width);
    WriteBig(header, 4, image.Height);
    header[8] = 8;
    header[9] = 6; // RGBA
    Chunk(file, "IHDR", header);

    var ppm = (int)Math.Round(dpi * 10000 / 25.4);
    var phys = new byte[9];
    WriteBig(phys, 0, ppm);
    WriteBig(phys, 4, ppm);
    phys[8] = 1;
    Chunk(file, "pHYs", phys);

    var raw = new MemoryStream();
    var row = new byte[image.Width * 4 + 1];
    for (var y = 0; y < image.Height; y++)
    {
        row[0] = 0;
        for (var x = 0; x < image.Width; x++)
        {
            var c = image.GetRgb(x, y);
            var offset = 1 + x * 4;
            row[offset] = c.R;
            row[offset + 1] = c.G;
            row[offset + 2] = c.B;
            row[offset + 3] = 255;
        }

        raw.Write(row);
    }

    // zlib: هيدر ٢ بايت + deflate + Adler-32 في الآخر. من غير الـAdler الملف بيتقرا تالف.
    var filtered = raw.ToArray();
    var compressed = new MemoryStream();
    compressed.WriteByte(0x78);
    compressed.WriteByte(0x9C);
    using (var deflate = new System.IO.Compression.DeflateStream(compressed,
               System.IO.Compression.CompressionLevel.Fastest, true))
    {
        deflate.Write(filtered, 0, filtered.Length);
    }

    uint adlerA = 1, adlerB = 0;
    foreach (var value in filtered)
    {
        adlerA = (adlerA + value) % 65521;
        adlerB = (adlerB + adlerA) % 65521;
    }

    var adler = (adlerB << 16) | adlerA;
    compressed.WriteByte((byte)((adler >> 24) & 0xFF));
    compressed.WriteByte((byte)((adler >> 16) & 0xFF));
    compressed.WriteByte((byte)((adler >> 8) & 0xFF));
    compressed.WriteByte((byte)(adler & 0xFF));

    Chunk(file, "IDAT", compressed.ToArray());
    Chunk(file, "IEND", Array.Empty<byte>());

    static void WriteBig(byte[] target, int offset, int value)
    {
        target[offset] = (byte)((value >> 24) & 0xFF);
        target[offset + 1] = (byte)((value >> 16) & 0xFF);
        target[offset + 2] = (byte)((value >> 8) & 0xFF);
        target[offset + 3] = (byte)(value & 0xFF);
    }

    static void Chunk(Stream stream, string type, byte[] data)
    {
        var length = new byte[4];
        WriteBig(length, 0, data.Length);
        stream.Write(length);
        var typeBytes = System.Text.Encoding.ASCII.GetBytes(type);
        stream.Write(typeBytes);
        stream.Write(data);
        var crc = Crc32(typeBytes, data);
        var crcBytes = new byte[4];
        WriteBig(crcBytes, 0, unchecked((int)crc));
        stream.Write(crcBytes);
    }

    static uint Crc32(byte[] a, byte[] b)
    {
        uint crc = 0xFFFFFFFF;
        foreach (var value in a.Concat(b))
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++)
                crc = (crc & 1) != 0 ? 0xEDB88320 ^ (crc >> 1) : crc >> 1;
        }

        return crc ^ 0xFFFFFFFF;
    }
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
    Console.WriteLine($"    بكسلات تحت العتبة (٠–١٢٧): {partial.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} = {partial * 100.0 / f.Plate.Data.Length:0.00}٪");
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
