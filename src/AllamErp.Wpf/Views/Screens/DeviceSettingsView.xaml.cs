using System.Windows;
using System.Windows.Controls;

namespace AllamErp.Wpf.Views.Screens;

/// <summary>شاشة إعدادات الجهاز والطباعة (بند ١٨٠).</summary>
public partial class DeviceSettingsView : UserControl
{
    private readonly ViewModels.DeviceSettingsViewModel _viewModel;

    public DeviceSettingsView(ViewModels.DeviceSettingsViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e) =>
        AllamErp.Wpf.Services.UiTask.Run(OnLoadedAsync, nameof(DeviceSettingsView));

    private async Task OnLoadedAsync()
    {
        Loaded -= OnLoaded;
        await _viewModel.LoadAsync();
    }
}
