using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using AllamErp.Application.Services;
using AllamErp.Wpf.ViewModels;
using AllamErp.Wpf.Views.Screens;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// سحب وترتيب أقسام الرئيسية: الترتيب المحفوظ في «تخصيص الكروت» بيتطبّق على الشاشة،
/// والسحب على الشاشة بيحفظ الترتيب — والأماكن نفسها (عروضها وارتفاعها) ما بتتحركش.
/// </summary>
public sealed class DashboardCardSlotsTests
{
    // ===================== منطق التوزيع (من غير شاشة) =====================

    [Fact]
    public void Every_card_you_can_customize_has_a_place_on_the_screen()
    {
        var catalog = HomeInsightsService.CardCatalog.Select(card => card.Key).ToList();

        // الترتيب نفسه مهم مش المجموعة بس: أول ما البرنامج يفتح، الترتيب المحفوظ هو ترتيب الكتالوج،
        // فلو الاتنين مش بنفس الترتيب الشاشة هتطلع مبعترة من أول مرة.
        DashboardCardSlots.Slots.Should().Equal(catalog,
            "ترتيب الكتالوج لازم يطابق ترتيب الأماكن على الشاشة، وإلا أول رسم بيطلع مبعتر");
    }

    [Fact]
    public void Default_order_puts_every_card_in_its_own_place()
    {
        DashboardCardSlots.Assign(DashboardCardSlots.Slots, DashboardCardSlots.Slots).Should().Equal(DashboardCardSlots.Slots);
    }

