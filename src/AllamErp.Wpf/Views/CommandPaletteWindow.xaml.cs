using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using AllamErp.Wpf.ViewModels;
using AllamErp.Wpf.Theme;

namespace AllamErp.Wpf.Views;

/// <summary>
/// لوحة أوامر Ctrl+K: بحث في كل شاشات البرنامج والتنقل منها على طول.
/// بتفتح في ٢٤٠ms (scale من ٠.٩٧ لـ١ + ١٤px لفوق)، وبتقفل بـEsc أو بالضغط برّه اللوحة.
/// </summary>
public partial class CommandPaletteWindow : Window
{
    private sealed class Entry
    {
        public string Key { get; init; } = string.Empty;
        public string Title { get; init; } = string.Empty;
        public string Icon { get; init; } = "\uE8A5";
        public string GroupTitle { get; init; } = string.Empty;

        /// <summary>بند قسم: بيفتح أول شاشة جواه (نفس سلوك الضغط على اسم القسم في القائمة).</summary>
        public bool IsSection { get; init; }

        /// <summary>ترتيب الظهور داخل القسم — بيكسر التعادل في نفس درجة المطابقة.</summary>
        public int Order { get; init; }
    }

    private readonly List<Entry> _all = new();
    private readonly ObservableCollection<Entry> _filtered = new();

    /// <summary>الشاشة اللي المستخدم اختارها (Key)، أو null لو قفل اللوحة.</summary>
    public string? SelectedKey { get; private set; }

    public CommandPaletteWindow(IEnumerable<NavItem> groups)
    {
        InitializeComponent();

        foreach (var section in groups)
        {
            // الشاشات اللي مالهاش أبناء (زي الرئيسية) بتظهر بنفسها
            if (section.Children.Count == 0)
            {
                _all.Add(new Entry
                {
                    Key = section.Key,
                    Title = section.Title,
                    Icon = section.Icon,
                    GroupTitle = "الرئيسية",
                    Order = 0
                });
                continue;
            }

            // اسم القسم نفسه نتيجة: بيفتح أول شاشة جواه — عشان كتابة «المخزون» توصل لحاجة
            // بدل ما تطلع كل شاشات القسم بترتيب عشوائي.
            _all.Add(new Entry
            {
                Key = section.Children[0].Key,
                Title = section.Title,
                Icon = section.Icon,
                GroupTitle = "قسم — أول شاشة جواه",
                IsSection = true,
                Order = 0
            });

            var order = 1;
            foreach (var child in section.Children)
            {
                _all.Add(new Entry
                {
                    Key = child.Key,
                    Title = child.Title,
                    Icon = child.Icon,
                    GroupTitle = section.Title,
                    Order = order++
                });
            }
        }

        Results.ItemsSource = _filtered;
        Apply(string.Empty);
        Loaded += (_, _) => { PlayOpen(); QueryBox.Focus(); };
        PreviewKeyDown += OnWindowKeyDown;
        MouseDown += (_, e) => { if (e.OriginalSource is FrameworkElement { Name: "Scrim" }) Close(); };
    }

    private void PlayOpen()
    {
        if (!AllamErp.Wpf.Theme.MotionEngine.Enabled) return;

        var duration = new Duration(TimeSpan.FromMilliseconds(MotionTokens.SurfaceMs));
        var ease = new SpringEasingFunction { Stiffness = MotionTokens.SurfaceStiffness, Damping = MotionTokens.SurfaceDamping };
        if (Panel.RenderTransform is TransformGroup group)
        {
            var scale = group.Children[0] as ScaleTransform;
            var slide = group.Children[1] as TranslateTransform;
            scale?.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.97, 1, duration) { EasingFunction = ease });
            scale?.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.97, 1, duration) { EasingFunction = ease });
            slide?.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(14, 0, duration) { EasingFunction = ease });
        }

        Panel.Opacity = 0;
        Panel.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = ease });
    }

    private void Apply(string query)
    {
        _filtered.Clear();
        var text = query.Trim();

        IEnumerable<Entry> matches;
        if (string.IsNullOrEmpty(text))
        {
            matches = _all;
        }
        else
        {
            // الترتيب: اسم مطابق بالظبط ← بيبدأ بالكلمة ← فيها الكلمة ← اسم قسمها فيه الكلمة.
            matches = _all
                .Select(entry => (Entry: entry, Score: Score(entry, text)))
                .Where(pair => pair.Score >= 0)
                .OrderBy(pair => pair.Score)
                .ThenBy(pair => pair.Entry.Order)
                .Select(pair => pair.Entry);
        }

        foreach (var entry in matches.Take(200)) _filtered.Add(entry);

        EmptyText.Visibility = _filtered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_filtered.Count > 0) Results.SelectedIndex = 0;
    }

    private void OnQueryChanged(object sender, TextChangedEventArgs e)
    {
        Placeholder.Visibility = string.IsNullOrEmpty(QueryBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        Apply(QueryBox.Text);
    }

    private void OnQueryKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down when _filtered.Count > 0:
                Results.SelectedIndex = Math.Min(_filtered.Count - 1, Results.SelectedIndex + 1);
                Results.ScrollIntoView(Results.SelectedItem);
                e.Handled = true;
                break;
            case Key.Up when _filtered.Count > 0:
                Results.SelectedIndex = Math.Max(0, Results.SelectedIndex - 1);
                Results.ScrollIntoView(Results.SelectedItem);
                e.Handled = true;
                break;
            case Key.Enter:
                Commit();
                e.Handled = true;
                break;
            case Key.Escape:
                Close();
                e.Handled = true;
                break;
        }
    }

    private void OnWindowKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                Close();
                e.Handled = true;
                break;
            // Enter من أي مكان في اللوحة (مش من خانة البحث بس) يفتح الشاشة المحددة.
            // أدوات الفحص وقارئات الشاشة بتبعت Enter على النتيجة نفسها، وكانت بتضيع.
            case Key.Enter:
                Commit();
                e.Handled = true;
                break;
        }
    }

    private void OnResultActivated(object sender, MouseButtonEventArgs e) => Commit();

    /// <summary>درجة المطابقة: ٠ بالظبط، ١ بيبدأ، ٢ فيه، ٣ اسم القسم فيه، ‏-١ مفيش.</summary>
    private static int Score(Entry entry, string text)
    {
        if (entry.Title.Equals(text, StringComparison.OrdinalIgnoreCase)) return 0;
        if (entry.Title.StartsWith(text, StringComparison.OrdinalIgnoreCase)) return 1;
        if (entry.Title.Contains(text, StringComparison.OrdinalIgnoreCase)) return 2;
        if (entry.GroupTitle.Contains(text, StringComparison.OrdinalIgnoreCase)) return 3;
        return -1;
    }

    private void Commit()
    {
        if (Results.SelectedItem is not Entry entry) return;
        SelectedKey = entry.Key;
        DialogResult = true;
        Close();
    }
}
