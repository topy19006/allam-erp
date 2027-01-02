using System.Collections.Specialized;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;

namespace AllamErp.Wpf.Controls;

/// <summary>
/// حفظ ترتيب أعمدة الجداول وعرضها لكل مستخدم ولكل جدول:
/// <list type="bullet">
/// <item>بيتفعّل مرة واحدة من ستايل DataGrid في <c>Theme/Controls.xaml</c> — فكل الجداول بتاخده من غير ما كل شاشة تظبطه.</item>
/// <item>الترتيب والعرض بيتحفظوا في الإعدادات بمفتاح لكل مستخدم (<c>ui.grids.&lt;screen.grid&gt;.&lt;userId&gt;</c>).</item>
/// <item>كليك يمين على رأس الجدول فيه «إرجاع الأعمدة لأصلها».</item>
/// </list>
/// زي TableKeyboard: خاصية مرفقة واحدة، من غير أي كود في الشاشات.
/// </summary>
public static class GridLayout
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(GridLayout), new PropertyMetadata(false, OnEnabledChanged));

    public static void SetEnabled(DependencyObject element, bool value) => element.SetValue(EnabledProperty, value);

    public static bool GetEnabled(DependencyObject element) => (bool)element.GetValue(EnabledProperty);

    private static readonly ConditionalWeakTable<DataGrid, GridState> States = new();

    private static readonly DependencyPropertyDescriptor ColumnWidth =
        DependencyPropertyDescriptor.FromProperty(DataGridColumn.WidthProperty, typeof(DataGridColumn));
    private static readonly List<WeakReference<DataGrid>> Hosts = new();

    /// <summary>حالة جدول واحد.</summary>
    private sealed class GridState
    {
        public DataGrid Grid = null!;
        public string Key = string.Empty;
        public bool Ready;
        public bool Loading;
        public bool Applying;
        public GridLayoutState? Saved;
        public DispatcherTimer? SaveTimer;
        public EventHandler? WidthHandler;
        public readonly Dictionary<string, int> OriginalIndex = new(StringComparer.Ordinal);
        public readonly Dictionary<string, DataGridLength> OriginalWidth = new(StringComparer.Ordinal);
    }

    private static void OnEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not DataGrid grid) return;

        if (e.NewValue is true)
        {
            grid.Loaded -= OnGridLoaded;
            grid.Loaded += OnGridLoaded;
            grid.ColumnReordered -= OnColumnReordered;
            grid.ColumnReordered += OnColumnReordered;
            grid.ContextMenuOpening -= OnContextMenuOpening;
            grid.ContextMenuOpening += OnContextMenuOpening;
            grid.Columns.CollectionChanged -= OnColumnsChanged;
            grid.Columns.CollectionChanged += OnColumnsChanged;
        }
        else
        {
            Detach(grid);
        }
    }

    private static void Detach(DataGrid grid)
    {
        grid.Loaded -= OnGridLoaded;
        grid.ColumnReordered -= OnColumnReordered;
        grid.ContextMenuOpening -= OnContextMenuOpening;
        grid.Columns.CollectionChanged -= OnColumnsChanged;
        if (States.TryGetValue(grid, out var state)) UnhookWidths(state);
        States.Remove(grid);
    }

    private static void OnColumnsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (sender is not System.Collections.ObjectModel.ObservableCollection<DataGridColumn> columns) return;

        // الأعمدة اللي بتتبني وقت التشغيل بتوصل بعد اللود — بنستنى أول ما تبقى موجودة.
        foreach (var reference in Hosts)
        {
            if (!reference.TryGetTarget(out var grid)) continue;
            if (!ReferenceEquals(grid.Columns, columns)) continue;

            TryStart(grid);
            if (!States.TryGetValue(grid, out var state) || !state.Ready) return;

            HookWidths(state);

            // الأعمدة اللي بتتبني أو بتتبدّل بعد الفتح: من غير ده الترتيب المحفوظ كان بيضيع
            // (نفس نوع الباج اللي كان في كروت الرئيسية).
            if (state.Saved is not null) Apply(state, state.Saved);
            return;
        }
    }

    /// <summary>عرض العمود مش حدث على DataGrid — بنسمعه من خاصية العرض نفسها على كل عمود.</summary>
    private static void HookWidths(GridState state)
    {
        var handler = state.WidthHandler ??= (_, _) => ScheduleSave(state.Grid);
        foreach (var column in state.Grid.Columns)
        {
            ColumnWidth.RemoveValueChanged(column, handler);
            ColumnWidth.AddValueChanged(column, handler);
        }
    }

    private static void UnhookWidths(GridState state)
    {
        var handler = state.WidthHandler;
        if (handler is null) return;
        foreach (var column in state.Grid.Columns)
            ColumnWidth.RemoveValueChanged(column, handler);
    }

    private static void OnGridLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not DataGrid grid) return;

        Hosts.RemoveAll(reference => !reference.TryGetTarget(out _));
        if (!Hosts.Any(reference => reference.TryGetTarget(out var known) && ReferenceEquals(known, grid)))
            Hosts.Add(new WeakReference<DataGrid>(grid));

        TryStart(grid);
    }

    private static void TryStart(DataGrid grid)
    {
        var state = States.GetValue(grid, created => new GridState { Grid = created });
        if (state.Ready || state.Loading) return;
        if (grid.Columns.Count == 0) return;

        state.Loading = true;
        AllamErp.Wpf.Services.UiTask.Fire(() => LoadAsync(state), nameof(GridLayout));
    }

    private static async Task LoadAsync(GridState state)
    {
        var grid = state.Grid;
        try
        {
            state.Key = KeyOf(grid);
            CaptureOriginal(state);

            var saved = await GridLayouts.Store.LoadAsync(state.Key).ConfigureAwait(true);
            state.Loading = false;
            state.Ready = true;
            HookWidths(state);

            // بنحتفظ بالترتيب المحفوظ عشان نعيد تطبيقه لو الأعمدة اتبنت أو اتغيّرت بعد كده.
            state.Saved = saved is null || saved.IsEmpty ? null : saved;
            if (state.Saved is null) return;

            Apply(state, state.Saved);
        }
        catch (Exception error)
        {
            state.Loading = false;
            state.Ready = true;
            System.Diagnostics.Debug.WriteLine($"grid layout load: {error.Message}");
        }
    }

    /// <summary>الترتيب والعرض الأصليين وقت أول فتح — دول اللي «إرجاع الأعمدة لأصلها» بيرجّع ليهم.</summary>
    private static void CaptureOriginal(GridState state)
    {
        state.OriginalIndex.Clear();
        state.OriginalWidth.Clear();
        foreach (var column in state.Grid.Columns)
        {
            var key = ColumnKey(column);
            state.OriginalIndex[key] = column.DisplayIndex;
            state.OriginalWidth[key] = column.Width;
        }
    }

    private static void Apply(GridState state, GridLayoutState saved)
    {
        var grid = state.Grid;
        if (grid.Columns.Count == 0) return;

        state.Applying = true;
        try
        {
            foreach (var column in saved.Columns.OrderBy(entry => entry.Index))
            {
                var target = FindColumn(grid, column.Key);
                if (target is null) continue;

                var index = Math.Clamp(column.Index, 0, grid.Columns.Count - 1);
                if (target.DisplayIndex != index) target.DisplayIndex = index;
            }

            foreach (var column in saved.Columns)
            {
                var target = FindColumn(grid, column.Key);
                if (target is null || column.Width <= 0) continue;
                if (!Enum.TryParse<DataGridLengthUnitType>(column.Unit, out var unit)) continue;
                if (unit is not (DataGridLengthUnitType.Pixel or DataGridLengthUnitType.Star)) continue;

                target.Width = new DataGridLength(column.Width, unit);
            }
        }
        finally
        {
            state.Applying = false;
        }
    }

    private static void OnColumnReordered(object? sender, DataGridColumnEventArgs e)
    {
        if (sender is DataGrid grid) ScheduleSave(grid);
    }

    /// <summary>الحفظ مؤجّل شوية: السحب بيرفع الحدث كذا مرة، ومش عايزين كتابة على كل بكسل.</summary>
    private static void ScheduleSave(DataGrid grid)
    {
        if (!States.TryGetValue(grid, out var state)) return;
        if (!state.Ready || state.Applying || string.IsNullOrEmpty(state.Key)) return;

        if (state.SaveTimer is null)
        {
            var timer = new DispatcherTimer(DispatcherPriority.Background, grid.Dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(600)
            };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                SaveNow(grid);
            };
            state.SaveTimer = timer;
        }

        state.SaveTimer.Stop();
        state.SaveTimer.Start();
    }

    /// <summary>بيحفظ ترتيب الأعمدة وعرضها الحالي — بيتنادى من المؤقت، ومن الاختبارات.</summary>
    internal static void SaveNow(DataGrid grid)
    {
        if (!States.TryGetValue(grid, out var state)) return;
        if (!state.Ready || string.IsNullOrEmpty(state.Key)) return;

        var snapshot = Snapshot(state);
        state.Saved = snapshot;
        _ = GridLayouts.Store.SaveAsync(state.Key, snapshot);
    }

    private static GridLayoutState Snapshot(GridState state)
    {
        var layout = new GridLayoutState();
        foreach (var column in state.Grid.Columns.OrderBy(entry => entry.DisplayIndex))
        {
            layout.Columns.Add(new GridColumnLayout
            {
                Key = ColumnKey(column),
                Index = column.DisplayIndex,
                Width = column.Width.Value,
                Unit = column.Width.UnitType.ToString()
            });
        }

        return layout;
    }

    /// <summary>بيرجّع الأعمدة لترتيبها وعرضها الأصليين ويمسح المحفوظ.</summary>
    internal static void ResetToOriginal(DataGrid grid)
    {
        if (!States.TryGetValue(grid, out var state)) return;

        state.Applying = true;
        try
        {
            foreach (var column in grid.Columns.ToList())
            {
                var key = ColumnKey(column);
                if (!state.OriginalIndex.TryGetValue(key, out var index)) continue;
                column.DisplayIndex = Math.Clamp(index, 0, grid.Columns.Count - 1);
            }

            foreach (var column in grid.Columns.ToList())
            {
                var key = ColumnKey(column);
                if (!state.OriginalWidth.TryGetValue(key, out var width)) continue;
                column.Width = width;
            }
        }
        finally
        {
            state.Applying = false;
        }

        state.Saved = null;
        if (!string.IsNullOrEmpty(state.Key)) _ = GridLayouts.Store.ClearAsync(state.Key);
    }

    /// <summary>كليك يمين على رأس الجدول: «إرجاع الأعمدة لأصلها» في مكان واحد لكل الجداول.</summary>
    private static void OnContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (sender is not DataGrid grid) return;
        if (!States.TryGetValue(grid, out _)) return;
        if (grid.ContextMenu is not null) return;
        if (!IsHeaderHit(e.OriginalSource as DependencyObject)) return;

        var reset = new MenuItem { Header = "إرجاع الأعمدة لأصلها" };
        reset.Click += (_, _) => ResetToOriginal(grid);

        var menu = new ContextMenu();
        menu.Items.Add(reset);
        grid.ContextMenu = menu;
    }

    private static bool IsHeaderHit(DependencyObject? source)
    {
        try
        {
            for (var node = source; node is not null; node = VisualTreeHelper.GetParent(node))
                if (node is DataGridColumnHeader) return true;
        }
        catch (InvalidOperationException)
        {
            // مصدر الحدث مش عنصر مرئي (نص جوه تمبلت) — يعني مش على الرأس.
        }

        return false;
    }

    /// <summary>مفتاح الجدول: الشاشة + اسم الجدول (أو أول أعمدة لو مفيش اسم).</summary>
    internal static string KeyOf(DataGrid grid)
    {
        var screen = ScreenOf(grid);
        var name = AutomationProperties.GetName(grid);
        if (string.IsNullOrWhiteSpace(name)) name = grid.Name;
        if (string.IsNullOrWhiteSpace(name))
            name = "cols:" + string.Join("|", grid.Columns.Take(3).Select(ColumnKey)) + "#" + grid.Columns.Count;

        return $"{screen}.{name}";
    }

    private static string ScreenOf(DataGrid grid)
    {
        DependencyObject? node = grid;
        while (node is not null)
        {
            if (node is UserControl control) return control.GetType().Name;
            node = node is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(node)
                : LogicalTreeHelper.GetParent(node);
        }

        return "Screen";
    }

    /// <summary>هوية العمود: عنوانه، وإلا مسار الربط، وإلا موضعه.</summary>
    internal static string ColumnKey(DataGridColumn column)
    {
        var header = column.Header?.ToString();
        if (!string.IsNullOrWhiteSpace(header)) return header.Trim();

        if (column is DataGridBoundColumn { Binding: Binding binding })
            return binding.Path?.Path ?? $"col{column.DisplayIndex}";

        return $"col{column.DisplayIndex}";
    }

    private static DataGridColumn? FindColumn(DataGrid grid, string key) =>
        grid.Columns.FirstOrDefault(column => string.Equals(ColumnKey(column), key, StringComparison.Ordinal));
}
