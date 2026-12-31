namespace AllamErp.Wpf.ViewModels;

/// <summary>
/// توزيع أقسام الرئيسية على **الأماكن الثابتة** في الشاشة حسب ترتيب المستخدم.
/// <para>
/// شكل الصفحة اللي محمد وافق عليه ثابت: صف أول فيه الكارت الغامق + كروت KPI + «محتاج انتباهك»،
/// صف تاني فيه حركة الإنتاج + أحدث الفواتير، صف تالت فيه مراحل الإنتاج + أكبر المتأخرات،
/// وتحتهم الخزنة والهدف والتشغيل والمواد. عشان كده الترتيب **بيبدّل الأقسام بين الأماكن دي**
/// بدل ما يغيّر شكل الصفحة: كل مكان محتفظ بعرضه وارتفاعه، اللي بيتغيّر مين قاعد فيه.
/// </para>
/// المنطق هنا خالص من غير WPF عشان يتحاكم من غير شاشة.
/// </summary>
public static class DashboardCardSlots
{
    /// <summary>الأماكن في الشاشة بترتيبها الطبيعي — نفس ترتيب <c>HomeInsightsService.CardCatalog</c>.</summary>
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
    public static IReadOnlyList<string> Assign(IReadOnlyList<string> orderedKeys)
    {
        var result = new List<string>(Slots.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var key in orderedKeys)
            if (Slots.Contains(key, StringComparer.Ordinal) && seen.Add(key)) result.Add(key);

        foreach (var slot in Slots)
            if (seen.Add(slot)) result.Add(slot);

        return result;
    }

    /// <summary>المكان اللي القسم ده قاعد فيه حسب الترتيب — بترتيب <see cref="Slots"/>.</summary>
    public static int SlotOf(IReadOnlyList<string> orderedKeys, string cardKey) =>
        IndexOf(Assign(orderedKeys), cardKey);

    /// <summary>القسم اللي قاعد في المكان رقم <paramref name="slotIndex"/>.</summary>
    public static string CardInSlot(IReadOnlyList<string> orderedKeys, int slotIndex)
    {
        var assignments = Assign(orderedKeys);
        return slotIndex >= 0 && slotIndex < assignments.Count ? assignments[slotIndex] : string.Empty;
    }

    private static int IndexOf(IReadOnlyList<string> assignments, string cardKey)
    {
        for (var index = 0; index < assignments.Count; index++)
            if (string.Equals(assignments[index], cardKey, StringComparison.Ordinal)) return index;

        return -1;
    }
}
