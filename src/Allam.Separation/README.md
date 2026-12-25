# Allam.Separation — محرك فصل تصميمات السلك سكرين

مكتبة C#/.NET 8 مستقلة (بدون واجهة ولا قاعدة بيانات). تأخذ تصميمًا وتُخرج قنوات جاهزة للشبلونات مع الأرضية والريجستري والأفلام وتقدير الحبر.

## الهافتون (النقط والدرجات)

محرك الهافتون كامل ومستقل: كل شبلونة ليها خطة (`SeparationChannel.Plan`) بتحوّل تغطية
التصميم لتغطية فيلم جاهزة، والفيلم والمعاينة والتقرير كلهم بيقروا من نفس الخطة.

```csharp
options.Halftone.Lpi = 45;                 // ٣٥–٦٥؛ بينزل تلقائي لو الشبلونة أرق
options.MeshLinesPerCm = 62;               // 62T = 156 mesh ← أعلى LPI آمن 45
options.Halftone.Shape = DotShape.Ellipse; // دائري/بيضاوي/مربع/معيّن/خطوط
options.Halftone.DotGainPercent = 20;      // ٥٠٪ فيلم بتطبع ٧٠٪ على القماش
options.Halftone.ToneCurvePreset = "fabric-25";   // أو ToneCurvePoints من طبوعة تجريبية
options.Halftone.DotStrengthPercent = 100; // قوة النقطة: ٥٠–٢٠٠٪ (١٠٠ = التعويض بالظبط)
options.Halftone.MinDotPercent = 2;        // تحتها النقطة مش هتحمل
options.Halftone.MaxDotPercent = 95;       // فوقها النقطة بتقفل وتبقى سادة
options.Halftone.AutoLpiFromMesh = true;

var result = new SeparationEngine().Separate(image, options);
foreach (var report in result.Halftone)    // تقرير لكل شبلونة قبل الطباعة
    Console.WriteLine(HalftoneQuality.Describe(report));

HalftoneProofSheet.Save(                  // ورقة بروفة: سلم درجات بالنقط الحقيقية
    result.Channels.Where(c => c.Plan is { IsHalftone: true })
          .Select(c => (c.Name, c.Plan!)),
    "proof.png");
```

- **الزوايا**: الأسود ٤٥° دايمًا، والألوان ١٥/٧٥/٠/٣٠ — بفرق ٣٠° على الأقل، والتحذير بيطلع لو مستحيل.
- **شكل النقطة**: كل شكل بيترتّب على شبكة البكسل نفسها (rank)، فمساحة الحبر عند أي درجة
  = الدرجة المطلوبة ±١٪ مهما كان الشكل.
- **منحنى الدرجات**: نموذج `G·sin(πf)` أو قياسات من طبوعة تجريبية (فيلم٪ ← مطبوع٪)،
  والمحرك بيعكسه عشان اللي في الملف يطلع زي ما هو مطبوع.
- **السرعة**: جدول الـthreshold بيتحسب مرة لكل دورة السكرين، فالقناة A3 عند ٦٠٠ DPI
  بتتسكرين في ~٨٠ مللي بدل ~١١٠٠ (١٤ ضعف).

## الاستخدام الأساسي

```csharp
using Allam.Separation.Colors;
using Allam.Separation.Import;
using Allam.Separation.Output;
using Allam.Separation.Separation;

var image = RasterImporter.Load("design.png");   // PNG / JPG
// أو: SvgImporter.Load("design.svg", 300)
// أو: PdfImporter.Load("design.pdf", 300)

var options = new SeparationOptions
{
    TargetChannelCount = 7,      // أقل شبلونات بأقل فرق لوني (1..16، العملي 8)
    Dpi = 600,                   // دقة الأفلام (300 خيار للسرعة)
};
options.Garment.Color = Rgb.FromHex("#101018");   // لون الخام من أمر الشغل
options.Underbase.AmountMm = 0.2;                 // الأرضية أصغر بـ ٠.٢ مم — رقم حر ٠..٢
options.Choke.UnderBlackMm = 0.3;                 // تخويش تحت الأسود

var result = new SeparationEngine().Separate(image, options);

foreach (var channel in result.Channels)          // مرتّبة بترتيب البرس
{
    var film = FilmRenderer.Render(channel, result.Layout, result.Options);
    PngExporter.Save(film, $"film-{channel.PressOrder:00}.png");
}

byte[] filmsPdf  = PdfExporter.BuildFilmsPdf(result);          // صفحة لكل قناة (× كل جزء)
byte[] layersPdf = LayeredPdfWriter.Build(result);             // ملف واحد بكل الطبقات (OCG)
var dcs2         = Dcs2Exporter.Build(result, "job-1460");     // كومبوزيت + بلاطة لكل قناة
string svg       = SvgExporter.Build(result.Channels[0], result.Layout, result.Options);
double inkGrams  = result.Ink.TotalInkGrams;                   // حبر القطعة
```

