using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using AllamErp.Wpf.Shell;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// سحب وترتيب كروت الرئيسية (ورقة «ملموس»): الترتيب المحفوظ لكل مستخدم،
/// القفل اللي بيرجّع الافتراضي من غير ما يمسح المحفوظ، والنقل بالكيبورد.
/// </summary>
public sealed class WidgetBoardTests
{
    private sealed class Card
    {
        public Card(string title) => Title = title;

        public string Title { get; }

        public override string ToString() => Title;
    }

    // ===================== منطق الترتيب (من غير شاشة) =====================

    [Fact]
    public void Saved_order_keeps_new_cards_at_the_end()
    {
        var natural = new[] { "sales", "orders", "stages" };
        var saved = new[] { "stages", "sales" };

        WidgetLayout.Arrange(natural, saved).Should().Equal("stages", "sales", "orders");
    }

    [Fact]
    public void Locked_layout_shows_the_default_order_and_keeps_the_saved_one()
    {
        var layout = new WidgetLayout
        {
            Order = new List<string> { "c", "a", "b" },
            DefaultOrder = new List<string> { "a", "b", "c" },
            Locked = true
        };

        layout.Resolve(new[] { "a", "b", "c" }).Should().Equal("a", "b", "c");
        layout.Order.Should().Equal(new[] { "c", "a", "b" }, "القفل مش بيمسح المحفوظ");

        layout.Locked = false;
        layout.Resolve(new[] { "a", "b", "c" }).Should().Equal("c", "a", "b");
    }

    [Fact]
    public void Corrupt_json_falls_back_to_an_empty_layout()
    {
        var layout = WidgetLayout.Parse("{مش JSON");

        layout.Order.Should().BeEmpty();
        layout.DefaultOrder.Should().BeEmpty();
        layout.Locked.Should().BeFalse();
    }

    [Fact]
    public void Layout_round_trips_through_json()
    {
        var layout = new WidgetLayout
        {
            Order = new List<string> { "b", "a" },
            DefaultOrder = new List<string> { "a", "b" },
            Locked = true
        };

        var parsed = WidgetLayout.Parse(layout.ToJson());

        parsed.Order.Should().Equal("b", "a");
        parsed.DefaultOrder.Should().Equal("a", "b");
        parsed.Locked.Should().BeTrue();
    }

    [Fact]
    public void Card_key_is_the_title_when_there_is_no_key_property()
    {
        WidgetBoard.KeyOf(new Card("مبيعات الشهر")).Should().Be("مبيعات الشهر");
        WidgetBoard.KeyOf(null).Should().BeEmpty();
    }

    [Fact]
    public async Task Store_saves_and_loads_per_board()
    {
        var store = new InMemoryWidgetLayoutStore();
        var layout = new WidgetLayout { Order = new List<string> { "b", "a" } };

        await store.SaveAsync("dashboard.kpis", layout);

        (await store.LoadAsync("dashboard.kpis")).Order.Should().Equal("b", "a");
        (await store.LoadAsync("another.board")).Order.Should().BeEmpty();
        store.SaveCount.Should().Be(1);
    }

    // ===================== الشاشة الحقيقية (ItemsControl على ثريد STA) =====================

