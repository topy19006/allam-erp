namespace AllamErp.Wpf.ViewModels;

/// <summary>
/// توزيع أقسام الرئيسية على **الأماكن الثابتة** في الشاشة حسب ترتيب المستخدم.
/// <para>
/// شكل الصفحة اللي محمد وافق عليه ثابت: صف أول فيه الكارت الغامق + كروت الأرقام + «محتاج انتباهك»،
/// صف تاني فيه حركة الإنتاج + أحدث الفواتير، صف تالت فيه أكبر المتأخرات، وتحتهم الخزنة والهدف
/// والتشغيل والمواد. عشان كده الترتيب **بيبدّل الأقسام بين الأماكن دي** بدل ما يغيّر شكل الصفحة:
/// كل مكان محتفظ بعرضه وارتفاعه، اللي بيتغيّر مين قاعد فيه.
/// </para>
/// المنطق هنا خالص من غير WPF عشان يتحاكم من غير شاشة.
/// </summary>
public static class DashboardCardSlots
{
    /// <summary>الأماكن في الشاشة بترتيبها الطبيعي — نفس مفاتيح <c>HomeInsightsService.CardCatalog</c>.</summary>
    public static readonly IReadOnlyList<string> Slots = new[]
    {
        "kpis",        // صف ١: جنب الكارت الغامق
        "decisions",   // صف ١: «محتاج انتباهك»
        "production",  // صف ٢: حركة الإنتاج
        "orders",      // صف ٢: أحدث الفواتير
        "overdue",     // صف ٣: أكبر المتأخرات
        "treasury",    // تحت: الخزنة
        "goal",        // تحت: هدف الشهر
        "operations",  // تحت: التشغيل
        "materials"    // تحت: المواد
    };

    /// <summary>
    /// بيرتّب الأقسام على الأماكن: أول مكان ياخد أول قسم في ترتيب المستخدم، وهكذا.
    /// أي قسم مش في الترتيب المحفوظ بيفضل في مكانه الطبيعي في الآخر، وأي مفتاح مش معروف بيتجاهل.
    /// </summary>
    public static IReadOnlyList<string> Assign(IReadOnlyList<string> slots, IReadOnlyList<string> orderedKeys)
    {
        var result = new List<string>(slots.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var key in orderedKeys)
            if (slots.Contains(key, StringComparer.Ordinal) && seen.Add(key)) result.Add(key);

        foreach (var slot in slots)
            if (seen.Add(slot)) result.Add(slot);

        return result;
    }

    /// <summary>مكان القسم في قائمة الترتيب — بيرجع <c>-1</c> لو المفتاح مش في الترتيب.</summary>
    public static int IndexOf(IReadOnlyList<string> orderedKeys, string cardKey)
    {
        for (var index = 0; index < orderedKeys.Count; index++)
            if (string.Equals(orderedKeys[index], cardKey, StringComparison.Ordinal)) return index;

        return -1;
    }

    /// <summary>القسم اللي قاعد في المكان رقم <paramref name="slotIndex"/> حسب الترتيب.</summary>
    public static string CardInSlot(IReadOnlyList<string> orderedKeys, int slotIndex)
    {
        var assignments = Assign(Slots, orderedKeys);
        return slotIndex >= 0 && slotIndex < assignments.Count ? assignments[slotIndex] : string.Empty;
    }

    /// <summary>
    /// المكان اللي المفروض يتحرك له القسم اللي إنت سحبته لما تسيبه على قسم تاني:
    /// نفس رقم القسم اللي تحته في قائمة الترتيب، لأن <c>MoveCardToAsync</c> بينقل العنصر ويحطه في الرقم ده.
    /// </summary>
    public static int TargetIndexFor(IReadOnlyList<string> orderedKeys, string targetKey) =>
        IndexOf(orderedKeys, targetKey);
}
