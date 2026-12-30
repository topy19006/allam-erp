using System.Windows;
using AllamErp.Wpf.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace AllamErp.Wpf.Views;

public partial class ActivationWindow : Window
{
    private readonly IServiceProvider _services;

    public ActivationWindow(ActivationViewModel viewModel, IServiceProvider services)
    {
        InitializeComponent();
        DataContext = viewModel;
        _services = services;
    }

    private void OpenPricing(object sender, RoutedEventArgs e) => Show<PricingWindow>();

    private void OpenSupport(object sender, RoutedEventArgs e) => Show<SupportWindow>();

    private void Show<T>() where T : Window
    {
        var window = _services.GetRequiredService<T>();
        window.Owner = this;
        window.ShowDialog();
    }
}
