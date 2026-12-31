using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using AllamErp.Wpf.Controls;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// ترتيب أعمدة الجداول وعرضها: الشكل المحفوظ، التطبيق عند فتح الجدول،
/// الحفظ بعد السحب، والإرجاع للأصل.
/// </summary>
public sealed class GridLayoutTests
{
    [Fact]
    public void Layout_round_trips_through_json()
    {
        var layout = new GridLayoutState();
        layout.Columns.Add(new GridColumnLayout { Key = "الفاتورة", Index = 2, Width = 120, Unit = "Pixel" });
        layout.Columns.Add(new GridColumnLayout { Key = "العميل", Index = 0, Width = 1.6, Unit = "Star" });

        var parsed = GridLayoutState.Parse(layout.ToJson());

        parsed.Columns.Should().HaveCount(2);
        parsed.Columns[0].Key.Should().Be("الفاتورة");
        parsed.Columns[0].Index.Should().Be(2);
        parsed.Columns[0].Width.Should().Be(120);
        parsed.Columns[1].Unit.Should().Be("Star");
    }

    [Fact]
    public void Corrupt_json_falls_back_to_an_empty_layout()
    {
        GridLayoutState.Parse("{مش JSON").IsEmpty.Should().BeTrue();
        GridLayoutState.Parse(null).IsEmpty.Should().BeTrue();
    }

    [Fact]
    public void Saved_column_order_and_width_are_applied_when_the_grid_opens()
    {
        UiTestThread.Run(() =>
        {
            var store = new InMemoryGridLayoutStore();
            GridLayouts.Store = store;

            // جدول أول عشان نعرف المفتاح اللي الجدول هيقرا بيه، وبعدين نزرع الترتيب تحته.
            var (first, firstGrid) = BuildGrid();
            var key = GridLayout.KeyOf(firstGrid);
            first.Close();

            var layout = new GridLayoutState();
            layout.Columns.Add(new GridColumnLayout { Key = "ج", Index = 0, Width = 140, Unit = "Pixel" });
            layout.Columns.Add(new GridColumnLayout { Key = "أ", Index = 1, Width = 140, Unit = "Pixel" });
            layout.Columns.Add(new GridColumnLayout { Key = "ب", Index = 2, Width = 140, Unit = "Pixel" });
            store.SaveAsync(key, layout).GetAwaiter().GetResult();

            var (window, grid) = BuildGrid();
            try
            {
                window.Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.Loaded);

                HeaderOf(grid, 0).Should().Be("ج");
                HeaderOf(grid, 1).Should().Be("أ");
                HeaderOf(grid, 2).Should().Be("ب");
                grid.Columns[0].Width.Value.Should().Be(140);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Saved_order_is_reapplied_when_the_columns_are_rebuilt_after_the_grid_loads()
    {
        // نفس نوع الباج اللي كان في كروت الرئيسية: الشاشة تبني أعمدتها بعد التحميل
        // (أو تعيد بناءها لما الفلتر يتغيّر) — الترتيب المحفوظ لازم يرجع، مش يضيع.
        UiTestThread.Run(() =>
        {
            var store = new InMemoryGridLayoutStore();
            GridLayouts.Store = store;

            var (first, firstGrid) = BuildGrid("lateGrid");
            var key = GridLayout.KeyOf(firstGrid);
            first.Close();

            var layout = new GridLayoutState();
            layout.Columns.Add(new GridColumnLayout { Key = "ج", Index = 0, Width = 120, Unit = "Pixel" });
            layout.Columns.Add(new GridColumnLayout { Key = "أ", Index = 1, Width = 120, Unit = "Pixel" });
            layout.Columns.Add(new GridColumnLayout { Key = "ب", Index = 2, Width = 120, Unit = "Pixel" });
            store.SaveAsync(key, layout).GetAwaiter().GetResult();

            var (window, grid) = BuildGrid("lateGrid");
            try
            {
                window.Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.Loaded);
                HeaderOf(grid, 0).Should().Be("ج");

                // إعادة بناء الأعمدة زي ما شاشات بتعمل مع تغيير الفلتر.
                grid.Columns.Clear();
                foreach (var header in new[] { "أ", "ب", "ج" })
                    grid.Columns.Add(new DataGridTextColumn { Header = header, Width = new DataGridLength(100) });

                window.Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.Loaded);

                HeaderOf(grid, 0).Should().Be("ج", "الترتيب المحفوظ لازم يرجع بعد إعادة بناء الأعمدة");
                HeaderOf(grid, 2).Should().Be("ب");
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Reordering_columns_saves_the_new_order()
    {
        UiTestThread.Run(() =>
        {
            var store = new InMemoryGridLayoutStore();
            GridLayouts.Store = store;

            var (window, grid) = BuildGrid();
            try
            {
                window.Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.Loaded);

                var key = GridLayout.KeyOf(grid);
                grid.Columns[0].DisplayIndex = 2;
                GridLayout.SaveNow(grid);

                var saved = GridLayoutState.Parse(store.Raw(key));
                saved.Columns.Should().HaveCount(3);
                saved.Columns[0].Key.Should().Be("ب", "العمود الأول بقى في الآخر");
                saved.Columns[2].Key.Should().Be("أ");
                store.SaveCount.Should().BeGreaterThan(0);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Reset_brings_the_original_order_back_and_clears_the_saved_one()
    {
        UiTestThread.Run(() =>
        {
            var store = new InMemoryGridLayoutStore();
            GridLayouts.Store = store;

            var (window, grid) = BuildGrid();
            try
            {
                window.Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.Loaded);

                var key = GridLayout.KeyOf(grid);
                grid.Columns[0].DisplayIndex = 2;
                GridLayout.SaveNow(grid);
                HeaderOf(grid, 2).Should().Be("أ");

                GridLayout.ResetToOriginal(grid);

                HeaderOf(grid, 0).Should().Be("أ");
                HeaderOf(grid, 1).Should().Be("ب");
                HeaderOf(grid, 2).Should().Be("ج");
                store.Raw(key).Should().BeNull("الإرجاع للأصل بيمسح المحفوظ");
            }
            finally
            {
                window.Close();
            }
        });
    }

    private static (Window Window, DataGrid Grid) BuildGrid(string name = "testGrid")
    {
        var grid = new DataGrid
        {
            Name = name,
            AutoGenerateColumns = false,
            IsReadOnly = true
        };

        foreach (var header in new[] { "أ", "ب", "ج" })
            grid.Columns.Add(new DataGridTextColumn { Header = header, Width = new DataGridLength(100) });

        GridLayout.SetEnabled(grid, true);

        var window = new Window
        {
            Width = 520,
            Height = 220,
            Content = grid,
            ShowInTaskbar = false,
            WindowStyle = WindowStyle.None
        };

        window.Show();
        grid.UpdateLayout();
        window.Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.Loaded);
        return (window, grid);
    }

    private static string HeaderOf(DataGrid grid, int displayIndex) =>
        grid.Columns.First(column => column.DisplayIndex == displayIndex).Header?.ToString() ?? string.Empty;
}
