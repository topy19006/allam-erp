namespace AllamErp.Application.Abstractions;

/// <summary>
/// آخر خطوات المستخدم في البرنامج (بند ١٧٣): بتتحفظ في حلقة صغيرة،
/// وملف «في مشكلة» بياخد آخر ٢٠ خطوة عشان الدعم يعرف إيه اللي حصل قبل المشكلة.
/// </summary>
public interface IActivityTrail
{
    void Record(string step);

    IReadOnlyList<string> Recent(int count = 20);

    void Clear();
}