## مرجع الـAPI اللي الواجهة هتستخدمه

### الاستيراد
| الدالة | المدخلات | المخرجات |
| --- | --- | --- |
| `RasterImporter.Load(string path, double? dpiOverride = null)` | مسار PNG/JPG | `PixelBuffer` (يقرأ DPI من pHYs، والافتراضي 300) |
| `RasterImporter.Load(Stream, double?)` | ستريم | `PixelBuffer` |
| `RasterImporter.Decode(byte[] bytes, double dpi)` | بايتات صورة | `PixelBuffer` |
| `SvgImporter.Load(string path, double dpi = 300)` / `(Stream, double)` | SVG | `PixelBuffer` مرسوم بالدقة المطلوبة |
| `PdfImporter.Load(string path, double? dpiOverride = null, int pageNumber = 1)` | PDF | `PixelBuffer` (مسارات فيكتور، وإلا الصورة المدمجة) |

### المحرك
| الدالة | المدخلات | المخرجات |
| --- | --- | --- |
| `new SeparationEngine().Separate(PixelBuffer source, SeparationOptions? options = null)` | صورة + إعدادات | `SeparationResult` |
| `SeparationEngine.GenerateBlackTone(PixelBuffer, BlackLevel)` | صورة + درجة | `Mask` الأسود المولّد |
| `ColorQuantizer.Quantize(PixelBuffer, int maxColors, byte alphaThreshold = 8, double minShare = 0.001)` | صورة | `QuantizedImage` (بالِت + خريطة فهارس) |
| `ColorDetector.Detect(PixelBuffer, double minShare = 0.001)` | صورة | `List<ColorBucket>` |

