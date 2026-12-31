using AllamErp.Wpf.Controls;
using System.Windows.Controls;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.Wpf.Views.Screens;

public partial class MarginLadderView : UserControl
{
    public MarginLadderView(MarginLadderViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        Loaded += (_, _) => EntranceMotion.Play(this);
    }
}
