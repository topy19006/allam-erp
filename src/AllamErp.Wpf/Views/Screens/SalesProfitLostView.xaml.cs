using System.Windows;
using System.Windows.Controls;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.Wpf.Views.Screens;

/// <summary>ربحية العملاء وفقد المبيعات.</summary>
public partial class SalesProfitLostView : UserControl
{
    private readonly SalesProfitLostViewModel _viewModel;

    public SalesProfitLostView(SalesProfitLostViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e) =>
        AllamErp.Wpf.Services.UiTask.Run(OnLoadedAsync, nameof(SalesProfitLostView));

    private async Task OnLoadedAsync()
    {
        Loaded -= OnLoaded;
        await _viewModel.LoadAsync();
    }
}
