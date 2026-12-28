using System.Windows;
using System.Windows.Controls;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.Wpf.Views.Screens;

/// <summary>شاشة تقييم الأداء.</summary>
public partial class HrEvaluationsView : UserControl
{
    private readonly HrEvaluationsViewModel _viewModel;

    public HrEvaluationsView(HrEvaluationsViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e) =>
        AllamErp.Wpf.Services.UiTask.Run(OnLoadedAsync, nameof(HrEvaluationsView));

    private async Task OnLoadedAsync()
    {
        Loaded -= OnLoaded;
        // الشاشة مالهاش تحميل منفصل — التقييم نفسه هو اللي بيجيب الصفوف، فبيندرى أول ما الشاشة تفتح.
        await _viewModel.EvaluateAsync();
    }
}
