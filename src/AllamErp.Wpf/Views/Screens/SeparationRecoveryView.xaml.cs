using System.Windows.Controls;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.Wpf.Views.Screens;

public partial class SeparationRecoveryView : UserControl
{
    public SeparationRecoveryView(SeparationRecoveryViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}
