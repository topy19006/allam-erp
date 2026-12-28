using System.Windows;
using System.Windows.Controls;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.Wpf.Views.Screens;

/// <summary>التحصيل الميداني: تحصيل المندوبين وإيداعهم في الخزنة.</summary>
public partial class SalesFieldCollectionsView : UserControl
{
    private readonly SalesFieldCollectionsViewModel _viewModel;

    public SalesFieldCollectionsView(SalesFieldCollectionsViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e) =>
        AllamErp.Wpf.Services.UiTask.Run(OnLoadedAsync, nameof(SalesFieldCollectionsView));

    private async Task OnLoadedAsync()
    {
        Loaded -= OnLoaded;
        await _viewModel.LoadAsync();
    }
}
