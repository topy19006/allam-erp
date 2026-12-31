using System.Windows;
using System.Windows.Controls;
using AllamErp.Wpf.Theme;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.Wpf.Views.Screens;

public partial class StockView : UserControl
{
    private readonly StockViewModel _viewModel;
    /// <summary>إزاحة ظهور الشريط — نفس إزاحة انتقال الشاشة في المحرك (١٢px).</summary>
    private const double BulkBarOffset = 12;

    private bool _bulkBarShown;

    public StockView(StockViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e) =>
        AllamErp.Wpf.Services.UiTask.Run(OnLoadedAsync, nameof(StockView));

    private async Task OnLoadedAsync()
    {
        Loaded -= OnLoaded;
        await _viewModel.LoadAsync();
    
    }

    /// <summary>
    /// الشريط الزجاجي بيظهر أول ما يبقى فيه صف محدد. التحديد نفسه هو مصدر الرقم —
    /// مفيش عدّاد جديد في الـViewModel، والحساب كله على الصفوف المعروضة.
    /// </summary>
    private void OnRowsSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var count = StockGrid.SelectedItems.Count;
        BulkCountText.Text = count switch
        {
            0 => "مفيش محدد",
            1 => "محدد واحد",
            2 => "محددين",
            _ => $"{count} محددين"
        };

        if (count > 0 && !_bulkBarShown)
        {
            _bulkBarShown = true;
            BulkBar.Visibility = Visibility.Visible;
            AnimateBulkBar(show: true);
        }
        else if (count == 0 && _bulkBarShown)
        {
            _bulkBarShown = false;
            AnimateBulkBar(show: false);
        }
    }

    private void OnClearSelection(object sender, RoutedEventArgs e) => StockGrid.UnselectAll();

    /// <summary>زر «صرف خامات» في الهيدر بينزّل على فورم الصرف ويحط المؤشر في الكمية.</summary>
    private void OnIssueClick(object sender, RoutedEventArgs e)
    {
        IssueCard.BringIntoView();
        IssueQtyBox.Focus();
    }

    /// <summary>
    /// حركة الشريط بسبرينج السطح (520/38 ≈ ٢٦٠ms) — Transform وOpacity بس، مفيش إعادة تخطيط.
    /// المحرك نفسه بيرجع لمدد v6 (90/140/220) لو «تقليل الحركة» مفعّل في ويندوز أو الجهاز بطيء
    /// أو عدّينا سقف الـ٤٠ عنصر متحرك — نفس الشكل بالظبط، المدة بس اللي تتغيّر.
    /// </summary>
    private void AnimateBulkBar(bool show)
    {
        if (!show)
        {
            // القفل بيتنادى مرة واحدة بعد ما الحركة تخلص، والشريط بيتشال من الشجرة
            // عشان مايغطّيش الجدول وهو مخفي.
            SpringMotion.Attach(BulkBar, SpringProperty.Opacity, 0, SpringProfile.Surface, 0, () =>
            {
                if (!_bulkBarShown) BulkBar.Visibility = Visibility.Collapsed;
            });
        }
        else
        {
            SpringMotion.Attach(BulkBar, SpringProperty.Opacity, 1, SpringProfile.Surface);
        }

        SpringMotion.Attach(BulkBar, SpringProperty.TranslateY, show ? 0 : BulkBarOffset,
            SpringProfile.Surface);
    }
}
