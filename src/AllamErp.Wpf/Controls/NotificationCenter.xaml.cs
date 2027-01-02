using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace AllamErp.Wpf.Controls;

/// <summary>
/// مركز التنبيهات: بيجمّع الإشعارات اللي بتيجي في نفس اللحظة بدل ما تاخد مكان بعضها.
/// بيوري ٣ كروت على الأكثر — الرابع بيقفل الأقدم عشان الستاك مايكبرش ويغطي الشاشة.
/// كل كارت بيدخل بسبرينج وبيقعد وقته وبيختفي، أو المستخدم بيأجّله ٥ دقايق أو بيقفله.
/// </summary>
public partial class NotificationCenter : UserControl
{
    /// <summary>
    /// أقصى كروت ظاهرة في اللحظة: ٣. الشاشة مش لوحة إعلانات، وأي زيادة بتغطي أزرار
    /// الشاشة اللي تحتها — فالأقدم بيقفل لوحده والأحدث بياخد مكانه.
    /// </summary>
    public const int MaxVisible = 3;

    private static readonly TimeSpan SnoozeFor = TimeSpan.FromMinutes(5);

    private readonly ObservableCollection<NotificationItem> _visible = new();
    private readonly Queue<NotificationItem> _pending = new();
    private readonly List<NotificationItem> _deferred = new();
    private readonly HashSet<NotificationItem> _closing = new();
    private readonly DispatcherTimer _sweep = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _demoSeeded;

    public NotificationCenter()
    {
        InitializeComponent();
        ItemsHost.ItemsSource = _visible;
        StackScroll.ScrollChanged += (_, _) => Reflow();
        // الشل بيسيب مساحة تحت المحتوى بقدر ارتفاع الستاك عشان مفيش زرار يفضل تحته.
        _visible.CollectionChanged += (_, _) =>
        {
            NotifyHeight();
            // الأحدث تحت: لازم يفضل باين بعد ما الستاك يتقصّ.
            Dispatcher.BeginInvoke(new Action(() =>
            {
                StackScroll.ScrollToEnd();
                Reflow();
            }), DispatcherPriority.Loaded);
        };
        ItemsHost.SizeChanged += (_, _) => Reflow();
        _sweep.Tick += (_, _) => Sweep(DateTimeOffset.Now);
        Loaded += (_, _) => SeedDemoIfAsked();
        Unloaded += (_, _) => _sweep.Stop();
    }

    internal IReadOnlyList<NotificationItem> Visible => _visible;

    internal IReadOnlyList<NotificationItem> Deferred => _deferred;

    /// <summary>التنبيهات اللي مستنية مكان — بتظهر بالدور، مش بتترمي.</summary>
    internal IReadOnlyCollection<NotificationItem> Pending => _pending;

    public int Count => _visible.Count;

    /// <summary>ارتفاع الستاك الحقيقي بعد الليّوت — الشل بيستخدمه يوسّع المساحة تحته.</summary>
    public event EventHandler<double>? StackHeightChanged;

    private double _maxStackHeight = double.PositiveInfinity;

    /// <summary>
    /// سقف ارتفاع الستاك اللي الشل بيحدده من حجم النافذة (٢٥٪). الستاك بيسكرول جوه السقف
    /// ده، فكل التنبيهات بتفضل موجودة والمحتوى اللي تحتها مش بيتغطى.
    /// </summary>
    public double MaxStackHeight
    {
        get => _maxStackHeight;
        set
        {
            _maxStackHeight = value;
            ApplyStackCap();
        }
    }

    private void ApplyStackCap()
    {
        StackScroll.MaxHeight = _maxStackHeight > 0d && !double.IsInfinity(_maxStackHeight)
            ? _maxStackHeight
            : double.PositiveInfinity;
        Reflow();
    }

    /// <summary>مسافة الكارت اللي تحت (Margin="0,0,0,8" في القالب).</summary>
    private const double CardGap = 8d;

    /// <summary>مساحة العدّاد «+N تنبيه كمان» + المسافة بينه وبين أول كارت.</summary>
    private const double CounterReserve = 30d;

    private int _hiddenCount;
    private bool _reflowing;

