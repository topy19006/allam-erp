using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Media.Animation;
using AllamErp.Application.Services;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.Wpf.Views.Screens;

public partial class DashboardView : UserControl
{
    private readonly DashboardViewModel _viewModel;

    public DashboardView(DashboardViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        Loaded += OnLoaded;
        SizeChanged += (_, _) => ApplyResponsiveColumns();
    }

    /// <summary>كروت KPI: ٤ على العريض، ٢ في النص، ١ على الضيق — بدل ٤ ثابتة دايمًا.</summary>
    private void ApplyResponsiveColumns()
    {
        var width = ActualWidth;
        _viewModel.KpiColumns = width >= 1180 ? 4 : width >= 820 ? 2 : 1;
    }

    private void OnLoaded(object sender, RoutedEventArgs e) =>
        AllamErp.Wpf.Services.UiTask.Run(OnLoadedAsync, nameof(DashboardView));

    private async Task OnLoadedAsync()
    {
        Loaded -= OnLoaded;
        await _viewModel.LoadAsync();
        await _viewModel.LoadTodayPlanAsync();
        StaggerIn();
    
    }

    // ---------- بند ٤٦: سحب وإفلات كروت الرئيسية ----------

    private Point _dragStart;
    private CardPreferenceRow? _dragged;

    private void Card_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragStart = e.GetPosition(null);
        _dragged = (sender as FrameworkElement)?.DataContext as CardPreferenceRow;
    }

    private void Card_MouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _dragged is null) return;
        var delta = e.GetPosition(null) - _dragStart;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        if (sender is FrameworkElement element)
            DragDrop.DoDragDrop(element, _dragged, DragDropEffects.Move);
    }

    private void Card_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = _dragged is null ? DragDropEffects.None : DragDropEffects.Move;
        e.Handled = true;
    }

    private void Card_Drop(object sender, DragEventArgs e) => AllamErp.Wpf.Services.UiTask.Run(async () =>
    {
        if (_dragged is null) return;
        if ((sender as FrameworkElement)?.DataContext is not CardPreferenceRow target) return;

        var from = _dragged;
        _dragged = null;
        if (ReferenceEquals(from, target)) return;

        await _viewModel.MoveCardToAsync(from.Key, target.SortOrder);
    }, "Dashboard");

    /// <summary>Cards fade in one after another, 30ms apart.</summary>
    private void StaggerIn()
    {
        var cards = new List<FrameworkElement> { PageHeader, ChartCard, OrdersCard };

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        for (var i = 0; i < cards.Count; i++)
        {
            var element = cards[i];
            var delay = TimeSpan.FromMilliseconds(i * 30);
            element.Opacity = 0;
            element.BeginAnimation(UIElement.OpacityProperty,
                new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)) { BeginTime = delay, EasingFunction = ease });
        }
    }
}