### الإعدادات — `SeparationOptions`
| الخاصية | الافتراضي | المعنى |
| --- | --- | --- |
| `Mode` | `FullColor` | `FullColor` / `Grayscale` (أرضية + رمادي + هاياليت) / `Duotone` |
| `TargetChannelCount` | 7 | هدف عدد الشبلونات بعد الدمج |
| `MaxChannels` | 16 | الحد الأقصى |
| `MergeDeltaEMin` | 5 | أي دمج أقل من كده يطلع تحذير |
| `MinChannelPixelShare` | 0.001 | أي لون أقل من النسبة دي بيتحسب حافة ويتدمج |
| `GenerateBlack` | false | توليد قناة أسود |
| `BlackLevel` | `Detailed` | `Skeletal` / `Detailed` / `Sharper` |
| `KnockoutWhite` | false | إلغاء شبلونة الأبيض وخلي الأرضية تعمل الهاياليت |
| `BlackEarly` | false | الأسود يطبع بعد الأرضية على طول (ترتيب دليل البرنامج). مطفّي: الورشة بتطبع الأسود آخر لون |
| `ColorCrunch` | false | دمج أقرب القنوات تلقائيًا لحد عدد محطات البرس (اقتراح لما القنوات تزيد) |
| `SpreadAngles` | true | يباعد الزوايا ٣٠° تلقائيًا ويبلّغ عن كل تغيير |
| `PressStations` | 8 | عدد محطات البرس (تحذير لو القنوات أكتر) |
| `Dpi` | 600 | دقة الأفلام (300 خيار للسرعة/الشغل المسطح) |
| `GramsPerCm2AtSolid` | من الإعدادات `Printing.InkGramsPerCm2` (بداية ٠٫٠١٢) | وزن الحبر للسم² عند 100% |
| `Underbase` | `AmountMm=0.5`، `ExtraChokeMm=0`، `Style=Mixed`، `Live=true`، `Enabled=true`، `KnockoutDarkInks=true`، `DarkInkLuminanceThreshold=0.18`، `ApplyToAll=true`، `PerChannelChokeMm={}`، `StaticMask=null` | الأرضية: knockout تحت الحبر الغامق، تخويش لكل قناة لو `ApplyToAll=false`، وأرضية Static لو `Live=false` + `StaticMask` |
| `MergeRequests` | فارغ | دمج يدوي (Power Merge): `new ChannelMergeRequest(target, sources...)` |
| `MeshLinesPerCm` | null | شبكة الشبلونة (43 = 110 mesh) — يطلع تحذير لو الـLPI أعلى من قدرتها |
| `Choke` | `UnderBlackMm=0.3`، `SpreadMm=0.07`، `Enabled=true` | التخويش والانتشار |
| `Registration` | `MarkSizeMm=6`، `DistanceMm=8`، `StrokeMm=0.25`، `Style=CrossWithCircle`، `ShowLayerLabel=true` | الريجستري |
| `Halftone` | `Shape=Round`، `Lpi=45`، `AngleDegrees=null` (تلقائي)، `MinDotPercent=0`، `MaxDotPercent=100` | الهافتون الافتراضي |
| `ChannelOverrides` | فارغ | `Dictionary<string, HalftoneOptions>` لكل قناة باسمها |
| `Film` | `Size=A3`، `Scale=1`، `Rotate=Auto`، `MarginMm=10`، `Tile=true`، `TileOverlapMm=5` | الفيلم والتقسيم |
| `Garment` | `Color=White`، `AutoUnderbase=true` | الخام |
| `CloseGapsByReconstruction` | true | يقفل الفتحات اللي عرضها ≤ `CloseGapMm` بس (مش الفراغات الداخلية الكبيرة) |
| `CloseGapMm` | 0.15 | أقصى عرض فتحة تتقفل (مم) |
| `MinStrokeMm` | 0.15 | حد أدنى لسُمك الخط بالقنوات الملوّنة والأسود بـ**opening** — التفاصيل الأرفع بترجع متخنّة، والباقي ما بيتغيّرش. الأبيض مستثنى. القيم في الشاشة: ٠ / ٠٫١ / ٠٫١٥ / ٠٫٢ / ٠٫٣ |
| `FringeDepthPx` | 1 | عمق تمريرة الحافة: البكسل الأبيض المحصور بين حبرين بيرجع للحبر |
| `TrapUnder` / `TrapMm` | true / 0.1 | trapping تحت الحروف: شريط حوالين شكل القناة اللي فوقه حبر لاحق |
| `Despeckle` / `DespeckleMinAreaMm2` | true / 0.5 | شيل الأجزاء المتصلة الأصغر من ٠٫٥ مم² من كل قناة — آخر خطوة بعد التخويش والـtrap |
| `DustMinComponents` / `DustAreaSharePercent` | 300 / 50 | قناة فيها أكتر من كده من الأجزاء وأغلب مساحتها غبار → بتتشال بتحذير `CHANNEL_IS_DUST` |

### تنضيف الإنتاج — الترتيب والقيم
التنضيف كله **خيارات** — مفيش حاجة إجبارية، وكل واحدة بتتقفل من `SeparationOptions`.
الترتيب في المحرك:

1. `InkChannelBuilder` — `CleanCoverage` لكل قناة: قفل فتحات ≤ `CloseGapMm` + `MinStrokeMm` بـopening.
2. `ReassignFringe` — البكسل الأبيض المحصور بين حبرين بيرجع للحبر (حدود الألوان/الأسود ما بتتغيّرش).
3. `ApplyChoke` والـknockout.
4. `OrderChannels` ثم `ApplyTrapUnder`.
5. `Despeckle` **آخر خطوة** (بعد كل اللي بيغيّر الماسك) ثم `DropDustChannels`.

الأرقام المرجعية على STAY FOCUSED (خام أبيض، ٩٠٠×٩٠٠، 300 DPI): الأسود المطبوع ٢١٫٧٥٪ من التصميم،
الدقة ٨٧٫٨٪، والحبر في مكان مش مطلوب ٣٫٥٨٪. اختبار `CleanupRegressionTests` بيقفل الأرقام دي
(دقة ≥ ٨٧٪، حبر زيادة ≤ ٣٪).

