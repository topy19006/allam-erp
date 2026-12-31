using AllamErp.Wpf.Controls;
using System.Windows;
using System.Windows.Controls;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.Wpf.Views.Screens;

public partial class SalesAnalysisView : UserControl
{
    private readonly SalesAnalysisViewModel _viewModel;

    public SalesAnalysisView(SalesAnalysisViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e) =>
        AllamErp.Wpf.Services.UiTask.Run(OnLoadedAsync, nameof(SalesAnalysisView));

    private async Task OnLoadedAsync()
    {
        Loaded -= OnLoaded;
        await _viewModel.LoadAsync();
        EntranceMotion.Play(this);
    
    }
}
