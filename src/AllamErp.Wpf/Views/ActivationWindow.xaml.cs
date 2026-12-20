using System.Windows;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.Wpf.Views;

public partial class ActivationWindow : Window
{
    public ActivationWindow(ActivationViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}
