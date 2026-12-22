using System.Windows;
using System.Windows.Controls;

namespace AllamErp.Wpf.Controls.ProdHr;

/// <summary>
/// الشل بيحط الشاشة جوه ScrollViewer واحد، فالجداول جواه بتاخد ارتفاع لانهائي وبيبقى فيه سكرولين.
/// الخاصية دي بتخلّي الشاشة تاخد ارتفاع الـviewport بالظبط، فيبقى السكرول واحد جوه الشاشة نفسها.
/// (الحل الجذري في ShellWindow — مطلوب من وكيل الأساس، وده حل مؤقت للشاشات دي بس.)
/// </summary>
public static class FitViewport
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(FitViewport), new PropertyMetadata(false, OnChanged));

    private static ScrollViewer? _hooked;
    private static WeakReference<FrameworkElement>? _target;

    public static void SetEnabled(DependencyObject element, bool value) => element.SetValue(EnabledProperty, value);
    public static bool GetEnabled(DependencyObject element) => (bool)element.GetValue(EnabledProperty);

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element) return;
        element.Loaded -= OnLoaded;
        if (e.NewValue is true) element.Loaded += OnLoaded;
    }

    private static void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement element) return;
        var viewer = FindAncestor<ScrollViewer>(element);
        if (viewer is null) return;

        _target = new WeakReference<FrameworkElement>(element);
        if (_hooked is not null) _hooked.SizeChanged -= OnViewerSizeChanged;
        _hooked = viewer;
        _hooked.SizeChanged += OnViewerSizeChanged;
        Apply();
    }

    private static void OnViewerSizeChanged(object sender, SizeChangedEventArgs e) => Apply();

    private static void Apply()
    {
        if (_hooked is null || _target is null || !_target.TryGetTarget(out var element)) return;
        if (_hooked.ViewportHeight <= 0) return;

        var chrome = 0d;
        if (element.Parent is FrameworkElement parent)
        {
            chrome = parent.Margin.Top + parent.Margin.Bottom;
        }

        var height = Math.Max(420, _hooked.ViewportHeight - chrome - 2);
        if (Math.Abs(element.Height - height) > 0.5) element.Height = height;
    }

    private static T? FindAncestor<T>(DependencyObject? start) where T : DependencyObject
    {
        var current = start;
        while (current is not null)
        {
            if (current is T match) return match;
            current = System.Windows.Media.VisualTreeHelper.GetParent(current);
        }

        return null;
    }
}
