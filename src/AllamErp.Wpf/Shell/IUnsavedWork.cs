using System.Collections;
using System.Reflection;

namespace AllamErp.Wpf.Shell;

/// <summary>
/// شاشة إدخال فيها تعديلات لسه ماتحفظتش. الشل بيسأل قبل ما يخرج منها بـEsc.
///
/// من غيرها: المستخدم يكتب نص ساعة في قيد أو أمر، يدوس Esc (اللي مربوط بـ«رجوع» على
/// مستوى النافذة) ويخرج، والشغل يضيع من غير ما حد يقوله.
/// </summary>
public interface IUnsavedWork
{
    /// <summary>
    /// «فيه تعديلات؟» — بتتحسب بمقارنة الحالة الحالية ببصمة وقت التحميل، مش بعلم بيتحط
    /// على أول تغيير. الرجوع لقيمة الأصل = الشاشة نضيفة، فالسؤال مايتكررش على الفاضي
    /// (ولو اتكرر على الفاضي، المستخدم هيدوس «تجاهل» من غير ما يقرا).
    /// </summary>
    bool HasUnsavedChanges { get; }

    /// <summary>
    /// اسم أمر الحفظ بتاع الشاشة (`SaveCommand` · `CreateCommand` · `SaveOrderCommand`…).
    /// الشل بينفّذه لما المستخدم يختار «احفظ» — الأسماء مختلفة بين الشاشات، والقايمة
    /// الثابتة في الشل هتفشل في نصها بصمت.
    /// </summary>
    string SaveCommandName { get; }

    /// <summary>
    /// بيسجّل الحالة الحالية كأصل. بينده الشل بعد ما تحميل الشاشة يخلص
    /// (ScreenLoadGate) — مش كل شاشة بتناديها بنفسها، عشان محدش ينسى.
    /// </summary>
    void MarkClean();
}

/// <summary>
/// واجهة قديمة للتوافق: المنطق الفعلي اتنقل لـ<c>AllamErp.Shared.UnsavedWork</c> عشان يتست
/// على أي منصة. النداءات الموجودة بتفضل شغالة زي ما هي.
/// </summary>
public static class UnsavedWork
{
    public static string Signature(object source) => AllamErp.Shared.UnsavedWork.Signature(source);
}
