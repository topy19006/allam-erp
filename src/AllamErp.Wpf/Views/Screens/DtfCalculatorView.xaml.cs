using AllamErp.Wpf.Controls;
using System.Windows.Controls;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.Wpf.Views.Screens;

public partial class DtfCalculatorView : UserControl
{
    private readonly DtfCalculatorViewModel _viewModel;

    public DtfCalculatorView(DtfCalculatorViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, System.Windows.RoutedEventArgs e) =>
        AllamErp.Wpf.Services.UiTask.Run(OnLoadedAsync, nameof(DtfCalculatorView));

    private async Task OnLoadedAsync()
    {
        Loaded -= OnLoaded;
        await _viewModel.LoadAsync();
        EntranceMotion.Play(this);
    }
}
