using System.Windows;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.Wpf.Views;

public partial class SupportWindow : Window
{
    public SupportWindow(SupportViewModel viewModel)
    {
        InitializeComponent();
        this.CloseOnEscape();
        DataContext = viewModel;
    }
}
