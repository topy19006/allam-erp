using System.Collections;
using System.Collections.Specialized;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using AllamErp.Wpf.Theme;

namespace AllamErp.Wpf.Shell;

/// <summary>
/// سحب وترتيب كروت الرئيسية على ورقة الحركة «ملموس»:
/// <list type="bullet">
/// <item>المستخدم بيسحب الكارت، والكروت التانية بتزحف لمكانها الجديد بسبرينج 520/38 (≈260ms من غير تجاوز) — مش بتنط.</item>
/// <item>الترتيب بيتحفظ لكل مستخدم في الإعدادات عن طريق <see cref="WidgetLayouts.Store"/>.</item>
/// <item>القفل بيرجّع الترتيب الافتراضي في العرض وبيسيب المحفوظ زي ما هو.</item>
/// <item>الكيبورد: Ctrl+الأسهم بينقل الكارت اللي عليه التركيز، وCtrl+Home/End للأول والآخر.</item>
/// <item>تقليل الحركة في ويندوز أو جهاز بطيء: مدد v6 (90/140/220) بنفس الشكل، من غير سبرينج.</item>
/// </list>
/// الحركة على TranslateTransform وScaleTransform وOpacity بس، وعدد الكروت المتحركة في اللحظة ≤ 40.
/// </summary>
public static class WidgetBoard
{
    // ===== أرقام ورقة الحركة =====
    public const double SpringStiffness = 520;
    public const double SpringDamping = 38;
    public const double SpringMass = 1;
    public const double LiftScale = 1.04;
    public const int ReducedFastMs = 90;
    public const int ReducedBaseMs = 140;
    public const int ReducedSlowMs = 220;
    public const int MaxAnimated = 40;

    /// <summary>بيتنادى لما حالة قفل لوحة تتغيّر — زر القفل بيسمع عليه عشان يغيّر شكله.</summary>
    public static event Action<string, bool>? LockChanged;

    public static readonly DependencyProperty BoardProperty = DependencyProperty.RegisterAttached(
        "Board", typeof(string), typeof(WidgetBoard), new PropertyMetadata(null, OnBoardChanged));

    public static void SetBoard(DependencyObject element, string? value) => element.SetValue(BoardProperty, value);

    public static string? GetBoard(DependencyObject element) => (string?)element.GetValue(BoardProperty);

    private static readonly ConditionalWeakTable<ItemsControl, BoardState> States = new();
    private static readonly List<WeakReference<ItemsControl>> Hosts = new();

    // ===== تشخيص مؤقت (فرع اللقطات بس): كل خطوة في تحميل الترتيب وتطبيقه =====
    // بيكتب في drag-shots/board-diag.txt جنب اللقطات عشان الفرق بين «الخدمة رجّعت الترتيب»
    // و«الشاشة طبّقته» يبان من تشغيل حقيقي.
    private static readonly List<string> TraceLines = new();
    private static readonly object TraceLock = new();

    private static void TraceAdd(string line)
    {
        var row = $"pid={Environment.ProcessId} {line}";
        lock (TraceLock)
        {
            TraceLines.Add(row);
            if (TraceLines.Count > 40) TraceLines.RemoveAt(0);
        }

        try
        {
            var folder = System.IO.Path.Combine(Environment.CurrentDirectory, "drag-shots");
            if (System.IO.Directory.Exists(folder))
                System.IO.File.AppendAllText(System.IO.Path.Combine(folder, "board-diag.txt"), row + Environment.NewLine);
        }
        catch
        {
            // التشخيص عمره ما يكسر الشاشة.
        }
    }

    /// <summary>حالة لوحة واحدة مربوطة بـItemsControl.</summary>
    private sealed class BoardState
    {
        public ItemsControl Host = null!;
        public string Key = string.Empty;
        public WidgetLayout Layout = new();
        public bool Hooked;
        public EventHandler? ContainersHandler;
        public bool PendingApply;
        public bool Loading;
        public bool Ready;
        public bool Suppress;
        public List<string> Order = new();

        // السحب
        public bool Pressed;
        public bool Dragging;
        public FrameworkElement? DragContainer;
        public int DragFrom;
        public int DragTo;
        public Point PointerStart;

        // الحركة
        public readonly Dictionary<FrameworkElement, Layer> Layers = new();
        public Effect? DragOriginalEffect;
        public bool Preview;
        public Action<string, bool>? LockListener;
    }

    /// <summary>طبقة تحريك كارت: إزاحة + تكبير، ومفيش لمس لأي transform تاني على العنصر.</summary>
    private sealed class Layer
    {
        public TranslateTransform Translate = new(0, 0);
        public ScaleTransform Scale = new(1, 1);
    }

    // =====================================================================================
    //  الربط
    // =====================================================================================