    [Fact]
    public void Dragging_a_card_to_another_slot_saves_the_new_order()
    {
        UiTestThread.Run(() =>
        {
            var store = new InMemoryWidgetLayoutStore();
            WidgetLayouts.Store = store;

            var (window, host, items) = BuildBoard("test.drag");
            try
            {
                items.Select(card => card.Title).Should().Equal("a", "b", "c");

                WidgetBoard.MoveItem(host, 0, 2).Should().BeTrue();

                items.Select(card => card.Title).Should().Equal("b", "c", "a");
                store.SaveCount.Should().BeGreaterThan(0);
                store.Raw("test.drag").Should().Contain("b").And.Contain("c");
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Saved_order_is_applied_when_the_screen_opens()
    {
        UiTestThread.Run(() =>
        {
            var store = new InMemoryWidgetLayoutStore();
            store.SaveAsync("test.load", new WidgetLayout
            {
                Order = new List<string> { "c", "a", "b" },
                DefaultOrder = new List<string> { "a", "b", "c" }
            }).GetAwaiter().GetResult();

            WidgetLayouts.Store = store;
            var (window, _, items) = BuildBoard("test.load");
            try
            {
                items.Select(card => card.Title).Should().Equal("c", "a", "b");
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Saved_order_without_a_default_order_is_still_applied()
    {
        // الحالة اللي كانت بتضيّع الترتيب: الإعدادات فيها order بس (من غير defaultOrder)
        // لأن أول حفظ جه قبل ما الشاشة تبني كروتها. لازم الترتيب يفضل، مش يرجع للافتراضي.
        UiTestThread.Run(() =>
        {
            var store = new InMemoryWidgetLayoutStore();
            store.SaveAsync("test.saved-only", new WidgetLayout
            {
                Order = new List<string> { "c", "a", "b" }
            }).GetAwaiter().GetResult();

            WidgetLayouts.Store = store;
            var (window, _, items) = BuildBoard("test.saved-only");
            try
            {
                items.Select(card => card.Title).Should().Equal("c", "a", "b");
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Saved_order_is_applied_when_the_cards_arrive_after_the_screen_loads()
    {
        // الوضع الحقيقي: الشاشة بتفتح والكروت لسه مجتش (بيانات الرئيسية بتتحمّل async)،
        // فالترتيب بيتحمّل وعدد الكروت صفر. لازم يتطبّق أول ما الكروت تتولد،
        // مش يفضل الترتيب الافتراضي زي ما كان بيحصل.
        UiTestThread.Run(() =>
        {
            var store = new InMemoryWidgetLayoutStore();
            store.SaveAsync("test.late", new WidgetLayout
            {
                Order = new List<string> { "c", "a", "b" },
                DefaultOrder = new List<string> { "a", "b", "c" }
            }).GetAwaiter().GetResult();

            WidgetLayouts.Store = store;

            var items = new ObservableCollection<Card>();
            var (window, _, _) = BuildBoard("test.late", items);
            try
            {
                items.Should().BeEmpty("الشاشة بتفتح قبل ما الكروت توصل");

                items.Add(new Card("a"));
                items.Add(new Card("b"));
                items.Add(new Card("c"));

                window.Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.Loaded);
                window.Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.Loaded);

                items.Select(card => card.Title).Should().Equal(new[] { "c", "a", "b" },
                    "الترتيب المحفوظ لازم يتطبّق لما الكروت تتولد");
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Locking_returns_the_default_order_without_erasing_the_saved_one()
    {
        UiTestThread.Run(() =>
        {
            var store = new InMemoryWidgetLayoutStore();
            WidgetLayouts.Store = store;

            var (window, host, items) = BuildBoard("test.lock");
            try
            {
                WidgetBoard.MoveItem(host, 0, 2).Should().BeTrue();
                items.Select(card => card.Title).Should().Equal("b", "c", "a");

                WidgetBoard.SetLocked(host, true);

                WidgetBoard.IsLocked(host).Should().BeTrue();
                items.Select(card => card.Title).Should().Equal("a", "b", "c");
                WidgetLayout.Parse(store.Raw("test.lock")).Order.Should()
                    .Equal(new[] { "b", "c", "a" }, "القفل بيرجّع الافتراضي في العرض وبيسيب المحفوظ");

                // والقفل بيمنع أي نقل جديد
                WidgetBoard.MoveItem(host, 0, 1).Should().BeFalse();

                WidgetBoard.SetLocked(host, false);
                items.Select(card => card.Title).Should().Equal("b", "c", "a");
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Dashboard_home_cards_are_wired_to_the_board_and_its_lock()
    {
        var xaml = File.ReadAllText(Path.Combine(SourceRoot(), "src", "AllamErp.Wpf", "Views", "Screens",
            "DashboardView.xaml"));

        xaml.Should().Contain("shell:WidgetBoard.Board=\"dashboard.kpis\"",
            "كروت الرئيسية لازم تكون مربوطة بلوحة السحب والترتيب");
        xaml.Should().Contain("<shell:WidgetBoardLock",
            "لازم يكون فيه زر قفل للترتيب على الشاشة");
    }

    private static (Window Window, ItemsControl Host, ObservableCollection<Card> Items) BuildBoard(
        string boardKey, ObservableCollection<Card>? cards = null)
    {
        var items = cards ?? new ObservableCollection<Card> { new("a"), new("b"), new("c") };

        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(FrameworkElement.WidthProperty, 120d);
        border.SetValue(FrameworkElement.HeightProperty, 80d);
        border.SetValue(Border.BackgroundProperty, Brushes.Gainsboro);
        border.SetValue(FrameworkElement.MarginProperty, new Thickness(4));
        var template = new DataTemplate { VisualTree = border };

        var panel = new FrameworkElementFactory(typeof(UniformGrid));
        panel.SetValue(UniformGrid.ColumnsProperty, 3);
        panel.SetValue(FrameworkElement.FlowDirectionProperty, FlowDirection.RightToLeft);

        var host = new ItemsControl
        {
            ItemTemplate = template,
            ItemsPanel = new ItemsPanelTemplate(panel),
            Margin = new Thickness(8)
        };

        // نفس ترتيب الشاشة الحقيقية: خاصية اللوحة بتتقرا من XAML قبل ما الـItemsSource يتربط.
        WidgetBoard.SetBoard(host, boardKey);
        host.ItemsSource = items;

        var window = new Window
        {
            Width = 520,
            Height = 220,
            Content = host,
            ShowInTaskbar = false,
            WindowStyle = WindowStyle.None
        };

        window.Show();
        host.UpdateLayout();
        window.Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.Loaded);
        host.UpdateLayout();

        return (window, host, items);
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