    /// <summary>
    /// بيرتّب الستاك جوه السقف اللي الشل حدده: الكروت اللي مش بتدخل بتتقفل مؤقتًا بدل ما
    /// تتقصّ نصّها، والعدّاد فوق بيقول كام واحد مستخبي.
    ///
    /// العيب اللي كان قبل كده: السقف ٢٢٠px و٣ كروت ≈ ٢٨٥px، فالـScrollViewer كان بيسكرول
    /// لآخر الستاك (ScrollToEnd) عشان الأحدث يفضل باين — والنتيجة إن الأقدم كان بيتقصّ من
    /// فوقه: من غير عنوان، من غير ✕، من غير ⏱، ويفضل منه زر الإجراء بس. كارت ناقص أسوأ من
    /// كارت مخفي: المستخدم مش عارف هو بيقفل إيه ولا إيه اللي ناقص.
    ///
    /// الأولوية للأحدث، والأقدم هو اللي بيتخبّى، ومفيش سكرول: كل الظاهر كارت كامل.
    /// </summary>
    private void Reflow()
    {
        if (MoreHint is null || MoreText is null || _reflowing) return;

        _reflowing = true;
        try
        {
            var cards = new List<(FrameworkElement Card, double Height)>();
            foreach (var item in _visible)
            {
                if (ItemsHost.ItemContainerGenerator.ContainerFromItem(item) is not FrameworkElement card) continue;
                if (card.ActualHeight <= 0d) continue;
                cards.Add((card, card.ActualHeight));
            }

            var budget = _maxStackHeight;
            var capped = budget > 0d && !double.IsInfinity(budget);

            var hidden = 0;
            if (capped && cards.Count > 0)
            {
                hidden = CountHidden(cards, budget);
                // العدّاد نفسه جزء من نفس الستاك: لو هيظهر، مساحته بتتحسب قبل الكروت.
                if (hidden > 0) hidden = CountHidden(cards, budget - CounterReserve);
            }

            for (var index = 0; index < cards.Count; index++)
            {
                var wanted = index >= hidden ? Visibility.Visible : Visibility.Collapsed;
                if (cards[index].Card.Visibility != wanted) cards[index].Card.Visibility = wanted;
            }

            _hiddenCount = hidden;
            MoreText.Text = hidden > 0 ? $"+{hidden} تنبيه كمان" : string.Empty;
            MoreHint.Visibility = hidden > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        finally
        {
            _reflowing = false;
        }
    }

    /// <summary>كام كارت (من الأحدث لفوق) مش بيدخل في المساحة المتاحة.</summary>
    private static int CountHidden(List<(FrameworkElement Card, double Height)> cards, double budget)
    {
        var used = 0d;
        var shown = 0;
        for (var index = cards.Count - 1; index >= 0; index--)
        {
            if (used + cards[index].Height > budget) break;
            used += cards[index].Height + CardGap;
            shown++;
        }

        return cards.Count - shown;
    }

    private double _lastHeight;

    /// <summary>تنبيه بسيط بسطر واحد.</summary>
    public void Push(string message, NotificationKind kind = NotificationKind.Info, string? title = null,
        string? key = null, string? actionLabel = null, Action? action = null) =>
        Push(new NotificationItem(message, kind, title, key, actionLabel, action));

    /// <summary>
    /// إضافة تنبيه: نفس المفتاح بيحدّث الكارت الموجود (مش كارت تاني).
    /// ولو الستاك مليان (٣ كروت)، الأقدم بيقفل فورًا والأحدث بياخد مكانه —
    /// مفيش طابور انتظار: الكارت اللي اتقفل مش بيرجع لوحده.
    /// </summary>
    public void Push(NotificationItem item)
    {
        if (item is null) return;

        if (item.Key.Length > 0)
        {
            for (var index = 0; index < _visible.Count; index++)
            {
                if (_visible[index].Key != item.Key) continue;
                _closing.Remove(_visible[index]);
                _visible[index] = item;
                EnsureSweep();
                return;
            }
        }

        // الستاك مابيعديش ٣ في اللحظة — بس التنبيه الرابع مايتقتلش: بيستنى في الطابور
        // ويطلع أول ما مكان يفضى. قبل كده كان الأقدم بيتشال فورًا، والتنبيه ده كان
        // بيتولّد ويتمرمى من غير ما حد يشوفه.
        if (_visible.Count >= MaxVisible)
        {
            _pending.Enqueue(item);
            return;
        }

        Show(item);
    }

    /// <summary>قفل تنبيه: تلاشي ٩٠ms وبعدها بيتشال من القايمة.</summary>
    public void Dismiss(NotificationItem item)
    {
        if (item is null) return;
        if (!_closing.Add(item)) return;

        _deferred.Remove(item);

        var container = ItemsHost.ItemContainerGenerator.ContainerFromItem(item) as FrameworkElement;
        if (container is null)
        {
            Remove(item);
            return;
        }

        NotificationMotion.Exit(container, () => Remove(item));
    }

    /// <summary>تأجيل: يقفل التنبيه ويرجّعه بعد ٥ دقايق (لو لسه الشاشة مفتوحة).</summary>
    public void Snooze(NotificationItem item)
    {
        if (item is null) return;
        if (!_visible.Remove(item)) return;

        item.ExpiresAt = DateTimeOffset.Now + SnoozeFor;
        _deferred.Add(item);
        EnsureSweep();
    }

    /// <summary>
    /// المشط: بيشيل اللي وقته خلص، ويرجّع اللي اتأجّل. بيتنادى من مؤقت ثانية،
    /// والاختبارات بتناديه بوقت مزيف عشان تشوف نفس القرار.
    /// </summary>
    internal void Sweep(DateTimeOffset now)
    {
        for (var index = _visible.Count - 1; index >= 0; index--)
        {
            var item = _visible[index];
            if (_closing.Contains(item)) continue;
            if (item.ExpiresAt > now) continue;
            Dismiss(item);
        }

        for (var index = _deferred.Count - 1; index >= 0; index--)
        {
            var item = _deferred[index];
            if (item.ExpiresAt > now) continue;
            _deferred.RemoveAt(index);
            Push(item);
        }

        if (_visible.Count == 0 && _deferred.Count == 0) _sweep.Stop();
    }

    private void Show(NotificationItem item)
    {
        _deferred.Remove(item);
        _visible.Add(item);
        EnsureSweep();
    }

    private void Remove(NotificationItem item)
    {
        _closing.Remove(item);
        _visible.Remove(item);
        DrainPending();
        if (_visible.Count == 0 && _deferred.Count == 0) _sweep.Stop();
    }

    /// <summary>بيملا المكان الفاضي من الطابور، وبيدّي التنبيه عمرًا كاملًا من لحظة ظهوره.</summary>
    private void DrainPending()
    {
        while (_visible.Count < MaxVisible && _pending.Count > 0)
        {
            var next = _pending.Dequeue();
            next.Restart();
            Show(next);
        }
    }

    /// <summary>بيقرا الطول بعد ما الليّوت يخلص ويبلّغ الشل لو اتغيّر.</summary>
    private void NotifyHeight() =>
        Dispatcher.BeginInvoke(new Action(() =>
        {
            var height = ItemsHost.ActualHeight;

            // الحجز تحت المحتوى ثابت (LayoutBudget.NotificationReserveHeight)، فالرقم ده
            // بقى معناه «فيه تنبيهات ولا لأ» مش «قد إيه ارتفاعها». لما فيه كروت مخفية
            // بنبلّغ السقف كامل عشان الحجز يفضل ثابت والعدّاد ياخد مكانه.
            if (_visible.Count == 0)
            {
                // الستاك فضي: الحجز لازم يرجع صفر. من غير السطر ده الارتفاع المبلَّغ بيفضل
                // على السقف بعد ما آخر كارت يتقفل، والمحتوى يفضل مرفوع على الفاضي.
                height = 0d;
            }
            else if (_hiddenCount > 0 && _maxStackHeight > 0d && !double.IsInfinity(_maxStackHeight))
            {
                height = Math.Max(height, _maxStackHeight);
            }

            if (Math.Abs(height - _lastHeight) < 0.5) return;
            _lastHeight = height;
            StackHeightChanged?.Invoke(this, height);
        }), DispatcherPriority.Loaded);

    private void EnsureSweep()
    {
        if (_visible.Count > 0 || _deferred.Count > 0) _sweep.Start();
    }

    private void OnCardLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement card) return;

