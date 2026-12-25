using System.Windows;
using System.Windows.Controls;

namespace AllamErp.Wpf.Views.Screens;

/// <summary>شاشة كشف العملاء المكررين ودمجهم بمعاينة.</summary>
public partial class PartyDuplicatesView : UserControl
{
    public PartyDuplicatesView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e) =>
        AllamErp.Wpf.Services.UiTask.Run(OnLoadedAsync, nameof(PartyDuplicatesView));

    private async Task OnLoadedAsync()
    {
        Loaded -= OnLoaded;
        if (DataContext is ViewModels.PartyDuplicatesViewModel viewModel)
            await viewModel.LoadCommand.ExecuteAsync(null);
    }
}