    [Fact]
    public void Swapping_two_cards_swaps_their_places_only()
    {
        var order = DashboardCardSlots.Slots.ToList();
        (order[0], order[3]) = (order[3], order[0]);

        var assignments = DashboardCardSlots.Assign(DashboardCardSlots.Slots, order);

        DashboardCardSlots.CardInSlot(order, 0).Should().Be("orders");
        DashboardCardSlots.CardInSlot(order, 3).Should().Be("kpis");
        assignments.Should().BeEquivalentTo(DashboardCardSlots.Slots, "مفيش مكان زاد أو قل");
        assignments.Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void Unknown_and_repeated_keys_do_not_break_the_screen()
    {
        var assignments = DashboardCardSlots.Assign(DashboardCardSlots.Slots, new[] { "treasury", "مش-موجود", "treasury", "" });

        assignments.Should().HaveCount(DashboardCardSlots.Slots.Count);
        assignments[0].Should().Be("treasury");
        assignments.Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void Cards_missing_from_the_saved_order_keep_their_natural_place()
    {
        var assignments = DashboardCardSlots.Assign(DashboardCardSlots.Slots, new[] { "materials", "goal" });

        assignments.Take(2).Should().Equal("materials", "goal");
        assignments.Skip(2).Should().Equal(DashboardCardSlots.Slots.Where(key => key is not ("materials" or "goal")));
    }

    [Fact]
    public void Dropping_on_a_card_asks_for_that_card_position()
    {
        var order = DashboardCardSlots.Slots.ToList();

        DashboardCardSlots.TargetIndexFor(order, "treasury").Should().Be(5);
        DashboardCardSlots.TargetIndexFor(order, "مش-موجود").Should().Be(-1);
    }

    // ===================== اللفّ والتوزيع على شاشة حقيقية =====================

    [Fact]
    public void Wrapping_keeps_every_card_in_its_own_place_and_takes_its_spacing()
    {
        UiTestThread.Run(() =>
        {
            var (window, grid, cards) = BuildScreen();
            try
            {
                var host = DashboardCardSlotHost.Build(Keys(cards), (_, _) => { });
                host.Should().NotBeNull();

                for (var index = 0; index < cards.Count; index++)
                {
                    var slot = host!.Frames[index];
                    var card = cards[index];

                    card.Parent.Should().BeSameAs(slot, "القسم جوه مكانه مش في الشاشة على طول");
                    Grid.GetColumn(slot).Should().Be(index, "المكان واخد موضع القسم نفسه");
                    slot.Margin.Should().Be(new Thickness(index * 8, 0, 0, 0), "المسافات بقت على المكان");
                    card.Margin.Should().Be(new Thickness(0));
                }

                grid.Children.Count.Should().Be(cards.Count, "عدد الأماكن زي عدد الأقسام بالظبط");
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Arranging_moves_the_cards_between_the_places_and_leaves_the_places_where_they_are()
    {
        UiTestThread.Run(() =>
        {
            var (window, _, cards) = BuildScreen();
            try
            {
                var host = DashboardCardSlotHost.Build(Keys(cards), (_, _) => { })!;
                var places = host.Frames.ToList();
                var columns = places.Select(Grid.GetColumn).ToList();

                host.Arrange(new[] { "card-2", "card-1", "card-0" });

                host.Frames.Select(Grid.GetColumn).Should().Equal(columns, "الأماكن ما بتتحركش");
                places[0].Should().BeSameAs(cards[2].Parent);
                places[1].Should().BeSameAs(cards[1].Parent);
                places[2].Should().BeSameAs(cards[0].Parent);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Arranging_twice_keeps_working_the_second_time()
    {
        UiTestThread.Run(() =>
        {
            var (window, _, cards) = BuildScreen();
            try
            {
                var host = DashboardCardSlotHost.Build(Keys(cards), (_, _) => { })!;

                // أول ترتيب (زي أول فتح للشاشة).
                host.Arrange(new[] { "card-2", "card-1", "card-0" });
                host.Describe().Should().Be("0:card-2,1:card-1,2:card-0");

                // ترتيب تاني (زي سحب بعد ما الشاشة مفتوحة). المكان كان ماسك مرجع القسم القديم،
                // فإعادة التوزيع كانت بترمي أو بتسيب الشاشة زي ما هي — الترتيب يتطبّق بعد إعادة
                // الفتح بس. ده العيب اللي التيست ده بيقفله.
                host.Arrange(new[] { "card-1", "card-0", "card-2" });
                host.Describe().Should().Be("0:card-1,1:card-0,2:card-2");
                cards[1].Parent.Should().BeSameAs(host.Frames[0]);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void A_drag_that_is_dropped_asks_to_save_the_new_order()
    {
        UiTestThread.Run(() =>
        {
            var (window, _, cards) = BuildScreen();
            try
            {
                string? from = null;
                string? to = null;
                var host = DashboardCardSlotHost.Build(Keys(cards), (source, target) =>
                {
                    from = source;
                    to = target;
                })!;

                host.PreviewDrag(0, 2, 0.5).Should().BeTrue();
                host.CommitPreviewDrag().Should().BeTrue();

                from.Should().Be("card-0");
                to.Should().Be("card-2");
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Dropping_a_card_on_itself_is_not_a_move()
    {
        UiTestThread.Run(() =>
        {
            var (window, _, cards) = BuildScreen();
            try
            {
                var moved = 0;
                var host = DashboardCardSlotHost.Build(Keys(cards), (_, _) => moved++)!;

                host.PreviewDrag(1, 1, 0.5).Should().BeFalse();
                host.CommitPreviewDrag().Should().BeFalse();
                moved.Should().Be(0);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void The_screen_has_the_places_the_arrangement_needs()
    {
        var xaml = File.ReadAllText(Path.Combine(SourceRoot(), "src", "AllamErp.Wpf", "Views", "Screens",
            "DashboardView.xaml"));

        foreach (var name in new[] { "KpiGrid", "AttentionCard", "ChartCard", "OrdersCard", "OverdueCard",
                     "TreasuryCard", "GoalCard", "OperationsCard", "MaterialsCard" })
            xaml.Should().Contain($"x:Name=\"{name}\"",
                $"مكان «{name}» لازم يكون له اسم عشان الترتيب يشتغل عليه");
    }

    // ===================== أدوات =====================

    private static List<(string Key, FrameworkElement? Card)> Keys(IReadOnlyList<Border> cards) =>
        cards.Select((card, index) => ($"card-{index}", (FrameworkElement?)card)).ToList();

    /// <summary>شاشة مصغّرة بنفس شكل الرئيسية: Grid بثلاث أعمدة، كل قسم Border في عمود.</summary>
    private static (Window Window, Grid Grid, List<Border> Cards) BuildScreen()
    {
        var grid = new Grid();
        var cards = new List<Border>();
        for (var index = 0; index < 3; index++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var card = new Border { Margin = new Thickness(index * 8, 0, 0, 0), Background = Brushes.Transparent };
            Grid.SetColumn(card, index);
            grid.Children.Add(card);
            cards.Add(card);
        }

        var window = new Window
        {
            Width = 600,
            Height = 300,
            Content = grid,
            ShowInTaskbar = false,
            WindowStyle = WindowStyle.None
        };

        window.Show();
        grid.UpdateLayout();
        window.Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.Loaded);
        grid.UpdateLayout();

        return (window, grid, cards);
    }

    private static string SourceRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        for (var level = 0; level < 10 && directory is not null; level++, directory = directory.Parent)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "src", "AllamErp.Wpf")))
                return directory.FullName;
        }

        throw new DirectoryNotFoundException("مش لاقي جذر الريبو من " + AppContext.BaseDirectory);
    }
}
