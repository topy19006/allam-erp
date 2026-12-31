using System.Windows;
using System.Windows.Controls;
using AllamErp.Wpf.ViewModels;
using AllamErp.Wpf.Views.Screens;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// ترتيب أقسام الرئيسية على الأماكن الثابتة: الترتيب المحفوظ بيبدّل مين يقعد فين،
/// وشكل الصفحة (الأماكن نفسها) ما بيتغيّرش.
/// </summary>
public sealed class DashboardCardSlotsTests
{
    [Fact]
    public void Default_order_keeps_every_card_in_its_natural_slot()
    {
        DashboardCardSlots.Assign(DashboardCardSlots.Slots)
            .Should().Equal(DashboardCardSlots.Slots);
    }

    [Fact]
    public void Saving_a_new_order_moves_the_cards_between_the_slots()
    {
        // المستخدم طلّع «أحدث الفواتير» لفوق و«محتاج انتباهك» لتحت.
        var ordered = new[]
        {
            "kpis", "orders", "production", "decisions", "overdue", "treasury", "goal", "operations", "materials"
        };

        var assignments = DashboardCardSlots.Assign(ordered);

        assignments.Should().HaveCount(DashboardCardSlots.Slots.Count, "عدد الأماكن ثابت");
        assignments[0].Should().Be("kpis");
        assignments[1].Should().Be("orders", "المكان التاني بقى لأحدث الفواتير");
        assignments[2].Should().Be("production");
        assignments[3].Should().Be("decisions");
        DashboardCardSlots.CardInSlot(ordered, 1).Should().Be("orders");
        DashboardCardSlots.SlotOf(ordered, "decisions").Should().Be(3);
    }

    [Fact]
    public void Cards_missing_from_the_saved_order_keep_their_natural_place_at_the_end()
    {
        // إعدادات قديمة فيها قسمين بس — الباقي يرجع لمكانه الطبيعي.
        var assignments = DashboardCardSlots.Assign(new[] { "orders", "kpis" });

        assignments.Should().HaveCount(DashboardCardSlots.Slots.Count);
        assignments[0].Should().Be("orders");
        assignments[1].Should().Be("kpis");
        assignments.Skip(2).Should().Equal(
            DashboardCardSlots.Slots.Where(slot => slot is not ("orders" or "kpis")));
    }

    [Fact]
    public void Unknown_or_repeated_keys_are_ignored()
    {
        var assignments = DashboardCardSlots.Assign(new[] { "orders", "orders", "قسم-مش-موجود", "kpis" });

        assignments.Should().HaveCount(DashboardCardSlots.Slots.Count);
        assignments[0].Should().Be("orders");
        assignments[1].Should().Be("kpis");
        assignments.Should().OnlyHaveUniqueItems();
        assignments.Should().NotContain("قسم-مش-موجود");
        assignments.Should().Contain("materials", "الأقسام اللي مش في الترتيب بتفضل موجودة");
    }

    [Fact]
    public void Slots_are_refilled_in_the_saved_order()
    {
        UiTestThread.Run(() =>
        {
            var slots = BuildSlots();

            // الترتيب الافتراضي: كل قسم في مكانه الطبيعي.
            DashboardCardSlotHost.Arrange(slots, DashboardCardSlots.Slots).Should().BeTrue();
            DashboardCardSlotHost.KeyInSlot(slots, 0).Should().Be("kpis");
            DashboardCardSlotHost.KeyInSlot(slots, 1).Should().Be("decisions");

            // المستخدم طلّع «أحدث الفواتير» فوق.
            var ordered = new[]
            {
                "orders", "kpis", "decisions", "production", "overdue", "treasury", "goal", "operations", "materials"
            };
            DashboardCardSlotHost.Arrange(slots, ordered).Should().BeTrue();

            DashboardCardSlotHost.KeyInSlot(slots, 0).Should().Be("orders");
            DashboardCardSlotHost.KeyInSlot(slots, 1).Should().Be("kpis");
            DashboardCardSlotHost.KeyInSlot(slots, 3).Should().Be("production");

            // ورجوع للافتراضي تاني.
            DashboardCardSlotHost.Arrange(slots, DashboardCardSlots.Slots).Should().BeTrue();
            DashboardCardSlotHost.KeyInSlot(slots, 0).Should().Be("kpis");
            slots.Should().OnlyHaveUniqueItems(slot => slot.Content, "مفيش قسم بيتكرر في مكانين");
        });
    }

    [Fact]
    public void Arrange_does_nothing_when_a_card_is_missing()
    {
        UiTestThread.Run(() =>
        {
            var slots = BuildSlots();
            slots[2].Content = null;

            DashboardCardSlotHost.Arrange(slots, DashboardCardSlots.Slots).Should().BeFalse();
            DashboardCardSlotHost.KeyInSlot(slots, 0).Should().Be("kpis", "الشاشة بتفضل زي ما هي");
        });
    }

    [Fact]
    public void Wrapping_keeps_each_card_in_its_place_then_moves_them_by_order()
    {
        UiTestThread.Run(() =>
        {
            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition());

            var kpis = new Border { Margin = new Thickness(16, 0, 16, 0) };
            Grid.SetColumn(kpis, 1);
            var decisions = new Border();
            grid.Children.Add(kpis);
            grid.Children.Add(decisions);

            var panel = new StackPanel();
            var treasury = new Border();
            panel.Children.Add(treasury);

            var slots = DashboardCardSlotHost.Wrap(new (string, FrameworkElement?)[]
            {
                ("kpis", kpis), ("decisions", decisions), ("treasury", treasury)
            });

            slots.Should().HaveCount(3);
            Grid.GetColumn(slots[0]).Should().Be(1, "المكان بياخد موضع القسم الصريح (Grid.Column)");
            slots[0].Margin.Should().Be(new Thickness(16, 0, 16, 0), "الهامش بيتنقل للمكان");
            grid.Children.Contains(slots[0]).Should().BeTrue("المكان بيقف مكان القسم جوه نفس الحاوية");
            panel.Children.Contains(slots[2]).Should().BeTrue();
            slots[0].Content.Should().BeSameAs(kpis);

            DashboardCardSlotHost.Arrange(slots, new[] { "treasury", "decisions", "kpis" }).Should().BeTrue();
            DashboardCardSlotHost.KeyInSlot(slots, 0).Should().Be("treasury");
            DashboardCardSlotHost.KeyInSlot(slots, 2).Should().Be("kpis");
            Grid.GetColumn(slots[0]).Should().Be(1, "الأماكن نفسها ما بتتحركش");
        });
    }

    private static List<ContentControl> BuildSlots() =>
        DashboardCardSlots.Slots
            .Select(key => new ContentControl { Content = new Border { Tag = key } })
            .ToList();

    [Fact]
    public void Every_card_lands_in_exactly_one_slot()
    {
        var ordered = new[]
        {
            "materials", "operations", "goal", "treasury", "overdue", "orders", "production", "decisions", "kpis"
        };

        var assignments = DashboardCardSlots.Assign(ordered);

        assignments.Should().Equal(ordered, "الترتيب المقلوب لازم ينعكس بالكامل على الأماكن");
        assignments.Distinct().Should().HaveCount(DashboardCardSlots.Slots.Count);
    }
}
