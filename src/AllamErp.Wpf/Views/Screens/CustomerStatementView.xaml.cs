using System.Windows.Controls;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.Wpf.Views.Screens;

public partial class CustomerStatementView : UserControl
{
    private readonly CustomerStatementViewModel _viewModel;

    public CustomerStatementView(CustomerStatementViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, System.Windows.RoutedEventArgs e) =>
        AllamErp.Wpf.Services.UiTask.Run(OnLoadedAsync, nameof(CustomerStatementView));

    private async Task OnLoadedAsync()
    {
        Loaded -= OnLoaded;
        await _viewModel.LoadAsync();
    
    }
}
