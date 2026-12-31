using System.Windows.Controls;
using AllamErp.Wpf.Controls;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.Wpf.Views.Screens;

public partial class ProductionScheduleView : UserControl
{
    private readonly ProductionScheduleViewModel _viewModel;

    public ProductionScheduleView(ProductionScheduleViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, System.Windows.RoutedEventArgs e) =>
        AllamErp.Wpf.Services.UiTask.Run(OnLoadedAsync, nameof(ProductionScheduleView));

    private async Task OnLoadedAsync()
    {
        Loaded -= OnLoaded;
        await _viewModel.LoadAsync();
        EntranceMotion.Play(this);
    
    }
}