        NotificationMotion.Enter(card);

        // زر الإجراء بيدخل بسبرينج B (تجاوز ٤٪) — الأزرار بس.
        if (FindByName(card, "ActionHost") is { } action) NotificationMotion.ButtonIn(action, 8d);
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is { } item) Dismiss(item);
    }

    private void OnSnoozeClick(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is { } item) Snooze(item);
    }

    private void OnActionClick(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is not { } item) return;

        var action = item.Action;
        Dismiss(item);
        action?.Invoke();
    }

    private static NotificationItem? ItemOf(object sender) =>
        sender is FrameworkElement element ? element.DataContext as NotificationItem : null;

    private static FrameworkElement? FindByName(DependencyObject root, string name)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var index = 0; index < count; index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is FrameworkElement element && element.Name == name) return element;

            var nested = FindByName(child, name);
            if (nested is not null) return nested;
        }

        return null;
    }

    /// <summary>
    /// لقطات المراجعة بس: لما بيئة التصوير تطلب تنبيهات تجريبية، بنحط ٣ تنبيهات
    /// عشان الشكل يبان في الصورة. التطبيق العادي مش بيشوفها (المتغير مش موجود).
    /// </summary>
    private void SeedDemoIfAsked()
    {
        if (_demoSeeded) return;
        if (!string.Equals(Environment.GetEnvironmentVariable("ALLAM_UI_NOTIFY_DEMO"), "1", StringComparison.Ordinal))
            return;

        _demoSeeded = true;
        var life = TimeSpan.FromMinutes(5);

        Push(new NotificationItem("اتحفظ أمر التشغيل SILK-1042 واتحوّل للمخزن.", NotificationKind.Success,
            "تم الحفظ", "demo.saved", lifetime: life));
        Push(new NotificationItem("فاتورة 2026/318 عدّت ميعاد التحصيل بـ 3 أيام.", NotificationKind.Warning,
            "تحصيل متأخر", "demo.late", "افتح الفاتورة", () => { }, life));
        Push(new NotificationItem("النسخة الاحتياطية اليومية خلصت الساعة 02:00.", NotificationKind.Info,
            "نسخة احتياطية", "demo.backup", lifetime: life));
    }
}
