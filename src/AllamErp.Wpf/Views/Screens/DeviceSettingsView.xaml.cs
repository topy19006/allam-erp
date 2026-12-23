using System.Windows.Controls;

namespace AllamErp.Wpf.Views.Screens;

/// <summary>شاشة إعدادات الجهاز والطباعة (بند ١٨٠).</summary>
public partial class DeviceSettingsView : UserControl
{
    public DeviceSettingsView(ViewModels.DeviceSettingsViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        Loaded += async (_, _) => await viewModel.LoadAsync();
    }
}
