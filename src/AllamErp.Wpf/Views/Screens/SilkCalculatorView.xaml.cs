using System.Windows.Controls;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.Wpf.Views.Screens;

public partial class SilkCalculatorView : UserControl
{
    public SilkCalculatorView(SilkCalculatorViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}
