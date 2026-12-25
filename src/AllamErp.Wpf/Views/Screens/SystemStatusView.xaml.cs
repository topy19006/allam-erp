using System.Windows;
using System.Windows.Controls;

namespace AllamErp.Wpf.Views.Screens;

/// <summary>شاشة حالة النظام (بند ١٧٢): بتقرأ كل حاجة من مصدرها وتعرضها في صفحة واحدة.</summary>
public partial class SystemStatusView : UserControl
{
    private readonly ViewModels.SystemStatusViewModel _viewModel;

    public SystemStatusView(ViewModels.SystemStatusViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e) =>
        AllamErp.Wpf.Services.UiTask.Run(OnLoadedAsync, nameof(SystemStatusView));

    private async Task OnLoadedAsync()
    {
        Loaded -= OnLoaded;
        await _viewModel.LoadAsync();
    }
}
