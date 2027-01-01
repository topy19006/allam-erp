using System.Windows;
using AllamErp.Wpf.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace AllamErp.Wpf.Views;

public partial class ActivationWindow : Window
{
    private readonly Microsoft.Extensions.DependencyInjection.IServiceScopeFactory _scopes;

    public ActivationWindow(ActivationViewModel viewModel,
        Microsoft.Extensions.DependencyInjection.IServiceScopeFactory scopes)
    {
        // الارتفاع بيتحدد من مساحة العمل: على ٧٦٨ بيدخل، وعلى شاشة كبيرة بياخد راحته
        MaxHeight = SystemParameters.WorkArea.Height;
        InitializeComponent();
        this.CloseOnEscape();
        DataContext = viewModel;
        _scopes = scopes;
    }

    private void OpenPricing(object sender, RoutedEventArgs e) => Show<PricingWindow>();

    private void OpenSupport(object sender, RoutedEventArgs e) => Show<SupportWindow>();

    private void Show<T>() where T : Window
    {
        var window = AllamErp.Wpf.Services.ScopedWindow.Open<T>(_scopes);
        window.Owner = this;
        window.ShowDialog();
    }
}
