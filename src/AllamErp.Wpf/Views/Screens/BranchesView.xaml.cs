using System.Windows;
using System.Windows.Controls;

namespace AllamErp.Wpf.Views.Screens;

/// <summary>شاشة الفروع (بند ١٨٣).</summary>
public partial class BranchesView : UserControl
{
    private readonly ViewModels.BranchesViewModel _viewModel;

    public BranchesView(ViewModels.BranchesViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e) =>
        AllamErp.Wpf.Services.UiTask.Run(OnLoadedAsync, nameof(BranchesView));

    private async Task OnLoadedAsync()
    {
        Loaded -= OnLoaded;
        await _viewModel.LoadAsync();
    }
}
