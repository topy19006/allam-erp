using System.Windows.Controls;

namespace AllamErp.Wpf.Views.Screens;

/// <summary>شاشة الفروع (بند ١٨٣).</summary>
public partial class BranchesView : UserControl
{
    public BranchesView(ViewModels.BranchesViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        Loaded += async (_, _) => await viewModel.LoadAsync();
    }
}
