namespace Allam.Separation.Separation;

/// <summary>
/// نتيجة التحبير تحت الحروف: المطلوب بالمليمتر، الفعلي اللي المحرك قدر يطبّقه، وهل الطلب
/// كان أقل من بكسل واحد على دقة الطباعة. الشاشة وورقة المحضر بتتكلم بالفعلي مش بالمطلوب.
/// </summary>
public readonly record struct TrapOutcome(bool Requested, double RequestedMm, double AppliedMm, bool BelowOnePixel)
{
    public static TrapOutcome None => new(false, 0, 0, false);
}
