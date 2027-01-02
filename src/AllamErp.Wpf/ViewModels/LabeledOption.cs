namespace AllamErp.Wpf.ViewModels;

/// <summary>
/// خيار في كومبو: المفتاح اللي بيتخزن في البيانات، والنص العربي اللي المستخدم بيشوفه.
///
/// ليه مش نص لوحده: البحث بالكتابة في الكومبو بيدوّر في نص العنصر — <c>TextSearch.TextPath</c>
/// أو <c>DisplayMemberPath</c>، وإلا بيرجع لـ<c>ToString()</c>. العنصر لما يكون المفتاح الداخلي
/// («cash») البحث بيبقى بيدوّر في كلمة **مش على الشاشة**: المستخدم يكتب «نقدي» اللي شايفها
/// فمافيش حاجة بتحصل، ويكتب «cash» فيلاقيها. ده فشل صامت، وأسوأ من إن البحث مايبقاش موجود.
/// </summary>
public sealed record LabeledOption(string Key, string Label)
{
    /// <summary>احتياط لأي مسار لسه بيقرا العنصر كنص: النص العربي هو اللي يطلع.</summary>
    public override string ToString() => Label;
}
