using System.Windows.Controls;

namespace AllamErp.Wpf.Views.Screens;

/// <summary>شاشة كشف العملاء المكررين ودمجهم بمعاينة.</summary>
public partial class PartyDuplicatesView : UserControl
{
    public PartyDuplicatesView()
    {
        InitializeComponent();
        Loaded += async (_, _) =>
        {
            if (DataContext is ViewModels.PartyDuplicatesViewModel viewModel)
                await viewModel.LoadCommand.ExecuteAsync(null);
        };
    }
}
