using System.Windows.Controls;
using AllamErp.Wpf.ViewModels.Insights;

namespace AllamErp.Wpf.Views.Screens;

public partial class ReportOrderActualCostView : UserControl
{
    private readonly ReportOrderActualCostViewModel _viewModel;

    public ReportOrderActualCostView(ReportOrderActualCostViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, System.Windows.RoutedEventArgs e) =>
        AllamErp.Wpf.Services.UiTask.Run(OnLoadedAsync, nameof(ReportOrderActualCostView));

    private async Task OnLoadedAsync()
    {
        Loaded -= OnLoaded;
        await _viewModel.LoadAsync();
    
    }

    /// <summary>
    /// عمود اسمه فيه «/» (زي «الخامة / الأمر») WPF بيقرا الاسم ده مسار binding، فبيطلع عمود فاضي.
    /// بنلفّه على صيغة indexer [اسم العمود] عشان يتقرا اسم عمود زي ما هو.
    /// </summary>
    private void OnAutoGeneratingColumn(object? sender, DataGridAutoGeneratingColumnEventArgs e)
    {
        if (e.Column is not DataGridBoundColumn { Binding: System.Windows.Data.Binding binding }) return;
        var path = binding.Path?.Path;
        if (string.IsNullOrEmpty(path) || !path.Contains('/')) return;
        binding.Path = new System.Windows.PropertyPath($"[{path}]");
    }
}
