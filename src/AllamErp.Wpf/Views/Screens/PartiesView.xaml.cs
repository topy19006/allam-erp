using System.Windows;
using System.Windows.Controls;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.Wpf.Views.Screens;

public partial class PartiesView : UserControl
{
    private readonly PartiesViewModel _viewModel;

    public PartiesView(PartiesViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        Loaded += OnLoaded;
    }

    private async void OnCustomersClick(object sender, RoutedEventArgs e) => await _viewModel.SetKindAsync("customer");

    private async void OnSuppliersClick(object sender, RoutedEventArgs e) => await _viewModel.SetKindAsync("supplier");

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        await _viewModel.LoadAsync();
    }
}
