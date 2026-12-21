using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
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
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        await _viewModel.LoadAsync();
        StaggerIn();
    }

    /// <summary>Cards fade in one after another, 30ms apart.</summary>
    private void StaggerIn()
    {
        var cards = new List<FrameworkElement> { PageHeader };
        for (var i = 0; i < _viewModel.Kpis.Count; i++)
        {
            if (KpiHost.ItemContainerGenerator.ContainerFromIndex(i) is FrameworkElement container)
            {
                cards.Add(container);
            }
        }
        cards.Add(AttentionCard);
        cards.Add(ChartCard);
        cards.Add(ShortageCard);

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