### النتيجة — `SeparationResult`
| العضو | النوع | المعنى |
| --- | --- | --- |
| `Channels` | `IReadOnlyList<SeparationChannel>` | القنوات بترتيب البرس |
| `Layout` | `FilmLayout` | هندسة الصفحة/الأجزاء (نفسها لكل الطبقات) |
| `Preflight` | `PreflightReport` | `Items` + `Score` (0..100) |
| `Warnings` | `IReadOnlyList<SeparationWarning>` | `Severity` + `Code` + `Message` |
| `AngleAdjustments` | `IReadOnlyList<AngleAdjustment>` | `Channel`، `Original`، `Applied` |
| `Ink` | `InkEstimate` | `Channels[]`، `TotalInkGrams`، `DesignAreaCm2` |
| `MoireWarnings` | `IEnumerable<MoireWarning>` | أي زاويتين أقل من ٣٠° |
| `DesignWidthPx/HeightPx/Dpi` | int/double | مقاس التصميم |

`SeparationChannel`: `Name`، `InkColor`، `Coverage` (`Mask`)، `Kind` (`Underbase/Black/Color/White/Special`)، `PressOrder`، `AngleDegrees`، `Lpi`، `Shape`، `Style` (`Halftone/Solid/Mixed`)، `Visible`، `InkedPixels`، `Label`.

`FilmLayout`: `PageWidthMm`، `PageHeightMm`، `Dpi`، `DesignWidthMm/HeightMm`، `Tiles` (`FilmTile[]`)، `IsTiled`، واختصارات للجزء الأول (`PrintXmm`…، `Marks`). `FilmTile`: `PrintXmm/Ymm/WidthMm/HeightMm` (مكانه على الصفحة)، `SourceXmm/Ymm/WidthMm/HeightMm` (الجزء من التصميم)، `Marks`.

### الإخراج
| الدالة | المخرجات |
| --- | --- |
| `FilmRenderer.Render(channel, layout, options, FilmRenderOptions?, int tileIndex = 0)` | `PixelBuffer` صفحة الفيلم |
| `FilmRenderer.RenderAll(channel, layout, options, FilmRenderOptions?)` | `IReadOnlyList<PixelBuffer>` جزء لكل صفحة |
| `PngExporter.Encode(PixelBuffer)` / `Save(PixelBuffer, string path)` | PNG |
| `PdfExporter.BuildFilmsPdf(result)` / `BuildSingleChannelPdf(...)` | PDF صفحة لكل قناة×جزء |
| `LayeredPdfWriter.Build(result)` | PDF واحد بطبقات OCG |
| `SvgExporter.Build(channel, layout, options)` | SVG |
| `Dcs2Exporter.Build(result, string jobName)` / `Save(Dcs2Bundle, string dir)` | كومبوزيت EPS + بلاطة لكل قناة |
| `PreviewRenderer.Composite(result, Rgb? garment, double? dpi, bool underbaseOnTop = false)` | معاينة مركّبة على الخام؛ `underbaseOnTop` تعرض الأرضية فوق الألوان (Base Jumping) |

### المساعدات
`ColorMath.ToLab/FromLab/DeltaE2000/DeltaE/NameOf`، `Morphology.Erode/Dilate/ErodeTonal`، `DistanceTransform.DistanceToBackground`، `HalftoneScreen(dpi, lpi, angle, shape)`، `AngleAssigner.ForInk/Spread`، `MoireAnalyzer.Check`، `InkEstimate.Compute`.

## ميزانية الذاكرة والقياس

المحرك بيحجز ذاكرة كل بافر كبير قبل ما يعمله (الصورة، فهرس الألوان، ماسك كل قناة، شبكة تحويل
المسافة). لو مجموع المحجوز عدّى السقف بيرمي `SeparationMemoryBudgetException` برسالة عربي
واضحة — مش `OutOfMemoryException` من النظام، وأسوأ: العملية تتقتل من غير رسالة.

```csharp
var options = new SeparationOptions { MemoryBudgetMb = 512 };   // 0 = المتاح فعليًا على الجهاز

try
{
    var result = new SeparationEngine().Separate(image, options);
    var used = result.Memory;        // PeakBytes (الذروة المتوقعة) و LimitBytes
}
catch (SeparationMemoryBudgetException ex)
{
    // ex.Stage = «أرضية: تحويل المسافة»، ex.LimitBytes، ex.UsedBytes، ex.RequestedBytes
    ShowMessage(ex.Message);
}
```

