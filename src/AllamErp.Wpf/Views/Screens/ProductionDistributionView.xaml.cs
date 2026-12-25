using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.Wpf.Views.Screens;

public partial class ProductionDistributionView : UserControl
{
    private readonly ProductionDistributionViewModel _viewModel;
    private Point _dragStart;
    private WorkerCard? _dragWorker;

    public ProductionDistributionView(ProductionDistributionViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e) =>
        AllamErp.Wpf.Services.UiTask.Run(OnLoadedAsync, nameof(ProductionDistributionView));

    private async Task OnLoadedAsync()
    {
        Loaded -= OnLoaded;
        await _viewModel.LoadAsync();
    
    }

    /// <summary>بداية السحب: بنسجل مكان الماوس والكارت اللي تحته.</summary>
    private void OnWorkerMouseDown(object sender, MouseButtonEventArgs e)
    {
        _dragStart = e.GetPosition(this);
        _dragWorker = (sender as FrameworkElement)?.DataContext as WorkerCard;
    }

    private void OnWorkerMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _dragWorker is null) return;

        var position = e.GetPosition(this);
        if (Math.Abs(position.X - _dragStart.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(position.Y - _dragStart.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        var data = new DataObject("AllamErp.WorkerId", _dragWorker.Id);
        DragDrop.DoDragDrop((DependencyObject)sender, data, DragDropEffects.Copy);
        _dragWorker = null;
    }

    private void OnStageDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent("AllamErp.WorkerId") ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    /// <summary>إفلات كارت العامل على سطر مرحلة = ربطه بالمرحلة دي.</summary>
    private void OnStageDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData("AllamErp.WorkerId") is not int employeeId) return;
        if ((sender as FrameworkElement)?.DataContext is not DistributionRow row) return;

        e.Handled = true;
        AllamErp.Wpf.Services.UiTask.Run(
            () => _viewModel.AssignWorkerAsync(employeeId, row.StageId), nameof(ProductionDistributionView));
    }
}
