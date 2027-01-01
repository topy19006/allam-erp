using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.Wpf.Views.Screens;

public partial class HomeAlertsView : UserControl
{
    private readonly HomeAlertsViewModel _viewModel;

    public HomeAlertsView(HomeAlertsViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e) =>
        AllamErp.Wpf.Services.UiTask.Run(OnLoadedAsync, nameof(HomeAlertsView));

    private async Task OnLoadedAsync()
    {
        Loaded -= OnLoaded;
        await _viewModel.LoadAsync();
    
    }

    /// <summary>
    /// بند ٤٧: «تم» بينزّل التنبيه لأسفل بحركة تلاشي قبل ما يتشال من المجموعة —
    /// المدة من توكنز الحركة (DurDelete).
    /// </summary>
    private void MarkDone_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement element || element.DataContext is not AlertRowItem row) return;

        // دوسة تانية أثناء التلاشي ما تشغّلش «تم» مرتين على نفس التنبيه.
        if (!element.IsEnabled) return;
        element.IsEnabled = false;

        var container = FindAncestor<DataGridRow>(element);
        if (container is null)
        {
            AllamErp.Wpf.Services.UiTask.Run(
                () => _viewModel.MarkDoneCommand.ExecuteAsync(row.Key), nameof(HomeAlertsView));
            return;
        }

        // تقليل الحركة: الحذف بيحصل على طول من غير تلاشي — نفس قرار الشلت (ShellMotionSpec)،
        // مش إعداد تاني بيتقرأ لوحده. الشاشة دي كانت بتتلاشى حتى والحركة مقفولة.
        if (AllamErp.Wpf.Navigation.ShellMotionSpec.ReducedMotion)
        {
            AllamErp.Wpf.Services.UiTask.Run(
                () => _viewModel.MarkDoneCommand.ExecuteAsync(row.Key), nameof(HomeAlertsView));
            return;
        }

        var duration = System.Windows.Application.Current?.TryFindResource("DurDelete") is Duration token
            ? token
            : TimeSpan.FromMilliseconds(150);

        var fade = new DoubleAnimation(1, 0, duration)
        {
            EasingFunction = System.Windows.Application.Current?.TryFindResource("EaseOut") as IEasingFunction
        };
        fade.Completed += (_, _) => AllamErp.Wpf.Services.UiTask.Run(
            () => _viewModel.MarkDoneCommand.ExecuteAsync(row.Key), nameof(HomeAlertsView));
        container.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    private static T? FindAncestor<T>(DependencyObject? element) where T : DependencyObject
    {
        while (element is not null)
        {
            if (element is T match) return match;
            element = VisualTreeHelper.GetParent(element);
        }

        return null;
    }
}
