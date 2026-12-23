using System.Windows;
using AllamErp.Wpf.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace AllamErp.Wpf.Views;

public partial class ActivationWindow : Window
{
    public ActivationWindow(ActivationViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }

    private void OpenPricing(object sender, RoutedEventArgs e) => Show<PricingWindow>();

    private void OpenSupport(object sender, RoutedEventArgs e) => Show<SupportWindow>();

    private void Show<T>() where T : Window
    {
        var window = App.Services.GetRequiredService<T>();
        window.Owner = this;
        window.ShowDialog();
    }
}
