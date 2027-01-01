using System.Windows;
using System.Windows.Controls;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.Wpf.Views.Screens;

public partial class PartyProfileView : UserControl
{
    private readonly PartyProfileViewModel _viewModel;

    public PartyProfileView(PartyProfileViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e) =>
        AllamErp.Wpf.Services.UiTask.Run(OnLoadedAsync, nameof(PartyProfileView));

    private async Task OnLoadedAsync()
    {
        Loaded -= OnLoaded;
        await _viewModel.LoadAsync();
    
    }

    /// <summary>
    /// جدول جوه كارت: الارتفاع بيتظبط على عدد صفوف كامل (رأس + ن صف). الكارت بيقسّم
    /// المساحة على صفوف `*`، والجدول بياخد اللي فاضل — ولو الفاضل مش مضاعف ارتفاع الصف،
    /// آخر صف بيتقص نصه عند الحد. كان بيبان كصف «مقطوع» في كروت جهات الاتصال والمتابعة.
    /// </summary>
    private void OnTableSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!e.HeightChanged || sender is not DataGrid grid) return;

        var header = grid.ColumnHeaderHeight > 0 ? grid.ColumnHeaderHeight : 36d;
        var row = double.IsNaN(grid.RowHeight) || grid.RowHeight <= 0 ? 44d : grid.RowHeight;

        var available = e.NewSize.Height - header;
        if (available < row) return;

        var wholeRows = Math.Max(1, (int)Math.Floor(available / row));
        var snapped = header + wholeRows * row;
        if (Math.Abs(grid.MaxHeight - snapped) > 0.5) grid.MaxHeight = snapped;
    }
}
