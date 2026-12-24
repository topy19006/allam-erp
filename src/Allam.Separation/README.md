# Allam.Separation — محرك فصل تصميمات السلك سكرين

مكتبة C#/.NET 8 لوحدها (من غير واجهة). بتاخد تصميم وتطلع قنوات جاهزة للشبلونات، أرضية وريجستري وأفلام.

## الاستخدام

```csharp
var image = RasterImporter.Load("design.png");           // PNG / JPG (TIFF لو الكودك متاح)
var options = new SeparationOptions
{
    TargetChannelCount = 7,                              // أقل شبلونات بأقل فرق لوني
    Dpi = 300,
};
options.Garment.Color = Rgb.FromHex("#101018");          // لون الخام من أمر الشغل
options.Underbase.AmountMm = 1.0;                        // الأرضية أصغر بـ ١ مم — رقم حر ٠..٢
options.Choke.UnderBlackMm = 0.3;                        // تخويش تحت الأسود

var result = new SeparationEngine().Separate(image, options);

foreach (var channel in result.Channels)                 // مرتّبة بترتيب البرس
{
    var film = FilmRenderer.Render(channel, result.Layout, result.Options);
    PngExporter.Save(film, $"film-{channel.PressOrder:00}.png");
}

var pdf = PdfExporter.BuildFilmsPdf(result);             // صفحة لكل قناة
var svg = SvgExporter.Build(result.Channels[0], result.Layout, result.Options);
var ink = result.Ink.TotalInkGrams;                      // تقدير الحبر للقطعة
```

## اللي جواه

| الخطوة | الملف | بيعمل إيه |
| --- | --- | --- |
| استيراد | `Import/RasterImporter`, `SvgImporter`, `PdfImporter` | PNG/JPG عبر SkiaSharp، SVG عبر Svg.Skia، PDF عبر PdfPig |
| كشف الألوان | `Analysis/ColorDetector` | هستوجرام على الألوان المسطحة (السبوت) |
| تقليل | `Analysis/MedianCut` + `KMeans` + `ChannelMerger` | median cut ثم k-means في Lab، ودمج بالأقرب ΔE |
| الأرضية | `Masks/Morphology` + `SeparationEngine.BuildUnderbase` | erode بالمسافة الإقليدية الدقيقة — الأرضية أصغر بالمقدار المكتوب بالظبط |
| التخويش | `ApplyChoke` | كل قناة بتتسحب تحت الأسود بالمقدار |
| الأسود المولّد | `GenerateBlackTone` | Skeletal / Detailed / Sharper |
| الهافتون | `Halftone/HalftoneScreen` | supercell بزوايا دقيقة على شبكة البكسل، ٥ أشكال نقطة |
| المواريه | `Halftone/MoireAnalyzer` | تحذير لأي زاويتين فرقهم أقل من ٣٠° |
| الريجستري | `Layout/FilmLayout` + `Output/FilmRenderer` | علامات فوق وتحت على خط منتصف التصميم، نفس المكان في كل طبقة |
| الترتيب | `OrderChannels` | أرضية ← أسود ← أغمق ← أفتح |
| الإخراج | `Output/*` | PNG لكل قناة، PDF صفحة/قناة، SVG، معاينة مركّبة |
| التكلفة | `Cost/InkEstimator` | مساحة وحبر كل قناة للقطعة |

## ملاحظات هندسية

- الأرقام المالية والمسافات بتتحسب بالـ`double` للهندسة، والحبر بالجرام؛ مفيش `float` في حسابات التكلفة.
- `Underbase.ExtraChokeMm` افتراضيًا صفر، عشان القيمة المقاسة تبقى مساوية لـ`AmountMm` بالظبط.
- زوايا الدليل (أسود ٤٥، أزرق ٧٥، وردي ١٥، أصفر ٠، كريمي ٣٠) بتتطبق زي ما هي، وتحذير المواريه هو اللي بيبلّغ عن أي فرق أقل من ٣٠°.
- كل طبقة بتترسم على نفس `FilmLayout`، فعلامات الريجستري بتطلع متطابقة بكسل ببكسل — فيه اختبار بيتأكد من ده.
