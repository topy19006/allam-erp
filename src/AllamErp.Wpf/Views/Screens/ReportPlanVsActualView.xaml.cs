using System.Windows.Controls;
using AllamErp.Wpf.ViewModels.Insights;

namespace AllamErp.Wpf.Views.Screens;

public partial class ReportPlanVsActualView : UserControl
{
    private readonly ReportPlanVsActualViewModel _viewModel;

    public ReportPlanVsActualView(ReportPlanVsActualViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, System.Windows.RoutedEventArgs e) =>
        AllamErp.Wpf.Services.UiTask.Run(OnLoadedAsync, nameof(ReportPlanVsActualView));

    private async Task OnLoadedAsync()
    {
        Loaded -= OnLoaded;
        await _viewModel.LoadAsync();
    
    }
}
