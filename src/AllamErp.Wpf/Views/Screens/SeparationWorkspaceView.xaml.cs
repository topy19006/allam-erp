using System.Windows.Controls;
using System.Windows.Input;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.Wpf.Views.Screens;

public partial class SeparationWorkspaceView : UserControl
{
    public SeparationWorkspaceView(SeparationWorkspaceViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }

    private void OnPreferences(object sender, System.Windows.RoutedEventArgs e)
    {
        if (DataContext is not SeparationWorkspaceViewModel viewModel) return;
        var window = new SeparationPreferencesWindow(viewModel.Settings)
        {
            Owner = System.Windows.Window.GetWindow(this),
        };
        if (window.ShowDialog() == true) viewModel.ReloadSettings(window.Result);
    }

    private void OnMarkers(object sender, System.Windows.RoutedEventArgs e)
    {
        if (DataContext is not SeparationWorkspaceViewModel viewModel) return;
        var window = new RegistrationMarkersWindow(viewModel.Settings.SelectedMarkerId,
            viewModel.Settings.MarkerSizeInch, viewModel.Settings.MarkerOffsetInch)
        {
            Owner = System.Windows.Window.GetWindow(this),
        };
        if (window.ShowDialog() != true) return;

        viewModel.Settings.SelectedMarkerId = window.SelectedMarkerId;
        viewModel.Settings.MarkerSizeInch = window.MarkerSizeInch;
        viewModel.Settings.MarkerOffsetInch = window.MarkerOffsetInch;
        viewModel.Settings.Save();
        viewModel.ReloadSettings(viewModel.Settings);
    }

    /// <summary>عجلة الماوس بتزوّم الكانفس: كل خطوة نسبة ثابتة، والحدود نفس حدود الشاشة.</summary>
    private void OnCanvasWheel(object sender, MouseWheelEventArgs e)
    {
        if (DataContext is not SeparationWorkspaceViewModel viewModel) return;
        if (viewModel.SelectedTile is null) return;
        var step = e.Delta > 0 ? 1.15 : 1 / 1.15;
        viewModel.Zoom = System.Math.Clamp(viewModel.Zoom * step, 0.1, 8);
        e.Handled = true;
    }
}
