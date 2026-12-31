using Allam.Separation.Core;
using Allam.Separation.Halftone;

namespace Allam.Separation.Separation;

public enum SeparationProcess { SpotColor, CmykHalftone, MonotoneHalftone, VectorFlatArt }

public enum FilmSize { A4, A3, A3Plus, Custom }

public sealed class SeparationOptions
{
    public SeparationProcess Process { get; set; } = SeparationProcess.SpotColor;

    /// <summary>عدد الألوان المطلوب. صفر = المحرك يختار.</summary>
    public int MaxColors { get; set; } = 8;

    /// <summary>أقل مساحة مقبولة للون كنسبة من التصميم (٠٫٠٠٥ = ٠٫٥٪).</summary>
    public double MinColorShare { get; set; } = 0.005;

    /// <summary>لون القميص — بيحدد الأرضية والأسود المقترح.</summary>
    public Rgb GarmentColor { get; set; } = Rgb.White;

    /// <summary>الأبيض في التصميم = القماش، مش حبر.</summary>
    public bool GarmentKnown { get; set; } = true;

    public double Dpi { get; set; } = 600;
    public double PrintWidthMm { get; set; } = 280;

    public HalftoneOptions Halftone { get; } = new();
    public UnderbaseOptions Underbase { get; } = new();
    public SpotOptions Spot { get; } = new();
    public CmykOptions Cmyk { get; } = new();
    public TrapOptions Trap { get; } = new();
    /// <summary>طبقات PSD جاهزة (لو التصميم مفتوح كطبقات) — كل طبقة تبقى حبر باسمها.</summary>
    public IReadOnlyList<Import.PsdReader.PsdLayer>? Layers { get; set; }

    /// <summary>يحتفظ بقناع «قبل التنضيف» لكل قناة عشان معاينة قبل/بعد في الشاشة.</summary>
    public bool KeepBeforePreview { get; set; }

    /// <summary>يحسب تقييم جودة كل قناة (مساحة مقابل التصميم، تشتّت، غبار) بعد الفصل.</summary>
    public bool ComputeChannelQuality { get; set; }

    public CleanupOptions Cleanup { get; } = new();
    public FilmOptions Film { get; } = new();
    public RegistrationOptions Registration { get; } = new();

    public sealed class HalftoneOptions
    {
        public int Lpi { get; set; } = 45;
        public double SpotAngle { get; set; } = 45;
        public double[] CmykAngles { get; set; } = { 15, 30, 0, 75 };

        /// <summary>حدود الـLPI في الورشة: أقل من ٢٥ النقط بتبان، وأكتر من ٦٥ الشبلونة بتتسدّ.</summary>
        public const int MinLpi = HalftoneScreen.MinLpi;
        public const int MaxLpi = HalftoneScreen.MaxLpi;

        public int EffectiveLpi => Math.Clamp(Lpi, MinLpi, MaxLpi);

        /// <summary>خلط حبرين لكل بكسل — اللون اللي حبر واحد مايوصلهوش بيتعمل من اتنين.</summary>
        public bool TwoInkMixing { get; set; } = true;

        /// <summary>شكل النقطة: round أو oval.</summary>
        public string DotShape { get; set; } = "round";

        /// <summary>نسبة استطالة النقطة البيضاوية (١٫٠ = دايرة).</summary>
        public double OvalRatio { get; set; } = 1.35;

        /// <summary>مجموعة الزوايا: زوج ٢٢٫٥/٦٧٫٥، زوج ٤٥/٧٥، أو تلقائي.</summary>
        public string AnglePreset { get; set; } = "pair22";

