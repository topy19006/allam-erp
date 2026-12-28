using System.Windows;
using System.Windows.Controls;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.Wpf.Views.Screens;

/// <summary>شاشة المرتجعات وقرار الجودة.</summary>
public partial class SalesReturnsQualityView : UserControl
{
    private readonly SalesReturnsQualityViewModel _viewModel;

    public SalesReturnsQualityView(SalesReturnsQualityViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e) =>
        AllamErp.Wpf.Services.UiTask.Run(OnLoadedAsync, nameof(SalesReturnsQualityView));

    private async Task OnLoadedAsync()
    {
        Loaded -= OnLoaded;
        await _viewModel.LoadAsync();
    }
}
