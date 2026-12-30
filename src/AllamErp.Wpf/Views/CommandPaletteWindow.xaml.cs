using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using AllamErp.Wpf.ViewModels;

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
    }

    private readonly List<Entry> _all = new();
    private readonly ObservableCollection<Entry> _filtered = new();

    /// <summary>الشاشة اللي المستخدم اختارها (Key)، أو null لو قفل اللوحة.</summary>
    public string? SelectedKey { get; private set; }

    public CommandPaletteWindow(IEnumerable<NavItem> groups)
    {
        InitializeComponent();

        foreach (var group in groups)
        {
            foreach (var child in group.Children)
                _all.Add(new Entry { Key = child.Key, Title = child.Title, Icon = child.Icon, GroupTitle = group.Title });

            // الشاشات اللي مالهاش أبناء (زي الرئيسية) بتظهر بنفسها
            if (group.Children.Count == 0)
                _all.Add(new Entry { Key = group.Key, Title = group.Title, Icon = group.Icon, GroupTitle = "الرئيسية" });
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

        var duration = new Duration(TimeSpan.FromMilliseconds(240));
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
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
        var matches = string.IsNullOrEmpty(text)
            ? _all
            : _all.Where(e => e.Title.Contains(text, StringComparison.OrdinalIgnoreCase)
                              || e.GroupTitle.Contains(text, StringComparison.OrdinalIgnoreCase)).ToList();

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

    private void Commit()
    {
        if (Results.SelectedItem is not Entry entry) return;
        SelectedKey = entry.Key;
        DialogResult = true;
        Close();
    }
}