- السقف: `SeparationOptions.MemoryBudgetMb`، و0 = `GC.GetGCMemoryInfo().TotalAvailableMemoryBytes`.
- كل حجز بيتضرب في `MemoryBudget.HeadroomFactor` (١.٥): الماسكات اللي بتتبدل ومساحة عمل الـGC
  بيفضلوا في الذاكرة العملية بعد ما الحجز بيتفك. القياس على ٤/٨/١٢/١٦/٢١ مليون بكسل طلع
  الذروة الحقيقية = ١.٤٣–١.٥٥ × المحجوز.
- بعد كل مرحلة كبيرة فيه فحص فعلي للذاكرة المُدارة (`MemoryBudget.Check`): لو عدّت السقف بيتعمل
  جمع كامل وقياس تاني، ولو لسه فوق السقف بيترمي نفس الاستثناء برسالة مفهومة.
- أغلى حاجة في الفصل مش القنوات: تحويل المسافة جوّه `Morphology` بيبني شبكة `double` بحجم
  الصورة (٨ بايت/بكسل) + `float` (٤ بايت/بكسل) في كل نداء تقليص/تمديد. ده اللي بيتحجز
  بـ`MorphologyTransientBytesPerPixel` في المحرك.

### حزمة القياس
`tools/Allam.Separation.Bench` بتقيس مقاس واحد في كل تشغيل — عملية لوحدها عشان `PeakWorkingSet64`
يبقى رقم المقاس ده بس مش أقصى حاجة حصلت في مقاس أكبر قبله:

```
dotnet run -c Release --project tools/Allam.Separation.Bench -- --mp 21 --budget-mb 1280
dotnet run -c Release --project tools/Allam.Separation.Bench -- --size 8400x6800 --stage separate
```

بتطبع: المقاس بالبكسل والمليون بكسل، عدد المسارات (من التتبع)، عدد القنوات، الزمن، وأقصى ذاكرة
فعلية (`Process.PeakWorkingSet64`)، وهل السقف اتحترم.

### أرقام القياس (٢٤ ديسمبر ٢٠٢٦ — جهاز ٢ جيجا، معالج واحد، تصميم ٧ ألوان على خام غامق)

| المقاس | قبل: أقصى ذاكرة | بعد: أقصى ذاكرة | الزمن بعد |
| --- | --- | --- | --- |
| ٤ مليون بكسل | ٣٠٩ ميجا | ٢٠٠ ميجا (−٣٥%) | ٣.٣ ث |
| ٨ مليون | ٥٧٧ ميجا | ٤٢٨ ميجا (−٢٦%) | ٦.٠ ث |
| ١٢ مليون | ٨٤٦ ميجا | ٦٠٧ ميجا (−٢٨%) | ٨.٠ ث |
| ١٦ مليون | ١١١٥ ميجا | ٨١٠ ميجا (−٢٧%) | ١٠.٢ ث |
| ٢١ مليون | ١٤٥٠ ميجا | ١٠٤٨ ميجا (−٢٨%) | ١٣.٠ ث |
| ٣٧ / ٥٧ / ٨٣ / ١٠٠ مليون | النظام قتل العملية (OOM) | استثناء واضح عند السقف | ٢٠–٥٠ ث |

التوفير جاي من حاجتين: خريطة لون بايت واحد/بكسل بدل `int[]` تاني بحجم الصورة، والتخويش بقى
بيقلّل جوّه ماسك القناة نفسه بدل ما يعمل ماسك جديد لكل قناة. النتيجة ما اتغيرتش: نفس عدد
القنوات ونفس عدد بكسلات الحبر بالظبط في كل مقاس.

## التتبع التلقائي وإزالة الخلفية (راستر ← فيكتور)

المسار الكامل: صورة (PNG/JPG) ← إزالة الخلفية ← تقليل الألوان ← مسك لكل لون ← تتبع الحدود ←
تبسيط وتنعيم ← `VectorDocument` ← محرك الفصل بياخده على طول (أو تصدير SVG).

