using Allam.Separation.Analysis;

namespace Allam.Separation.Separation;

/// <summary>Ink-count settings live in their own file so the main options file stays readable
/// and two people can change different settings without colliding.</summary>
public sealed partial class SeparationOptions
{
    /// <summary>How the design is turned into inks: how many, how hard to merge, and whether a
    /// shade prints as a tone of one ink or as its own flat screen.</summary>
    public InkPlanOptions Ink { get; set; } = new();

    /// <summary>
    /// مفتاح لكل قناة: اسم الحبر ← هل يطلع توني (تدرّج/تنزيل لون) ولا قناع صلب.
    /// الافتراضي صلب (<see cref="InkPlanOptions.Tonal"/> مقفول)؛ اللي محتاج تنزيل لون
    /// لحبر معيّن بيفتحه هنا بالاسم اللي بيظهر في الشاشة ("Red"، "Black"…).
    /// </summary>
    public Dictionary<string, bool> ChannelTonalOverrides { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// خلفية التصميم بتتشال قبل العدّ (لون واحد بيغطي ٨٠٪ من المحيط وأكتر من ٤٠٪ من الصورة).
    /// الخلفية = القميص مش شبلونة؛ من غير كده بتطلع فيلم أسود أو أبيض بيغطي نص التصميم.
    /// </summary>
    public bool RemoveBackground { get; set; } = true;
}
