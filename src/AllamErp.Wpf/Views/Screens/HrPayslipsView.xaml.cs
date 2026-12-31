using AllamErp.Wpf.Controls;
using System.Windows;
using System.Windows.Controls;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.Wpf.Views.Screens;

/// <summary>شاشة قسايم الرواتب والتحويل البنكي.</summary>
public partial class HrPayslipsView : UserControl
{
    private readonly HrPayslipsViewModel _viewModel;

    public HrPayslipsView(HrPayslipsViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e) =>
        AllamErp.Wpf.Services.UiTask.Run(OnLoadedAsync, nameof(HrPayslipsView));

    private async Task OnLoadedAsync()
    {
        Loaded -= OnLoaded;
        await _viewModel.LoadAsync();
        EntranceMotion.Play(this);
    }
}
