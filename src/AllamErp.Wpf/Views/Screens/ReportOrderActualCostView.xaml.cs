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
    /// <summary>
    /// أرضيات الأعمدة النصية اللي بتتولد تلقائيًا. العميل والمنتج أسماء عربية، والأرضية
    /// الافتراضية (١١٠px من ColumnFloor) بتقصّها عند ١٣ حرف — «تيشيرت قطن — أبيض» بيظهر
    /// «تيشيرت قطن —». الأرقام مالهاش دعوة: NumericColumns بيحدد عرضها من محتواها.
    /// </summary>
    private static readonly Dictionary<string, double> ColumnFloors = new(StringComparer.Ordinal)
    {
        ["الأمر"] = 120,
        ["العميل"] = 184,
        ["المنتج"] = 200,
        ["أساس التكلفة"] = 132
    };

    private void OnAutoGeneratingColumn(object? sender, DataGridAutoGeneratingColumnEventArgs e)
    {
        if (ColumnFloors.TryGetValue(e.PropertyName, out var floor) && e.Column.MinWidth < floor)
            e.Column.MinWidth = floor;

        if (e.Column is not DataGridBoundColumn { Binding: System.Windows.Data.Binding binding }) return;
        var path = binding.Path?.Path;
        if (string.IsNullOrEmpty(path) || !path.Contains('/')) return;
        binding.Path = new System.Windows.PropertyPath($"[{path}]");
    }
}
