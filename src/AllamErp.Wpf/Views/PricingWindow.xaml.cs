using System.Windows;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.Wpf.Views;

public partial class PricingWindow : Window
{
    public PricingWindow(PricingViewModel viewModel)
    {
        InitializeComponent();
        this.CloseOnEscape();
        DataContext = viewModel;
    }
}
