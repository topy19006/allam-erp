using System.Windows;
using System.Windows.Controls;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.Wpf.Views.Screens;

/// <summary>
/// بيوزّع أقسام الرئيسية على الأماكن الثابتة في الشاشة حسب ترتيب المستخدم.
/// <para>
/// كل قسم بيتلف في <see cref="ContentControl"/> في نفس مكانه بالظبط (بياخد `Grid.Row`/`Grid.Column`
/// والهامش والمحاذاة من القسم نفسه)، والقسم بيتحط جواه. بعد كده الترتيب بيبدّل **مين يقعد فين**:
/// الأماكن وعروضها وارتفاعاتها ما بتتغيّرش، فشكل الصفحة اللي محمد وافق عليه بيفضل زي ما هو.
/// </para>
/// </summary>
internal static class DashboardCardSlotHost
{
    /// <summary>
    /// بيلفّ كل قسم في مكانه. بيرجّع قائمة الأماكن بترتيب <paramref name="cards"/>،
    /// أو قائمة فاضية لو أي قسم مش جاهز (ساعتها الشاشة بتفضل زي ما هي).
    /// </summary>
    public static List<ContentControl> Wrap(IReadOnlyList<(string Key, FrameworkElement? Card)> cards)
    {
        var slots = new List<ContentControl>(cards.Count);
        foreach (var (key, card) in cards)
        {
            if (string.IsNullOrWhiteSpace(key) || card?.Parent is not Panel parent) return new List<ContentControl>();
            if (parent.Children.IndexOf(card) < 0) return new List<ContentControl>();
        }

        foreach (var (key, card) in cards)
        {
            var parent = (Panel)card!.Parent;
            var slot = new ContentControl
            {
                Tag = key,
                Content = card,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Stretch,
                HorizontalAlignment = card.HorizontalAlignment,
                VerticalAlignment = card.VerticalAlignment,
                Margin = card.Margin,
                // المسافات بقت على المكان مش على القسم، فأي قسم ييجي هنا بياخد نفس الإيقاع.
                Focusable = false
            };

            CopyGridPosition(card, slot);
            card.Tag = key;
            card.Margin = new Thickness(0);

            var index = parent.Children.IndexOf(card);
            parent.Children.RemoveAt(index);
            parent.Children.Insert(index, slot);
            slots.Add(slot);
        }

        return slots;
    }

    /// <summary>
    /// بيرتّب الأقسام: بيجمعهم من أماكنهم، وبعدين يفضّي الأماكن كلها (عشان العنصر ما يبقاش له أبين)،
    /// وبعدين يحط كل قسم في مكانه الجديد. بيرجّع `false` لو الأماكن مش مكتملة.
    /// </summary>
    public static bool Arrange(IReadOnlyList<ContentControl> slots, IReadOnlyList<string> orderedKeys)
    {
        if (slots.Count == 0) return false;

        var cards = new Dictionary<string, FrameworkElement>(StringComparer.Ordinal);
        foreach (var slot in slots)
        {
            if (slot.Content is not FrameworkElement card) continue;
            if (card.Tag is not string key || string.IsNullOrWhiteSpace(key)) continue;
            cards[key] = card;
        }

        if (cards.Count != slots.Count) return false;

        // ترتيب الأماكن: اللي المستخدم رتّبه الأول، وبعده اللي مش في الترتيب بترتيب أماكنه الحالي.
        var assignments = new List<string>(slots.Count);
        foreach (var key in orderedKeys)
            if (cards.ContainsKey(key) && !assignments.Contains(key, StringComparer.Ordinal)) assignments.Add(key);

        foreach (var slot in slots)
            if (slot.Tag is string key && cards.ContainsKey(key) && !assignments.Contains(key, StringComparer.Ordinal))
                assignments.Add(key);

        if (assignments.Count != slots.Count) return false;

        foreach (var slot in slots) slot.Content = null;

        for (var index = 0; index < slots.Count; index++)
        {
            if (!cards.TryGetValue(assignments[index], out var card)) continue;
            slots[index].Content = card;
        }

        return true;
    }

    /// <summary>المفتاح اللي قاعد في المكان رقم <paramref name="slotIndex"/> دلوقتي.</summary>
    public static string? KeyInSlot(IReadOnlyList<ContentControl> slots, int slotIndex) =>
        slotIndex >= 0 && slotIndex < slots.Count && slots[slotIndex].Content is FrameworkElement card
            ? card.Tag as string
            : null;

    /// <summary>مكان القسم في الشبكة: بياخده المكان الجديد منه، عشان الموضع يفضل صريح مش ضمني.</summary>
    private static void CopyGridPosition(FrameworkElement from, FrameworkElement to)
    {
        Grid.SetRow(to, Grid.GetRow(from));
        Grid.SetColumn(to, Grid.GetColumn(from));
        Grid.SetRowSpan(to, Grid.GetRowSpan(from));
        Grid.SetColumnSpan(to, Grid.GetColumnSpan(from));
    }
}
