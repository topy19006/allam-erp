using System.Windows.Controls;
using AllamErp.Wpf.ViewModels.Insights;

namespace AllamErp.Wpf.Views.Screens;

public partial class ReportCashForecastView : UserControl
{
    private readonly ReportCashForecastViewModel _viewModel;

    public ReportCashForecastView(ReportCashForecastViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, System.Windows.RoutedEventArgs e) =>
        AllamErp.Wpf.Services.UiTask.Run(OnLoadedAsync, nameof(ReportCashForecastView));

    private async Task OnLoadedAsync()
    {
        Loaded -= OnLoaded;
        await _viewModel.LoadAsync();
    
    }
}
