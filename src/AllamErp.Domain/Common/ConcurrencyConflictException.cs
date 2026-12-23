namespace AllamErp.Domain.Common;

/// <summary>
/// تعارض تعديل (بند ٦٠): حد تاني عدّل نفس السجل بعد ما الشاشة حمّلته.
/// بترجع للواجهة كرسالة عربية واضحة مع اختيار إعادة التحميل، مش كاستثناء خام.
/// </summary>
public sealed class ConcurrencyConflictException : Exception
{
    public ConcurrencyConflictException(string message, string? entity = null, Exception? inner = null)
        : base(message, inner)
    {
        Entity = entity;
    }

    public string? Entity { get; }

    public static ConcurrencyConflictException For(string? entity) => new(
        "حد عدّل السجل ده قبلك. اضغط «حمّل النسخة الجديدة» تشوف آخر نسخة وتحفظ تعديلك تاني.",
        entity);
}