    private static void OnBoardChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ItemsControl host) return;

        if (string.IsNullOrWhiteSpace(e.NewValue as string))
        {
            if (States.TryGetValue(host, out var old)) Detach(host, old);
            return;
        }

        var state = States.GetValue(host, _ => new BoardState { Host = host });
        state.Key = (string)e.NewValue!;
        Attach(host, state);
    }

    private static void Attach(ItemsControl host, BoardState state)
    {
        if (state.Hooked) return;
        state.Hooked = true;

        host.Loaded += OnHostLoaded;
        host.Unloaded += OnHostUnloaded;
        host.PreviewMouseLeftButtonDown += OnMouseDown;
        host.PreviewMouseMove += OnMouseMove;
        host.PreviewMouseLeftButtonUp += OnMouseUp;
        host.LostMouseCapture += OnLostCapture;
        host.PreviewKeyDown += OnKeyDown;
        host.IsVisibleChanged += OnVisibleChanged;

        // الكروت بتتولّد بعد التحميل (بيانات الرئيسية بتيجي async)، و`host.Items` وقت الربط
        // لسه ItemCollection فاضي — فأي اشتراك عليه بيروح هدر. المولّد هو اللي بيقولنا
        // اللحظة اللي الكروت بقت موجودة فعلًا.
        state.ContainersHandler ??= new EventHandler((sender, _) =>
        {
            if (sender is not ItemContainerGenerator generator) return;
            if (generator.Status != System.Windows.Controls.Primitives.GeneratorStatus.ContainersGenerated) return;
            if (state.PendingApply) return;

            // بعد ما التوليد يخلص، مش وهو شغال — الترتيب بينقل عناصر في المصدر نفسه.
            state.PendingApply = true;
            state.Host.Dispatcher.BeginInvoke(new Action(() =>
            {
                state.PendingApply = false;
                EnsureOrder(state);
            }), DispatcherPriority.Loaded);
        });
        host.ItemContainerGenerator.StatusChanged += state.ContainersHandler;

        if (host.Items is INotifyCollectionChanged notify) notify.CollectionChanged += OnItemsChanged;
        AutomationProperties.SetHelpText(host, "اسحب الكارت لتغيير مكانه، أو Ctrl مع الأسهم من الكيبورد.");

        Hosts.RemoveAll(reference => !reference.TryGetTarget(out _));
        Hosts.Add(new WeakReference<ItemsControl>(host));
    }

    private static void Detach(ItemsControl host, BoardState state)
    {
        host.Loaded -= OnHostLoaded;
        host.Unloaded -= OnHostUnloaded;
        host.PreviewMouseLeftButtonDown -= OnMouseDown;
        host.PreviewMouseMove -= OnMouseMove;
        host.PreviewMouseLeftButtonUp -= OnMouseUp;
        host.LostMouseCapture -= OnLostCapture;
        host.PreviewKeyDown -= OnKeyDown;
        host.IsVisibleChanged -= OnVisibleChanged;
        if (state.ContainersHandler is not null)
            host.ItemContainerGenerator.StatusChanged -= state.ContainersHandler;

        if (host.Items is INotifyCollectionChanged notify) notify.CollectionChanged -= OnItemsChanged;
        state.Hooked = false;
        States.Remove(host);
    }

    private static void OnHostLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not ItemsControl host || !States.TryGetValue(host, out var state)) return;
        TraceAdd($"host-loaded key={state.Key} ready={state.Ready} items={host.Items.Count}");
        if (state.Ready)
        {
            EnsureOrder(state);
            return;
        }

        if (state.Loading) return;
        state.Loading = true;
        _ = LoadLayoutAsync(state);
    }

    private static void OnHostUnloaded(object sender, RoutedEventArgs e)
    {
        if (sender is not ItemsControl host || !States.TryGetValue(host, out var state)) return;
        if (state.Dragging) EndDrag(state, false);
    }

    private static void OnVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is not ItemsControl host || !States.TryGetValue(host, out var state)) return;
        if (host.IsVisible) EnsureOrder(state);
    }

    private static async Task LoadLayoutAsync(BoardState state)
    {
        WidgetLayout layout;
        try
        {
            layout = await WidgetLayouts.Store.LoadAsync(state.Key).ConfigureAwait(true);
        }
        catch (Exception error)
        {
            System.Diagnostics.Debug.WriteLine($"widget board load: {error.Message}");
            TraceAdd($"load-failed {error.GetType().Name}: {error.Message}");
            layout = new WidgetLayout();
        }

        state.Layout = layout ?? new WidgetLayout();
        state.Loading = false;
        state.Ready = true;
        TraceAdd($"load key={state.Key} order=[{string.Join("|", state.Layout.Order)}] "
            + $"default=[{string.Join("|", state.Layout.DefaultOrder)}] locked={state.Layout.Locked}");
        ApplyOrder(state);
        if (state.Host.Items.Count == 0)
        {
            // التحميل خلص قبل ما الكروت تتولد — بنعيد المحاولة بعد ما الشاشة تخلص بناءها.
            state.Host.Dispatcher.BeginInvoke(new Action(() => EnsureOrder(state)), DispatcherPriority.Loaded);
        }
        RaiseLockChanged(state);
    }

    private static void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (sender is not ItemsControl host || !States.TryGetValue(host, out var state)) return;
        if (state.Suppress || !state.Ready) return;

        // إعادة بناء الكروت (Clear + Add) بتيجي على دفعات — بنأجّل الترتيب لآخر الشغل.
        host.Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!state.Ready) return;
            ApplyOrder(state);
        }), DispatcherPriority.Loaded);
    }

    // =====================================================================================
    //  الترتيب والحفظ
    // =====================================================================================

    private static void EnsureOrder(BoardState state)
    {
        if (!state.Ready) return;
        ApplyOrder(state);
    }

    private static void ApplyOrder(BoardState state)
    {
        var host = state.Host;
        if (host.Items.Count == 0)
        {
            TraceAdd("apply-skipped items=0");
            return;
        }

        var natural = NaturalKeys(host);
        if (natural.Count == 0)
        {
            TraceAdd("apply-skipped natural=0");
            return;
        }

        var savedBefore = string.Join("|", state.Layout.Order);

        // مهم: الافتراضي بيتسجّل أول مرة بس. لو المحفوظ موجود، ما يتمسحش —
        // ده اللي كان بيضيّع ترتيب المستخدم بعد إعادة فتح البرنامج.
        if (state.Layout.DefaultOrder.Count == 0)
            state.Layout.DefaultOrder = new List<string>(natural);

        if (!state.Layout.Locked && state.Layout.Order.Count == 0)
            state.Layout.Order = new List<string>(natural);

        var desired = state.Layout.Resolve(natural);
        state.Order = desired;
        var unchanged = desired.SequenceEqual(natural, StringComparer.Ordinal);
        TraceAdd($"apply items={host.Items.Count} natural=[{string.Join("|", natural)}] "
            + $"saved=[{savedBefore}] desired=[{string.Join("|", desired)}] same={unchanged}");
        if (unchanged) return;

        ReorderInstant(state, desired);
    }

    /// <summary>مفاتيح الكروت بترتيب الشاشة الحالي.</summary>
    private static List<string> NaturalKeys(ItemsControl host)
    {
        var keys = new List<string>(host.Items.Count);
        foreach (var item in host.Items) keys.Add(KeyOf(item));
        return keys;
    }

    /// <summary>
    /// مفتاح الكارت: خاصية Key أو Id أو Title النصية، وإلا نص العنصر نفسه.
    /// كروت الرئيسية (KpiCardItem) مالهاش مفتاح، فالعنوان هو الهوية — وهو ثابت في الشاشة.
    /// </summary>
    public static string KeyOf(object? item)
    {
        if (item is null) return string.Empty;
        var type = item.GetType();
        foreach (var name in new[] { "Key", "Id", "Title" })
        {
            var property = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            if (property?.PropertyType != typeof(string)) continue;
            if (property.GetValue(item) is string { Length: > 0 } value) return value;
        }

        return item.ToString() ?? string.Empty;
    }

    private static void ReorderInstant(BoardState state, IReadOnlyList<string> desired)
    {
        var host = state.Host;
        var items = host.Items.Cast<object?>().ToList();
        var ordered = MapToItems(items, desired);
        if (ordered is null)
        {
            TraceAdd("reorder-skipped map-failed");
            return;
        }

        state.Suppress = true;
        var moved = 0;
        try
        {
            for (var target = 0; target < ordered.Count; target++)
            {
                var current = items.IndexOf(ordered[target]);
                if (current < 0 || current == target) continue;
                if (TryMove(host, current, target))
                {
                    items = host.Items.Cast<object?>().ToList();
                    moved++;
                }
            }
        }
        finally
        {
            state.Suppress = false;
        }

        TraceAdd($"reorder-done moved={moved} source={(host.ItemsSource?.GetType().Name ?? "null")} order=[{string.Join("|", NaturalKeys(host))}]");
    }

    private static List<object?>? MapToItems(List<object?> items, IReadOnlyList<string> desired)
    {
        var map = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var item in items) map[KeyOf(item)] = item;

        var ordered = new List<object?>(items.Count);
        foreach (var key in desired)
            if (map.TryGetValue(key, out var item) && !ordered.Contains(item)) ordered.Add(item);

        foreach (var item in items)
            if (!ordered.Contains(item)) ordered.Add(item);

        return ordered.Count == items.Count ? ordered : null;
    }

    /// <summary>نقل عنصر واحد داخل مصدر البيانات — ObservableCollection.Move لو متاح (بيحافظ على الحاوية).</summary>
    private static bool TryMove(ItemsControl host, int from, int to)
    {
        var source = host.ItemsSource;
        if (source is null) return false;

        var move = source.GetType().GetMethod("Move", new[] { typeof(int), typeof(int) });
        if (move is not null)
        {
            try
            {
                move.Invoke(source, new object[] { from, to });
                return true;
            }
            catch (TargetInvocationException)
            {
                return false;
            }
        }

        if (source is not IList list) return false;
        var item = list[from];
        list.RemoveAt(from);
        list.Insert(to, item);
        return true;
    }

    private static void Save(BoardState state)
    {
        var layout = state.Layout.Copy();
        layout.Order = new List<string>(state.Order);
        state.Layout = layout;
        _ = SaveAsync(state.Key, layout);
    }

    private static async Task SaveAsync(string boardKey, WidgetLayout layout)
    {
        try
        {
            await WidgetLayouts.Store.SaveAsync(boardKey, layout).ConfigureAwait(false);
        }
        catch (Exception error)
        {
            System.Diagnostics.Debug.WriteLine($"widget board save: {error.Message}");
        }
    }

    // =====================================================================================
    //  السحب بالماوس
    // =====================================================================================

    private static void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not ItemsControl host || !States.TryGetValue(host, out var state)) return;
        if (state.Layout.Locked || !state.Ready || host.Items.Count < 2) return;

        var container = ContainerAt(host, e.OriginalSource as DependencyObject);
        if (container is null) return;

        state.Pressed = true;
        state.Dragging = false;
        state.DragContainer = container;
        state.DragFrom = IndexOf(host, container);
        state.DragTo = state.DragFrom;
        state.PointerStart = e.GetPosition(host);

        // الكارت بياخد التركيز عشان Ctrl+الأسهم تشتغل عليه بعد كده.
        if (!container.Focusable) container.Focusable = true;
        container.Focus();
    }

    private static void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (sender is not ItemsControl host || !States.TryGetValue(host, out var state)) return;
        if (!state.Pressed || state.DragContainer is null) return;
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            state.Pressed = false;
            return;
        }

        var point = e.GetPosition(host);
        if (!state.Dragging)
        {
            var moved = Math.Abs(point.X - state.PointerStart.X);
            var movedY = Math.Abs(point.Y - state.PointerStart.Y);
            if (moved < SystemParameters.MinimumHorizontalDragDistance &&
                movedY < SystemParameters.MinimumVerticalDragDistance) return;

            StartDrag(state, point);
        }

        UpdateDrag(state, point);
        e.Handled = true;
    }

    private static void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is not ItemsControl host || !States.TryGetValue(host, out var state)) return;
        state.Pressed = false;
        if (state.Dragging) EndDrag(state, true);
    }

    private static void OnLostCapture(object sender, MouseEventArgs e)
    {
        if (sender is not ItemsControl host || !States.TryGetValue(host, out var state)) return;
        if (state.Dragging) EndDrag(state, true);
    }

    private static void StartDrag(BoardState state, Point point)
    {
        var host = state.Host;
        var container = state.DragContainer;
        if (container is null) return;

        var slots = Slots(host);
        if (slots.Count != host.Items.Count) return;
        if (state.DragFrom < 0 || state.DragFrom >= slots.Count) return;

        state.Dragging = true;
        state.DragTo = state.DragFrom;
        state.PointerStart = point;

        var layer = LayerOf(state, container);
        state.DragOriginalEffect = container.Effect;
        container.Effect = new DropShadowEffect
        {
            BlurRadius = 28,
            ShadowDepth = 8,
            Direction = 270,
            Opacity = 0.26,
            Color = Colors.Black
        };
        Panel.SetZIndex(container, 1000);
        container.Cursor = Cursors.SizeAll;
        AnimateScale(layer, LiftScale, ReducedFastMs);
        host.CaptureMouse();
    }

    private static void UpdateDrag(BoardState state, Point point)
    {
        var host = state.Host;
        var container = state.DragContainer;
        if (container is null) return;

        var slots = Slots(host);
        if (slots.Count != host.Items.Count) return;
        var from = state.DragFrom;
        if (from < 0 || from >= slots.Count) return;

        var dx = point.X - state.PointerStart.X;
        var dy = point.Y - state.PointerStart.Y;
        var layer = LayerOf(state, container);
        layer.Translate.X = dx;
        layer.Translate.Y = dy;

        var center = new Point(
            slots[from].X + slots[from].Width / 2 + dx,
            slots[from].Y + slots[from].Height / 2 + dy);
        var target = NearestSlot(slots, center, from);
        if (target == state.DragTo) return;

        state.DragTo = target;
        ShiftOthers(state, slots);
    }

    /// <summary>الكروت التانية بتزحف لمكانها الجديد بسبرينج — مش بتنط.</summary>
    private static void ShiftOthers(BoardState state, List<Rect> slots)
    {
        var host = state.Host;
        var from = state.DragFrom;
        var to = state.DragTo;
        var animated = 0;

        for (var i = 0; i < slots.Count && animated < MaxAnimated; i++)
        {
            if (i == from) continue;
            if (ContainerAt(host, i) is not { } container) continue;
            if (ReferenceEquals(container, state.DragContainer)) continue;

            var newIndex = Shift(i, from, to);
            if (newIndex < 0 || newIndex >= slots.Count || newIndex == i) continue;

            var layer = LayerOf(state, container);
            AnimateSpring(layer.Translate, TranslateTransform.XProperty, slots[newIndex].X - slots[i].X);
            AnimateSpring(layer.Translate, TranslateTransform.YProperty, slots[newIndex].Y - slots[i].Y);
            animated++;
        }
    }

    private static void EndDrag(BoardState state, bool commit)
    {
        var host = state.Host;
        var container = state.DragContainer;
        var from = state.DragFrom;
        var to = state.DragTo;

        state.Dragging = false;
        state.Pressed = false;
        state.DragContainer = null;

        if (host.IsMouseCaptured) host.ReleaseMouseCapture();

        if (container is not null)
        {
            container.Effect = state.DragOriginalEffect;
            container.Cursor = null;
            Panel.SetZIndex(container, 0);
            AnimateScale(LayerOf(state, container), 1, ReducedFastMs);
        }

        if (!commit || container is null || from == to)
        {
            SettleOthers(state, container);
            return;
        }

        MoveItem(host, from, to);
    }

    /// <summary>أي كارت اتزحف في نص السحب وبعدين العملية اتلغت بيرجع لمكانه.</summary>
    private static void SettleOthers(BoardState state, FrameworkElement? except)
    {
        var host = state.Host;
        for (var i = 0; i < host.Items.Count; i++)
        {
            if (ContainerAt(host, i) is not { } container) continue;
            if (ReferenceEquals(container, except)) continue;
            if (!state.Layers.TryGetValue(container, out var layer)) continue;

            AnimateSpring(layer.Translate, TranslateTransform.XProperty, 0);
            AnimateSpring(layer.Translate, TranslateTransform.YProperty, 0);
        }
    }

    // =====================================================================================
    //  الكيبورد: Ctrl + الأسهم
    // =====================================================================================

    private static void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not ItemsControl host || !States.TryGetValue(host, out var state)) return;
        if (state.Layout.Locked || !state.Ready) return;
        if ((Keyboard.Modifiers & ModifierKeys.Control) != ModifierKeys.Control) return;

        var container = ContainerAt(host, Keyboard.FocusedElement as DependencyObject);
        if (container is null) return;

        var index = IndexOf(host, container);
        if (index < 0) return;

        var count = host.Items.Count;
        var columns = Columns(host);
        var target = e.Key switch
        {
            // الشاشة عربية: الكارت الأول على اليمين، فالسهم الشمال بيمشي لفوق في الترتيب.
            Key.Left => index + 1,
            Key.Right => index - 1,
            Key.Up => index - columns,
            Key.Down => index + columns,
            Key.Home => 0,
            Key.End => count - 1,
            _ => -1
        };

        if (target < 0 || target >= count || target == index) return;
        if (!MoveItem(host, index, target)) return;

        e.Handled = true;
        host.Dispatcher.BeginInvoke(new Action(() =>
        {
            if (ContainerAt(host, target) is { } moved) moved.Focus();
        }), DispatcherPriority.Loaded);
    }

    // =====================================================================================
    //  الواجهة العامة (بتستخدمها الاختبارات وزر القفل)
    // =====================================================================================

    /// <summary>بينقل كارت من مكان لمكان بالحركة نفسها اللي السحب بيستخدمها، ويحفظ الترتيب.</summary>
    public static bool MoveItem(ItemsControl host, int from, int to)
    {
        if (!States.TryGetValue(host, out var state)) return false;

        var count = host.Items.Count;
        if (count < 2 || from < 0 || to < 0 || from >= count || to >= count || from == to) return false;
        if (state.Layout.Locked) return false;

        var before = CaptureVisuals(state);
        if (!TryMove(host, from, to)) return false;

        state.Order = NaturalKeys(host);
        Save(state);
        AnimateSettle(state, before);
        return true;
    }

    /// <summary>
    /// القفل: الواجهة بترجع للترتيب الافتراضي، والترتيب المحفوظ بيفضل في الإعدادات
    /// زي ما هو — الفتح بيرجّعه تاني.
    /// </summary>
    public static void SetLocked(ItemsControl host, bool locked)
    {
        if (!States.TryGetValue(host, out var state)) return;
        if (state.Layout.Locked == locked) return;

        state.Layout.Locked = locked;
        ApplyOrder(state);

        // مهم: بنحفظ الحالة بس. لو قفلنا والعرض رجع للافتراضي، الترتيب المحفوظ ما يتمسحش.
        var layout = state.Layout.Copy();
        if (!locked) layout.Order = new List<string>(state.Order);
        state.Layout = layout;
        _ = SaveAsync(state.Key, layout);
        RaiseLockChanged(state);
    }

    public static bool IsLocked(ItemsControl host) =>
        States.TryGetValue(host, out var state) && state.Layout.Locked;

    /// <summary>بيدوّر على لوحة بالمفتاح ويقلب قفلها. بيرجّع الحالة الجديدة.</summary>
    public static bool ToggleLocked(string boardKey)
    {
        var host = HostsFor(boardKey).FirstOrDefault();
        if (host is null || !States.TryGetValue(host, out var state)) return false;

        SetLocked(host, !state.Layout.Locked);
        return state.Layout.Locked;
    }

    public static bool IsBoardLocked(string boardKey)
    {
        foreach (var host in HostsFor(boardKey))
            if (States.TryGetValue(host, out var state)) return state.Layout.Locked;
        return false;
    }

    private static IEnumerable<ItemsControl> HostsFor(string boardKey)
    {
        Hosts.RemoveAll(reference => !reference.TryGetTarget(out _));
        var found = new List<ItemsControl>();
        foreach (var reference in Hosts)
        {
            if (!reference.TryGetTarget(out var host)) continue;
            if (string.Equals(GetBoard(host), boardKey, StringComparison.Ordinal)) found.Add(host);
        }

        return found;
    }

    private static void RaiseLockChanged(BoardState state) => LockChanged?.Invoke(state.Key, state.Layout.Locked);

    // =====================================================================================
    //  الهندسة: مكان كل كارت ومكانه الجديد
    // =====================================================================================

    private static FrameworkElement? ContainerAt(ItemsControl host, int index) =>
        index >= 0 && index < host.Items.Count
            ? host.ItemContainerGenerator.ContainerFromIndex(index) as FrameworkElement
            : null;

    private static FrameworkElement? ContainerAt(ItemsControl host, DependencyObject? source)
    {
        DependencyObject? child = null;
        var current = source;
        var guard = 0;

        while (current is not null && !ReferenceEquals(current, host) && guard++ < 64)
        {
            child = current;
            current = current is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }

        return current is null ? null : child as FrameworkElement;
    }

    private static int IndexOf(ItemsControl host, FrameworkElement container)
    {
        var index = host.ItemContainerGenerator.IndexFromContainer(container);
        return index;
    }

    private static Rect RectOf(ItemsControl host, FrameworkElement container)
    {
        try
        {
            var origin = container.TransformToAncestor(host).Transform(new Point(0, 0));
            var size = container.RenderSize;
            if (size.Width < 1 || size.Height < 1) return Rect.Empty;
            return new Rect(origin, size);
        }
        catch (InvalidOperationException)
        {
            return Rect.Empty;
        }
    }

    private static List<Rect> Slots(ItemsControl host)
    {
        var slots = new List<Rect>(host.Items.Count);
        for (var i = 0; i < host.Items.Count; i++)
        {
            if (ContainerAt(host, i) is not { } container) return new List<Rect>();
            var rect = RectOf(host, container);
            if (rect.IsEmpty) return new List<Rect>();
            slots.Add(rect);
        }

        return slots;
    }

    private static int Columns(ItemsControl host)
    {
        var slots = Slots(host);
        if (slots.Count == 0) return 1;

        var row = slots[0].Y;
        var count = 0;
        foreach (var slot in slots)
            if (Math.Abs(slot.Y - row) < 1) count++;

        return Math.Max(1, count);
    }

    private static int NearestSlot(List<Rect> slots, Point point, int fallback)
    {
        var best = fallback;
        var bestDistance = double.MaxValue;

        for (var i = 0; i < slots.Count; i++)
        {
            var centerX = slots[i].X + slots[i].Width / 2;
            var centerY = slots[i].Y + slots[i].Height / 2;
            var dx = centerX - point.X;
            var dy = centerY - point.Y;
            var distance = dx * dx + dy * dy;
            if (distance >= bestDistance) continue;

            bestDistance = distance;
            best = i;
        }

        return best;
    }

    private static int Shift(int index, int from, int to)
    {
        if (index == from) return to;
        if (from < to) return index > from && index <= to ? index - 1 : index;
        return index >= to && index < from ? index + 1 : index;
    }

    // =====================================================================================
    //  سحب برمجي (للقطات/الفحص): نفس مسار السحب الحقيقي من غير ماوس
    // =====================================================================================

    /// <summary>
    /// داخلي (مش جزء من واجهة البرنامج): أداة اللقطات بس هي اللي بتستدعيه عن طريق InternalsVisibleTo.
    /// بيحط الكارت في وضع «مرفوع» جوّه خانة تانية بنسبة تقدّم معيّنة (0 = لسه مكانه، 1 = الخانة الجديدة)،
    /// وبيزحف باقي الكروت لمكانها — نفس مسار السحب بالماوس بالظبط. بيرجّع false لو اللوحة مش جاهزة.
    /// </summary>
    internal static bool PreviewDrag(ItemsControl host, int from, int to, double progress)
    {
        if (!States.TryGetValue(host, out var state)) return false;
        if (!state.Ready || state.Layout.Locked) return false;
        if (from < 0 || to < 0 || from >= host.Items.Count || to >= host.Items.Count || from == to) return false;

        var slots = Slots(host);
        if (slots.Count != host.Items.Count) return false;
        if (ContainerAt(host, from) is not { } container) return false;

        state.Preview = true;
        state.Dragging = true;
        state.DragContainer = container;
        state.DragFrom = from;
        state.DragTo = to;

        var layer = LayerOf(state, container);
        state.DragOriginalEffect = container.Effect;
        container.Effect = new DropShadowEffect
        {
            BlurRadius = 28,
            ShadowDepth = 8,
            Direction = 270,
            Opacity = 0.26,
            Color = Colors.Black
        };
        Panel.SetZIndex(container, 1000);

        layer.Scale.ScaleX = LiftScale;
        layer.Scale.ScaleY = LiftScale;
        var ratio = Math.Clamp(progress, 0, 1);
        layer.Translate.X = (slots[to].X - slots[from].X) * ratio;
        layer.Translate.Y = (slots[to].Y - slots[from].Y) * ratio;

        // باقي الكروت بتزحف لمكانها الجديد فورًا في اللقطة (مفيش سبرينج في صورة ثابتة).
        var animated = 0;
        for (var i = 0; i < slots.Count && animated < MaxAnimated; i++)
        {
            if (i == from) continue;
            if (ContainerAt(host, i) is not { } other) continue;
            var newIndex = Shift(i, from, to);
            if (newIndex == i) continue;
            var otherLayer = LayerOf(state, other);
            otherLayer.Translate.X = slots[newIndex].X - slots[i].X;
            otherLayer.Translate.Y = slots[newIndex].Y - slots[i].Y;
            animated++;
        }

        return true;
    }

    /// <summary>بيسيب الكارت في مكانه الجديد ويحفظ الترتيب (نفس اللي بيحصل لما المستخدم يرفع إيده).</summary>
    internal static bool CommitPreviewDrag(ItemsControl host)
    {
        if (!States.TryGetValue(host, out var state)) return false;
        if (!state.Preview) return false;

        var from = state.DragFrom;
        var to = state.DragTo;
        var container = state.DragContainer;

        state.Preview = false;
        state.Dragging = false;
        state.DragContainer = null;

        if (container is not null)
        {
            container.Effect = state.DragOriginalEffect;
            Panel.SetZIndex(container, 0);
            if (state.Layers.TryGetValue(container, out var layer))
            {
                layer.Scale.ScaleX = 1;
                layer.Scale.ScaleY = 1;
                layer.Translate.X = 0;
                layer.Translate.Y = 0;
            }
        }

        foreach (var entry in state.Layers) entry.Value.Translate.X = 0;
        foreach (var entry in state.Layers) entry.Value.Translate.Y = 0;

        return MoveItem(host, from, to);
    }

    // =====================================================================================
    //  الحركة: سبرينج 520/38، والرجوع لمدد v6 لو الحركة مقفولة أو الجهاز بطيء
    // =====================================================================================

    private sealed class Motion
    {
        public Animatable Target = null!;
        public DependencyProperty Property = null!;
        public double From;
        public double To;
        public double Value;
        public double Velocity;
        public double Elapsed;
        public double DurationMs;
        public Action? Done;
    }

    private static readonly List<Motion> Motions = new();
    private static readonly System.Diagnostics.Stopwatch Clock = new();
    private static double _lastFrameMs;
    private static double _frameTotalMs;
    private static int _frameCount;
    private static bool _ticking;
    private static bool? _slowDevice;

    /// <summary>الجهاز بطيء = متوسط الإطار فوق ٣٤ms في أول ٩٠ إطار (٦٠fps = ١٦٫٧ms).</summary>
    public static bool SlowDevice => _slowDevice ?? false;

    /// <summary>سبرينج ولا مدد v6؟ لو «تقليل الحركة» مفعّل في ويندوز أو الجهاز بطيء: مدد v6.</summary>
    public static bool SpringMotion => ThemeService.AnimationsEnabled && !SlowDevice;

    private static Layer LayerOf(BoardState state, FrameworkElement container)
    {
        if (state.Layers.TryGetValue(container, out var layer)) return layer;

        layer = new Layer();
        var group = new TransformGroup();
        group.Children.Add(layer.Scale);
        group.Children.Add(layer.Translate);
        container.RenderTransformOrigin = new Point(0.5, 0.5);
        container.RenderTransform = group;
        state.Layers[container] = layer;
        return layer;
    }

    private static void AnimateSpring(TranslateTransform translate, DependencyProperty property, double to, int reducedMs = ReducedBaseMs)
    {
        var duration = SpringMotion ? 0 : reducedMs;
        Start(translate, property, to, duration);
    }

    private static void AnimateScale(Layer layer, double to, int reducedMs)
    {
        var duration = SpringMotion ? 0 : reducedMs;
        Start(layer.Scale, ScaleTransform.ScaleXProperty, to, duration);
        Start(layer.Scale, ScaleTransform.ScaleYProperty, to, duration);
    }

    private static void Start(Animatable target, DependencyProperty property, double to, double durationMs)
    {
        for (var i = Motions.Count - 1; i >= 0; i--)
        {
            var existing = Motions[i];
            if (ReferenceEquals(existing.Target, target) && existing.Property == property) Motions.RemoveAt(i);
        }

        var from = target.GetValue(property) is double current ? current : 0;
        if (Math.Abs(from - to) < 0.01 && durationMs <= 0) return;

        if (!ThemeService.AnimationsEnabled)
        {
            target.SetValue(property, to);
            return;
        }

        Motions.Add(new Motion
        {
            Target = target,
            Property = property,
            From = from,
            To = to,
            Value = from,
            DurationMs = durationMs
        });

        EnsureTicker();
    }

    private static void EnsureTicker()
    {
        if (_ticking) return;
        _ticking = true;
        Clock.Restart();
        _lastFrameMs = 0;
        CompositionTarget.Rendering += OnFrame;
    }

    private static void OnFrame(object? sender, EventArgs e)
    {
        var now = Clock.Elapsed.TotalMilliseconds;
        var dt = Math.Clamp(now - _lastFrameMs, 1, 48);
        _lastFrameMs = now;
        Sample(dt);

        var finished = new List<Action>();
        for (var i = Motions.Count - 1; i >= 0; i--)
        {
            var motion = Motions[i];
            if (Step(motion, dt)) continue;
            Motions.RemoveAt(i);
            if (motion.Done is not null) finished.Add(motion.Done);
        }

        foreach (var done in finished) done();

        if (Motions.Count > 0) return;
        CompositionTarget.Rendering -= OnFrame;
        _ticking = false;
        Clock.Stop();
    }

    private static void Sample(double dt)
    {
        if (_slowDevice is not null || _frameCount >= 90) return;

        _frameTotalMs += dt;
        _frameCount++;
        if (_frameCount < 90) return;

        _slowDevice = _frameTotalMs / _frameCount > 34;
    }

    private static bool Step(Motion motion, double dt)
    {
        if (motion.DurationMs > 0)
        {
            motion.Elapsed += dt;
            var progress = Math.Min(1, motion.Elapsed / motion.DurationMs);
            var eased = 1 - Math.Pow(1 - progress, 3);
            motion.Value = motion.From + (motion.To - motion.From) * eased;
            motion.Target.SetValue(motion.Property, motion.Value);
            return progress < 1;
        }

        // سبرينج بنفس أرقام الورقة، بخطوات صغيرة عشان يبقى ثابت مهما كان الإطار.
        var seconds = Math.Min(dt, 32) / 1000.0;
        var steps = Math.Max(1, (int)Math.Ceiling(seconds / 0.004));
        var h = seconds / steps;

        for (var i = 0; i < steps; i++)
        {
            var accel = (-SpringStiffness * (motion.Value - motion.To) - SpringDamping * motion.Velocity) / SpringMass;
            motion.Velocity += accel * h;
            motion.Value += motion.Velocity * h;
        }

        // سبرينج A من غير تجاوز: بنوقف عند الهدف بالظبط.
        var overshoot = motion.From <= motion.To
            ? motion.Value > motion.To
            : motion.Value < motion.To;
        if (overshoot)
        {
            motion.Value = motion.To;
            motion.Velocity = 0;
        }

        motion.Target.SetValue(motion.Property, motion.Value);
        return Math.Abs(motion.Value - motion.To) > 0.25 || Math.Abs(motion.Velocity) > 2;
    }

    // =====================================================================================
    //  تسوية الحركة بعد النقل (FLIP): كل كارت بيبدأ من مكانه القديم ويزحف لمكانه الجديد
    // =====================================================================================

    private static List<(object Item, Point From)> CaptureVisuals(BoardState state)
    {
        var host = state.Host;
        var visuals = new List<(object, Point)>(host.Items.Count);

        for (var i = 0; i < host.Items.Count; i++)
        {
            if (ContainerAt(host, i) is not { } container) continue;
            var rect = RectOf(host, container);
            if (rect.IsEmpty) continue;

            var translate = state.Layers.TryGetValue(container, out var layer) ? layer.Translate : null;
            var offsetX = translate?.X ?? 0;
            var offsetY = translate?.Y ?? 0;
            visuals.Add((host.Items[i]!, new Point(rect.X + offsetX, rect.Y + offsetY)));
        }

        return visuals;
    }

    private static void AnimateSettle(BoardState state, List<(object Item, Point From)> before)
    {
        if (before.Count == 0) return;

        var host = state.Host;
        host.UpdateLayout();

        for (var i = 0; i < host.Items.Count; i++)
        {
            if (ContainerAt(host, i) is not { } container) continue;
            var item = host.Items[i];
            if (item is null) continue;

            var match = before.FirstOrDefault(entry => ReferenceEquals(entry.Item, item));
            if (match.Item is null) continue;

            var rect = RectOf(host, container);
            if (rect.IsEmpty) continue;

            var layer = LayerOf(state, container);
            layer.Translate.X = match.From.X - rect.X;
            layer.Translate.Y = match.From.Y - rect.Y;
            AnimateSpring(layer.Translate, TranslateTransform.XProperty, 0);
            AnimateSpring(layer.Translate, TranslateTransform.YProperty, 0);
        }
    }
}
