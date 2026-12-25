using System.Windows;
using System.Windows.Controls;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.Wpf.Views.Screens;

/// <summary>مركز الورق المطبوع — كل مستند بيتطبع من بياناته الحقيقية.</summary>
public partial class PaperCenterView : UserControl
{
    private readonly PaperCenterViewModel _viewModel;

    public PaperCenterView(PaperCenterViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e) =>
        AllamErp.Wpf.Services.UiTask.Run(OnLoadedAsync, nameof(PaperCenterView));

    private async Task OnLoadedAsync()
    {
        Loaded -= OnLoaded;
        await _viewModel.LoadAsync();
    }
}
