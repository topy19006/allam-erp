using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace AllamErp.Wpf.Controls;

/// <summary>
/// بند ١٨٥: الشاشة تفضل واقفة في نفس المكان بعد التحديث. الشل هو اللي بيسكرول الشاشة،
/// فبنمسك موضع السكرول قبل التحميل ونرجّعه بعد ما التحميل يخلص — من غير ما نلمس الشل.
/// </summary>
public static class ScrollKeeper
{
    public static readonly DependencyProperty TrackProperty = DependencyProperty.RegisterAttached(
        "Track", typeof(bool), typeof(ScrollKeeper), new PropertyMetadata(false, OnTrackChanged));

    private static readonly DependencyProperty SavedOffsetProperty = DependencyProperty.RegisterAttached(
        "SavedOffset", typeof(double), typeof(ScrollKeeper), new PropertyMetadata(0d));

    private static readonly DependencyProperty HookProperty = DependencyProperty.RegisterAttached(
        "Hook", typeof(object), typeof(ScrollKeeper), new PropertyMetadata(null));

    public static void SetTrack(DependencyObject element, bool value) => element.SetValue(TrackProperty, value);

    public static bool GetTrack(DependencyObject element) => (bool)element.GetValue(TrackProperty);

    private static void OnTrackChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element || e.NewValue is not true) return;
        element.Loaded += (_, _) => Attach(element);
        element.DataContextChanged += (_, _) => Attach(element);
        if (element.IsLoaded) Attach(element);
    }

    private static void Attach(FrameworkElement element)
    {
        if (element.GetValue(HookProperty) is Hook hook)
        {
            hook.Source.PropertyChanged -= hook.Handler;
            element.SetValue(HookProperty, null);
        }

        if (element.DataContext is not INotifyPropertyChanged source) return;

        PropertyChangedEventHandler handler = (_, args) =>
        {
            if (args.PropertyName != "IsLoading") return;
            var loading = source.GetType().GetProperty("IsLoading")?.GetValue(source) as bool? ?? false;
            var viewer = FindViewer(element);
            if (viewer is null) return;

            if (loading)
            {
                element.SetValue(SavedOffsetProperty, viewer.VerticalOffset);
                return;
            }

            var target = (double)element.GetValue(SavedOffsetProperty);
            if (target <= 0) return;
            viewer.Dispatcher.BeginInvoke(new Action(() => viewer.ScrollToVerticalOffset(target)),
                DispatcherPriority.Background);
        };

        source.PropertyChanged += handler;
        element.SetValue(HookProperty, new Hook(source, handler));
    }

    private sealed record Hook(INotifyPropertyChanged Source, PropertyChangedEventHandler Handler);

    private static ScrollViewer? FindViewer(DependencyObject? element)
    {
        while (element is not null)
        {
            if (element is ScrollViewer viewer) return viewer;
            element = VisualTreeHelper.GetParent(element);
        }

        return null;
    }
}