```csharp
var image = RasterImporter.Load("design.jpg");

var trace = AutoTracer.Trace(image, new AutoTraceOptions
{
    MaxColors = 6,                 // أقصى عدد ألوان (شبلونات)
    DespeckleMm = 0.1,             // حذف النقط/الخطوط الأصغر من 0.1 مم
    FillHoleMaxMm2 = 2,            // سد الفتحات الأصغر من 2 مم²
    MinShapeAreaMm2 = 0.3,         // حذف الأشكال الأصغر من 0.3 مم²
    SimplifyToleranceMm = 0.1,     // تبسيط المسار (0.1 مم ≈ 1 بكسل عند 300 DPI)
    SmoothIterations = 2,          // تنعيم الحواف
    Background = new BackgroundOptions { Mode = BackgroundMode.Auto },
});

VectorSvgExporter.Save(trace.Document, "design-vector.svg");   // SVG بالملّيمتر
TracePreview.SaveBeforeAfter(image, trace, "trace-before-after.png");

// محرك الفصل بياخد مستند الفيكتور مباشرة — من غير ما ترجّعه راستر بنفسك
var separation = new SeparationEngine().Separate(trace.Document, new SeparationOptions());
```

### الخيارات — `AutoTraceOptions`
| الخاصية | الافتراضي | المعنى |
| --- | --- | --- |
| `MaxColors` | 8 | أقصى عدد ألوان في النتيجة |
| `MinColorShare` | 0.002 | أي لون أقل من النسبة دي بيتحسب حافة وبيتدمج |
| `LineArt` | `Auto` | وضع الخطوط الرفيعة: `Auto` يكتشفه من التصميم، `On` دايمًا، `Off` مقفول |
| `RemoveBackground` | true | يشغّل إزالة الخلفية قبل التتبع |
| `Background` | `Mode=Auto` | إعدادات إزالة الخلفية (تحت) |
| `DespeckleMm` | 0.08 | أي نقطة/خط أصغر من المقاس ده بيتشال |
| `FillHoleMaxMm2` | 2 | سد الفتحات الأصغر من المساحة دي (0 = ما تسدّش) |
| `MinShapeAreaMm2` | 0.3 | أي شكل أصغر من كده بيتشال |
| `MergeGapMm` | 0 | دمج الأشكال اللي بينها فراغ أقل من كده (0 = من غير دمج) |
| `SimplifyToleranceMm` | 0.1 | تبسيط المسار: أكبر = مسارات أقل وأنضف، أصغر = تفاصيل أكتر |
| `SmoothIterations` | 2 | مرات تنعيم الحواف |
| `CornerAngleDeg` | 75 | اللفات الأوسع من الزاوية دي بتتحفظ كأركان حادة (حروف ولوجو ما تدوبش) |

### إزالة الخلفية — `BackgroundOptions`
| الخاصية | الافتراضي | المعنى |
| --- | --- | --- |
| `Mode` | `Auto` | `None` / `Solid` (خلفية سادة) / `Light` (فاتحة بس) / `Auto` (تلقائي) |
| `SampleColor` | null | لون خلفية صريح بدل الاكتشاف التلقائي |
| `ToleranceDeltaE` | 12 | تسامح اللون؛ أكبر = شال أكتر |
| `GradientToleranceDeltaE` | 6 | تسامح التدرّج في الوضع التلقائي (فرق البكسل عن جاره) |
| `EdgeStopDeltaE` | 28 | حد التوقف عند الحواف القوية — بيمنع تسرّب الخلفية للتصميم |
| `BorderSamplePercent` | 6 | نسبة الإطار اللي بتتقري منها الخلفية |
| `AutoSolidShareMinimum` | 0.35 | في الوضع التلقائي: بنقبل خلفية سادة بنصيب أقل قبل ما نجرّب التدرّج (الإزالة السادة أأمن) |
| `MaxAutoRemovedPercent` | 95 | حد أقصى للإزالة في المسار التلقائي — لو عدّاه الإزالة بتتلغي ونرجّع الأصل |
| `FeatherPx` | 0.6 | نعومة الحافة (0 = حافة حادة) |
| `RemoveIslands` / `MinIslandAreaMm2` | true / 0.2 | شيل الجزر الصغيرة اللي بتفضل |

