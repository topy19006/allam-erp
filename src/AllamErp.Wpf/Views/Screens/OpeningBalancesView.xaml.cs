using System.Windows.Controls;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.Wpf.Views.Screens;

public partial class OpeningBalancesView : UserControl
{
    public OpeningBalancesView(OpeningBalancesViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}
