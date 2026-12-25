namespace Allam.Separation.Separation;

/// <summary>
/// التقييم الذاتي وإعادة المحاولة. المحرك بيقيس نتيجته بنفسه بعد كل فصل، ولو الدرجة أقل من
/// الهدف بيعيد المحاولة بإعدادات أقوى ويختار أحسن محاولة — بدل ما المستخدم ياخد فيلم وحش
/// ويكتشفه على الشبلونة.
/// </summary>
public sealed class QualityOptions
{
    /// <summary>التقييم شغال: الدرجة بتتحسب وبتظهر مع التحذيرات.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// إعادة المحاولة التلقائية لو الدرجة أقل من <see cref="TargetScore"/>. **مطفية افتراضيًا**:
    /// إعادة المحاولة بتضاعف زمن الفصل ×٢–٣، والورشة بتستنى. الدرجة والتحذيرات بتشتغل دايمًا
    /// وتكلفتها صفر تقريبًا، والمستخدم بيفتح «جودة أعلى» من الشاشة لو عايز.
    /// </summary>
    public bool AutoRetry { get; set; }

    /// <summary>
    /// تنديف القنوات الفاضية: أي شبلونة مساحتها أقل من <see cref="MinChannelSharePercent"/>
    /// بتندمج في أقرب قناة ليها بدل ما تطلع شبلونة فاضية على البرس. شغالة افتراضيًا.
    /// </summary>
    public bool PruneThinChannels { get; set; } = true;

    /// <summary>أقل نصيب من التصميم يخلّي القناة تستاهل شبلونة لوحدها (٪).</summary>
    public double MinChannelSharePercent { get; set; } = 0.5;

    /// <summary>
    /// تنديف الألوان المتقاربة: أي قناتين فرقهم أقل من <see cref="MergeDeltaE"/> بيتحسبوا شبلونة
    /// واحدة — لونين مش بيتفرقوا بالعين على القماش، فشبلونتين ليهم فلوس ووقت على البرس زيادة.
    /// </summary>
    public bool MergeNearDuplicates { get; set; } = true;

    /// <summary>أقصى فرق لون بين قناتين يخلّيهم شبلونة واحدة (ΔE2000). ٥ هو الافتراضي.</summary>
    public double MergeDeltaE { get; set; } = 5;

    /// <summary>لو الدمج هيكبّر القناة الباقية أكتر من النسبة دي (٪) بنحذّر وماندمجش.</summary>
    public double MaxMergeGrowthPercent { get; set; } = 30;

    /// <summary>الدرجة اللي تحتها المحرك يعيد المحاولة (٠–١٠٠). ٨٥ هي الافتراضي.</summary>
    public double TargetScore { get; set; } = 85;

    /// <summary>أقصى عدد محاولات (١–٣). ٣ سقف السرعة — مش أكتر.</summary>
    public int MaxAttempts { get; set; } = 3;

    /// <summary>
    /// مقاس الطباعة الفعلي على القميص بالمليمتر. منه بتتحسب الدقة الحقيقية للتصميم،
    /// مش من الـDPI المكتوب في الملف (ملف ٧٣٦ بكسل مكتوب عليه ٣٠٠ DPI بيطبع على ٢٨ سم
    /// بدقة ٦٧ DPI). ٢٨٠ مم (٢٨ سم) هو مقاس الصدر المعتاد في الورشة.
    /// </summary>
    public double PrintWidthMm { get; set; } = 280;

    /// <summary>
    /// عرض الطباعة هو مصدر الحقيقة للمقاس: المحرك بيطبّع دقة البفر على <see cref="PrintWidthMm"/>
    /// (الدقة = عرض البكسلات ÷ عرض الطباعة بالبوصة) قبل أي عملية بالمليمتر — التنضيف، التخويش،
    /// الأرضية، التحبير، ومقاس الفيلم. من غير كده الحساب بيمشي على DPI الملف (٣٠٠ افتراضي)،
    /// وملف ٧٣٦ بكسل بيطلع على ٢٨ سم بدقة ٦٧: كل مليمتر في الشاشة يبقى ٤٫٥ ضعف حجمه الحقيقي.
    /// </summary>
    public bool PrintWidthIsTruth { get; set; }

    /// <summary>فوق الحجم ده (بكسل) مفيش إعادة محاولة — الفصل بيبقى طويل والوقت أهم من الدرجة.</summary>
    public long MaxRetryPixels { get; set; } = 12_000_000;

    /// <summary>أقل دقة مقبولة للطباعة — تحتها بنحذر إن الأفلام هتطلع خشنة.</summary>
    public double MinPrintDpi { get; set; } = 150;
}