        /// <summary>زاوية الحبر رقم index — الزوجين المطلوبين في المرجع، والتبديل بينهم.</summary>
        public double AngleFor(int index)
        {
            var i = Math.Max(0, index);
            return AnglePreset switch
            {
                "pair45" => i % 2 == 0 ? 45 : 75,
                "auto" => (22.5 + i * 22.5) % 90,
                _ => i % 2 == 0 ? 22.5 : 67.5,
            };
        }
        /// <summary>
        /// تعويض dot gain المكبس (٠–٦٠٪). صفر = الفيلم بيطلع بقناع التغطية بالحرف.
        /// أي رقم أكبر بينقّص حبر الفيلم بنفس المقدار عشان المطبوع يقع على درجة التصميم.
        /// </summary>
        public double DotGainPercent { get; set; }
        public byte MinDotPercent { get; set; } = 3;
        public byte MaxDotPercent { get; set; } = 98;
    }

    public sealed class UnderbaseOptions
    {
        public bool Enabled { get; set; }
        /// <summary>الشوك بالمليمتر (عرض الورشة).</summary>
        public double ChokeMm { get; set; } = 0.3;
        /// <summary>الشوك بالبكسل — البرنامج المرجعي بيشتغل بيه (افتراضي ٢ px).</summary>
        public int ChokePx { get; set; } = 2;
        /// <summary>أرضية صلبة تغطي كل التصميم بدل ما تتبع التغطية.</summary>
        public bool Solid { get; set; }

        /// <summary>أرضية بيضا أوتوماتيك من شفافية التصميم (PNG بخلفية شفافة).</summary>
        public bool AutoFromTransparency { get; set; }

        /// <summary>
        /// أرضية بيضا للتصميمات اللي مالهاش شفافية (JPEG بخلفية ورق): السيلويت بيتاخد من
        /// تغطية الحبر. مفتوح افتراضيًا — تصميم معتم على قماش غامق من غير أرضية = طبعة تالفة.
        /// </summary>
        public bool AutoFromOpaque { get; set; } = true;

        /// <summary>الشوك بتاع الأرضية الأوتوماتيك — ١ مم للداخل عشان ما تبانش من بره الحبر.</summary>
        public double AutoShrinkMm { get; set; } = 1.0;

        /// <summary>مش بنحط أرضية على قماش فاتح — الأبيض مش بيبان عليه.</summary>
        public bool SkipOnLightGarment { get; set; } = true;

        /// <summary>حد الإضاءة اللي فوقه القماش يعتبر فاتح (٠–٢٥٥).</summary>
        public int LightGarmentLuminance { get; set; } = 170;

        /// <summary>
        /// حد أدنى لمساحة الأرضية كنسبة من السيلويت (٠–٧٠٪). صفر = الشوك ١ مم زي ما هو،
        /// وأي رقم أكبر بيقلل الشوك لحد ما المساحة تفضل فوق الحد (للرسومات الخطية الرفيعة).
        /// </summary>
        public int MinAreaPercent { get; set; }
        public double Angle { get; set; } = 22.5;
    }

    /// <summary>صفر شظايا: حذف الجزر الصغيرة وتنضيف الحواف.</summary>
    public sealed class CleanupOptions
    {
        public bool Enabled { get; set; } = true;

        /// <summary>أقل مساحة جزيرة تفضل في الشبلونة (٥٠ بكسل زي المرجع).</summary>
        public int MinIslandPixels { get; set; } = 50;

        /// <summary>تنضيف البكسلات المعزولة اللي مالهاش جار على المحاور.</summary>
        public bool EdgeCleanup { get; set; } = true;

        /// <summary>
        /// سد الفتحات الصغيرة: أقصى قطر فتحة (بالمليمتر) تتسد. صفر = مقفول (الافتراضي).
        /// الفتحة اللي قطرها المكافئ أكبر من كده بتتساب — عشان بطن الحروف ما يتقفلش.
        /// </summary>
        public double FillSmallHolesMm { get; set; }

        /// <summary>
        /// حد أدنى لعرض الخط في الشبلونة بالمليمتر. صفر = مقفول (السلوك زي ما هو).
        /// الخط الأرفع من كده بيتخن لحد ما يوصل له، والتخين ما بيلمسش الأجزاء التخينة.
        /// </summary>
        public double MinStrokeMm { get; set; }
    }

