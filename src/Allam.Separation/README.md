# Allam.Separation — محرك فصل تصميمات السلك سكرين

مكتبة C#/.NET 8 مستقلة (بدون واجهة ولا قاعدة بيانات). تأخذ تصميمًا وتُخرج قنوات جاهزة للشبلونات مع الأرضية والريجستري والأفلام وتقدير الحبر.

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
| `GramsPerCm2AtSolid` | 0.012 | وزن الحبر للسم² عند 100% (من مدخلات التكلفة) |
| `Underbase` | `AmountMm=0.2`، `ExtraChokeMm=0`، `Style=Mixed`، `Live=true`، `Enabled=true`، `KnockoutDarkInks=true`، `DarkInkLuminanceThreshold=0.18`، `ApplyToAll=true`، `PerChannelChokeMm={}`، `StaticMask=null` | الأرضية: knockout تحت الحبر الغامق، تخويش لكل قناة لو `ApplyToAll=false`، وأرضية Static لو `Live=false` + `StaticMask` |
| `MergeRequests` | فارغ | دمج يدوي (Power Merge): `new ChannelMergeRequest(target, sources...)` |
| `MeshLinesPerCm` | null | شبكة الشبلونة (43 = 110 mesh) — يطلع تحذير لو الـLPI أعلى من قدرتها |
| `Choke` | `UnderBlackMm=0.3`، `SpreadMm=0.07`، `Enabled=true` | التخويش والانتشار |
| `Registration` | `MarkSizeMm=6`، `DistanceMm=8`، `StrokeMm=0.25`، `Style=CrossWithCircle`، `ShowLayerLabel=true` | الريجستري |
| `Halftone` | `Shape=Round`، `Lpi=45`، `AngleDegrees=null` (تلقائي)، `MinDotPercent=0`، `MaxDotPercent=100` | الهافتون الافتراضي |
| `ChannelOverrides` | فارغ | `Dictionary<string, HalftoneOptions>` لكل قناة باسمها |
| `Film` | `Size=A3`، `Scale=1`، `Rotate=Auto`، `MarginMm=10`، `Tile=true`، `TileOverlapMm=5` | الفيلم والتقسيم |
| `Garment` | `Color=White`، `AutoUnderbase=true` | الخام |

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