الطريقة: الخلفية بتتقري من إطار الصورة، والتفشي بيمشي من الحدود للداخل — فالأبيض اللي جوّه
التصميم ما بيتشالش. الوضع التلقائي بيجرّب السادة الأول (بنصيب أقل ٠.٣٥) وبعدها بيكمّل على
استمرارية اللون (فرق البكسل عن جاره) وبيقف عند الحواف القوية.

**التصميم ما يضيعش أبدًا:** المسار التلقائي لو شال أكتر من `MaxAutoRemovedPercent` (٩٥%)،
الإزالة بتتلغي والصورة الأصلية بترجع، والنتيجة بتقول `OverRemovalDetected = true` و
`ModeUsed = "skipped"` مع ملاحظة «الخلفية مش سادة — اختار لون الخلفية يدوي».
الإزالة السادة ما بتتقاسش بالحد ده لأنها بتشيل لون واحد متصل بالحدود بس، فتصميم رفيع على
خلفية بيضا (إزالة ٩٧%+) بيفضل سليم.

### كاشف التدرّج (Gradient Detector)
التصميم اللي فيه تدرّج لوني ما ينفعش يتفصل سبوت — بيطلع نطاقات ألوان حادة (banding). المحرك
بيقيس نسبة الجيران اللي بينهم فرق لوني بسيط (تدرّج ناعم) وعدد الألوان، ولو النسبة ≥ ٢٥% والألوان
≥ ٣٢ بيقول للمستخدم صريح: **«التصميم فيه تدرّج لوني — محتاج سيم بروسيس»**.

```csharp
var report = GradientDetector.Analyze(image);   // في أي وقت، من غير فصل
report.HasGradient;      // true = محتاج سيم بروسيس
report.SmoothShare;      // نسبة الجيران بتدرّج ناعم
report.Message;          // الرسالة الجاهزة للمستخدم
```

- `AutoTraceOptions.DetectGradient` (افتراضي true) → النتيجة في `TraceResult.Gradient` وملاحظة في `Notes`.
- `SeparationOptions.DetectGradient` (افتراضي true) → تحذير `GRADIENT_DESIGN` في `SeparationResult.Warnings`.
- التدرّج الناعم بين بكسلين متجاورين فرقه صغير جدًا (أقل من ٠.٢ ΔE)، عشان كده القياس بيعتمد على
  نسبة الأزواج اللي بينها فرق صغير مش على فرق كبير — ده اللي بيفرّق التدرّج عن الحواف الحقيقية.

### وضع الخطوط الرفيعة (Line Art)
التصميمات اللي كلها خطوط رفيعة (رسم خطي، حروف، تاتو) بتضيع لو اتعاملت زي المساحات السادة: حد
المساحة ٠.٣ مم² وفلترة الجزر بيمسحوا الخطوط. الوضع ده بيتكشف تلقائيًا من **توزيع** سُمك الحبر
(نسبة البكسلات اللي سُمكها ≤ ١.٥ بكسل ≥ ٣٠% — المتوسط لوحده ما ينفعش لأن صورة فيها خطوط وبقع
كبيرة بيطلع متوسط سميك)، وبيظبط الإعدادات كلها مرة واحدة:

| الإعداد | في الوضع العادي | في وضع الخطوط الرفيعة |
| --- | --- | --- |
| إزالة الجزر في الخلفية (`RemoveIslands`) | مفتوحة | **بتتلغي تلقائيًا** (الإعدادين مربوطين) |
| `DespeckleMm` | ٠.٠٨ | ٠ (مفيش تنضيف) |
| `MinShapeAreaMm2` | ٠.٣ | ٠.٠١ |
| `FillHoleMaxMm2` | ٢ | ٠ |
| أقصى عدد ألوان | `MaxColors` | أقل من أو يساوي ٣ |

الربط جوه `AutoTracer` نفسه: المستخدم بيظبط `LineArt` بس، والباقي بيتظبط معاه — مينفعش يفتح
وضع الخطوط ويسيب فلترة الجزر شغالة. النتيجة بتقول `LineArtDetected`، `ThinStrokeFraction`،
`MeanStrokeMm`، و`IslandRemovalSuppressed`.

### النماذج
`VectorDocument` (`WidthMm`، `HeightMm`، `Shapes`، `PathCount`، `HoleCount`، `InkAreaMm2`، `Colors`)،
`VectorShape` (`Fill`، `Contours` — الأول حد خارجي والباقي فتحات، `AreaMm2`، `ToPathData()`)،
`VectorSubPath` (`Points` بالمليمتر، `IsHole`، `AreaMm2`، `LengthMm`).

