using System.Windows.Controls;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.Wpf.Views.Screens;

public partial class SilkScreenView : UserControl
{
    public SilkScreenView(SilkScreenViewModel viewModel, SilkCalculatorView calculator)
    {
        InitializeComponent();
        DataContext = viewModel;
        CalculatorHost.Content = calculator;
    }
}
