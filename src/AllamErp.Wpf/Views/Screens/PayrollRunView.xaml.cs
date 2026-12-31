using System.Windows.Controls;
using AllamErp.Wpf.Controls;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.Wpf.Views.Screens;

public partial class PayrollRunView : UserControl
{
    private readonly PayrollRunViewModel _viewModel;

    public PayrollRunView(PayrollRunViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, System.Windows.RoutedEventArgs e) =>
        AllamErp.Wpf.Services.UiTask.Run(OnLoadedAsync, nameof(PayrollRunView));

    private async Task OnLoadedAsync()
    {
        Loaded -= OnLoaded;
        await _viewModel.LoadAsync();
        EntranceMotion.Play(this);
    
    }
}
