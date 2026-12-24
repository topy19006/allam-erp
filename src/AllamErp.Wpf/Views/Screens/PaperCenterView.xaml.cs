using System.Windows.Controls;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.Wpf.Views.Screens;

/// <summary>مركز الورق المطبوع — كل مستند بيتطبع من بياناته الحقيقية.</summary>
public partial class PaperCenterView : UserControl
{
    public PaperCenterView(PaperCenterViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        Loaded += async (_, _) => await viewModel.LoadAsync();
    }
}
