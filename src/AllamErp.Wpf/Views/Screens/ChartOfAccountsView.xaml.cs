using System.Windows;
using System.Windows.Controls;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.Wpf.Views.Screens;

public partial class ChartOfAccountsView : UserControl
{
    private readonly ChartOfAccountsViewModel _viewModel;

    public ChartOfAccountsView(ChartOfAccountsViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e) =>
        AllamErp.Wpf.Services.UiTask.Run(OnLoadedAsync, nameof(ChartOfAccountsView));

    private async Task OnLoadedAsync()
    {
        Loaded -= OnLoaded;
        await _viewModel.LoadAsync();
    
    }

    /// <summary>اختيار عقدة في الشجرة بيملا المحرر على اليمين.</summary>
    private void OnAccountSelected(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is AccountTreeItem item) _viewModel.SelectedAccount = item;
    }
}