    /// <summary>خيارات طبقات السبوت (Gray / Black Layer) زي رافعة البرنامج.</summary>
    public sealed class SpotOptions
    {
        /// <summary>
        /// دمج الأحبار المتقاربة: أي حبرين فرقهم ΔE2000 أقل من الرقم ده بيتدمجوا في حبر واحد.
        /// ٣ = الفرق اللي العين بالكاد تشوفه — الافتراضي في البرامج الاحترافية.
        /// </summary>
        public double MergeDeltaE { get; set; } = 3.0;

        public bool IncludeGray { get; set; }
        public bool BlackLayer { get; set; }
        /// <summary>من ٠ لـ٢٥٥ — البكسلات الأغمق من كده بتتحوّل لطبقة أسود.</summary>
        public int BlackThreshold { get; set; } = 64;
        /// <summary>قوة الأسود بالنسبة المئوية — المحرك بياخدها /١٠٠.</summary>
        public double BlackStrengthPercent { get; set; } = 100;
    }

    /// <summary>
    /// الترابينج: توسيع كل حبر جوه حدود اللي جنبه على الحواف المشتركة بس،
    /// بمقاس ٠٫١–٠٫٥ مم — عشان مايسيبش خط أبيض بين لونين.
    /// </summary>
    public sealed class TrapOptions
    {
        public bool Enabled { get; set; }
        public double Mm { get; set; } = 0.2;

        /// <summary>
        /// تراب اتجاهي: الحبر الأفتح بس هو اللي بيمتد تحت الحبر الأغمق (اللي بيتطبع بعده)،
        /// مش الاتنين في بعض. الحبرين اللي إضاءتهم قريبة بيفضلوا متماثلين.
        /// الأرضية البيضا دايمًا بتمتد تحت الكل.
        /// </summary>
        public bool UnderDarkOnly { get; set; }

        /// <summary>أقل فرق إضاءة (٠–١) بين حبرين قبل ما واحد يتعامل كـ«تحت» والتاني «فوق».</summary>
        public double UnderDarkLuminanceGap { get; set; } = 0.25;
    }

    /// <summary>خصائص CMYK: CMY Only وMax Ink.</summary>
    public sealed class CmykOptions
    {
        public bool CmyOnly { get; set; }
        /// <summary>أقصى مجموع حبر بالنسبة المئوية (افتراضي ٢٤٠ زي البرنامج).</summary>
        public double MaxTotalInkPercent { get; set; } = 240;
    }

    public sealed class FilmOptions
    {
        public FilmSize Size { get; set; } = FilmSize.A3;
        public double CustomWidthMm { get; set; } = 329;
        public double CustomHeightMm { get; set; } = 483;
        /// <summary>هامش الفيلم على كل ناحية — ١٢٫٧ مم زي البرنامج المرجعي.</summary>
        public double MarginMm { get; set; } = 12.7;
        /// <summary>الفيلم معكوس للتعريض (الحبر لتحت).</summary>
        public bool MirrorForExposure { get; set; } = true;

        /// <summary>خط التسمية على الفيلم. لازم يحتوي حروف عربية — التطبيق بيشحن Noto Naskh Arabic.</summary>
        public string? LabelFontPath { get; set; }

        /// <summary>خط لاتيني لكود الحبر (الحروف A–F و#) — الخط العربي مفيهوش الحروف دي.</summary>
        public string? LabelLatinFontPath { get; set; }
    }

    public sealed class RegistrationOptions
    {
        public bool Enabled { get; set; } = true;
        public double MarkSizeMm { get; set; } = 6.35;
        public double EdgeOffsetMm { get; set; } = 6.35;
        public double StrokeMm { get; set; } = 0.25;
        public bool ShowLayerName { get; set; } = true;
        /// <summary>علامة التسجيل من مكتبتنا: marker-1..marker-6.</summary>
        public string MarkerId { get; set; } = "marker-1";
    }
}
