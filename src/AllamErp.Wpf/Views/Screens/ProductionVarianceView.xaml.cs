using System.Windows.Controls;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.Wpf.Views.Screens;

public partial class ProductionVarianceView : UserControl
{
    private readonly ProductionVarianceViewModel _viewModel;

    public ProductionVarianceView(ProductionVarianceViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        Loaded += OnLoaded;
    }

    private async void OnLoaded(object sender, System.Windows.RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        await _viewModel.LoadAsync();
    }
}
