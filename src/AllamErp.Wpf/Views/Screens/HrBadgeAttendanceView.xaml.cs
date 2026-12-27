using System.Windows.Controls;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.Wpf.Views.Screens;

/// <summary>شاشة الحضور بالكارت والبصمة والأجهزة المصرّح بها.</summary>
public partial class HrBadgeAttendanceView : UserControl
{
    private readonly HrBadgeAttendanceViewModel _viewModel;

    public HrBadgeAttendanceView(HrBadgeAttendanceViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, System.Windows.RoutedEventArgs e) =>
        AllamErp.Wpf.Services.UiTask.Run(OnLoadedAsync, nameof(HrBadgeAttendanceView));

    private async Task OnLoadedAsync()
    {
        Loaded -= OnLoaded;
        await _viewModel.LoadAsync();
    }
}