### الخوارزميات — كلها مكتوبة جوه المكتبة
مفيش مكتبة تتبع مضافة (مفيش تغيير في الاعتماديات): تتبع الحدود على خطوط البكسل (crack following
مع تفضيل مستقيم ← يمين ← شمال)، تسمية المكوّنات (8 للملون و4 للخلفية) لاستخراج الفتحات،
تبسيط Douglas-Peucker، تنعيم لاپلاسي بيحفظ الأركان، وتفشي من الحدود مع تدرّج محلي لإزالة الخلفية.

### حدود معروفة
- التتبع بيفصل حسب اللون السادة: الصور الفوتوغرافية بدرجات (gradient) بتطلع منها مساحات مش تونال؛
  التونال والهافتون شغل محرك الفصل مش التتبع.
- الخطوط الرفيعة أقل من `DespeckleMm` بتتشال مع النقط — قلّل القيمة لو التصميم فيه خطوط رفيعة.
- إزالة الخلفية على خلفية معقّدة (صورة فيها تفاصيل ورا التصميم) محتاجة مراجعة يدوية.

## ملاحظات هندسية
- المسافات كلها بالمليمتر؛ التحويل عبر `PixelBuffer.MmToPx/PxToMm` و`FilmLayout.MmToPx`.
- الأرضية بتُبنى بـerode على مسافة إقليدية دقيقة، فالقيمة المقيسة = `AmountMm` بالظبط (اختبار لكل القيم).
- `ExtraChokeMm` افتراضيًا صفر عشان ما يغيّرش القيمة المقيسة.
- زوايا الدليل (أسود 45، أزرق 75، وردي 15، أصفر 0، كريمي 30) هي نقطة البداية، ثم `SpreadAngles` يبعّدها 30° ويطلع التغييرات في `AngleAdjustments`.
- كل الطبقات تُرسم على نفس `FilmLayout`، فعلامات الريجستري متطابقة بكسل ببكسل.
- مفيش `float` في حسابات المال؛ المسافات `double` والحبر بالجرام.
- قواعد مأخوذة من دروس الصنايعية (knockout الأرضية تحت الغامق، حارس الشبكة، أقل نسبة نقطة) موثّقة في `docs/research-videos.md`.

## فرق مهم: السبوت مقابل السيم بروسيس

| | **سبوت (اللي بنعمله)** | **سيم بروسيس** |
| --- | --- | --- |
| القنوات | لون لكل حبر، مساحات سولد | CMYK + ألوان إضافية، كله تونال بهافتون |
| ترتيب البرس | **أرضية ← ألوان (أغمق ← أفتح) ← أسود آخر لون** | أرضية ← **أسود مولّد كقاعدة** ← CMY فوقه ← أسود نهائي في الآخر |
| الأسود | حبر أسود عادي في مكانه من الترتيب | قناتين: أسود قاعدة تحت الألوان + أسود تفاصيل فوقها |
| المصدر | فيكتور (PDF/SVG) | راستر (JPG/PNG/TIF) |

**ترتيب البرس الافتراضي هو ترتيب ورشة محمد الفعلي:** أرضية (أصغر ٠.٢ مم عشان التسجيل) ← الألوان من الأغمق للأفتح ← **الأسود آخر لون بيطبع**. محمد قاله بنفسه (٢٤ ديسمبر): «إحنا بنعمل أرضية للتصميم وبتكون أقل ٠.٢ عشان التسجيل في الألوان، وفي الغالب الأسود بيبقى آخر لون بيطبع.»

الترتيب التاني — الأسود بعد الأرضية على طول قبل الألوان (WOW، ترتيب دليل البرنامج) — موجود كخيار `BlackEarly = true`، مطفّي افتراضيًا، وجاي من دليل البرنامج **للمقارنة بس** مش للشغل. أي حساب أو تحذير بيتبني على الترتيب الفعلي ما لم يُطلب غير كده.

## نطاق
**السيم بروسيس: مؤجل** — محمد بيشتغل سبوت على كاروسيل يدوي ٨ ألوان، والسيم بروسيس مش في خطته دلوقتي؛ الجدول فوق للمقارنة بس.
