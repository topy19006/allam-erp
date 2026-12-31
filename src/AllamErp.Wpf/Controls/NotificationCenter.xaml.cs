using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace AllamErp.Wpf.Controls;

/// <summary>
/// مركز التنبيهات: بيجمّع الإشعارات اللي بتيجي في نفس اللحظة بدل ما تاخد مكان بعضها،
/// بيوري ٤ كروت على الأكثر وبيقفل الباقي في طابور، وكل كارت بيدخل بسبرينج وبيقعد وقته
/// وبيختفي — أو المستخدم بيأجّله ٥ دقايق أو بيقفله.
/// </summary>
public partial class NotificationCenter : UserControl
{
    /// <summary>أقصى كروت ظاهرة في اللحظة — زيادة عنها بتقلل اللي بيتحرك في نفس الفريم.</summary>
    public const int MaxVisible = 4;

    private const int MaxPending = 12;

    private static readonly TimeSpan SnoozeFor = TimeSpan.FromMinutes(5);

    private readonly ObservableCollection<NotificationItem> _visible = new();
    private readonly List<NotificationItem> _pending = new();
    private readonly List<NotificationItem> _deferred = new();
    private readonly HashSet<NotificationItem> _closing = new();
    private readonly DispatcherTimer _sweep = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _demoSeeded;

    public NotificationCenter()
    {
        InitializeComponent();
        ItemsHost.ItemsSource = _visible;
        _sweep.Tick += (_, _) => Sweep(DateTimeOffset.Now);
        Loaded += (_, _) => SeedDemoIfAsked();
        Unloaded += (_, _) => _sweep.Stop();
    }

    internal IReadOnlyList<NotificationItem> Visible => _visible;

    internal IReadOnlyList<NotificationItem> Pending => _pending;

    internal IReadOnlyList<NotificationItem> Deferred => _deferred;

    public int Count => _visible.Count;

    /// <summary>تنبيه بسيط بسطر واحد.</summary>
    public void Push(string message, NotificationKind kind = NotificationKind.Info, string? title = null,
        string? key = null, string? actionLabel = null, Action? action = null) =>
        Push(new NotificationItem(message, kind, title, key, actionLabel, action));

    /// <summary>
    /// إضافة تنبيه: نفس المفتاح بحدّث الكارت الموجود (مش كارت تاني)،
    /// ولو الشاشة مليانة بيروح طابور ويطلع أول ما يفضى مكان.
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

        if (_visible.Count >= MaxVisible)
        {
            Queue(item);
            return;
        }

        Show(item);
    }

    /// <summary>قفل تنبيه: تلاشي ٩٠ms وبعدها بيتشال من القايمة.</summary>
    public void Dismiss(NotificationItem item)
    {
        if (item is null) return;
        if (!_closing.Add(item)) return;

        _pending.Remove(item);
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
        Promote();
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
        Promote();
        if (_visible.Count == 0 && _deferred.Count == 0) _sweep.Stop();
    }

    private void Promote()
    {
        while (_visible.Count < MaxVisible && _pending.Count > 0)
        {
            var next = _pending[0];
            _pending.RemoveAt(0);
            Show(next);
        }
    }

    private void Queue(NotificationItem item)
    {
        // الطابور نفسه محدود: أقدم تنبيه بيقع عشان الذاكرة ماتكبرش لو حاجة بتنبّه كل ثانية.
        if (_pending.Count >= MaxPending) _pending.RemoveAt(0);
        _pending.Add(item);
    }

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
        Push(new NotificationItem("فاتورة 2026/318 عدّت ميعاد التحصيل بـ ٣ أيام.", NotificationKind.Warning,
            "تحصيل متأخر", "demo.late", "افتح الفاتورة", () => { }, life));
        Push(new NotificationItem("النسخة الاحتياطية اليومية خلصت الساعة 02:00.", NotificationKind.Info,
            "نسخة احتياطية", "demo.backup", lifetime: life));
    }
}
