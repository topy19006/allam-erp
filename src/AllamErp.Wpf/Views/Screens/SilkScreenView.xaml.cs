using System.Windows;
using AllamErp.Wpf.Navigation;
using System.Windows.Controls;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.Wpf.Views.Screens;

public partial class SilkScreenView : UserControl
{
    private readonly SilkScreenViewModel _viewModel;

    public SilkScreenView(SilkScreenViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e) =>
        AllamErp.Wpf.Services.UiTask.Run(OnLoadedAsync, nameof(SilkScreenView));

    private async Task OnLoadedAsync()
    {
        Loaded -= OnLoaded;
        await _viewModel.LoadAsync();
    
    }

    private void OnCalculatorClick(object sender, RoutedEventArgs e) => ShellNavigation.Show("SilkCalculator");


    private void OnTechClick(object sender, RoutedEventArgs e) => ShellNavigation.Show("SilkTech");


    private void OnMaterialsClick(object sender, RoutedEventArgs e) => ShellNavigation.Show("SilkMaterials");


    private void OnQualityClick(object sender, RoutedEventArgs e) => ShellNavigation.Show("SilkQuality");


    private void OnProfitClick(object sender, RoutedEventArgs e) => ShellNavigation.Show("SilkProfit");


    private void OnChangeLogClick(object sender, RoutedEventArgs e) => ShellNavigation.Show("SilkChangeLog");
}
