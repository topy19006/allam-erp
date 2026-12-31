using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using AllamErp.Wpf.Theme;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.Wpf.Views.Screens;

public partial class StockView : UserControl
{
    private readonly StockViewModel _viewModel;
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
    /// حركة الشريط: شفافية + إزاحة ١٢px بس (transform وopacity، مفيش إعادة تخطيط).
    /// مع «تقليل الحركة» في ويندوز بينزل ويطلع فورًا بنفس الشكل، من غير أي أنيميشن.
    /// </summary>
    private void AnimateBulkBar(bool show)
    {
        if (!MotionEngine.Enabled)
        {
            BulkBar.BeginAnimation(OpacityProperty, null);
            BulkBarShift.BeginAnimation(TranslateTransform.YProperty, null);
            BulkBar.Opacity = show ? 1 : 0;
            BulkBarShift.Y = show ? 0 : 12;
            if (!show) BulkBar.Visibility = Visibility.Collapsed;
            return;
        }

        var duration = (Duration)FindResource("DurCard");
        var ease = (EasingFunctionBase)FindResource("EaseOut");

        var fade = new DoubleAnimation
        {
            To = show ? 1 : 0,
            Duration = duration,
            EasingFunction = ease,
            FillBehavior = FillBehavior.HoldEnd
        };

        if (!show)
        {
            // القفل بيتحسب على آخر الحركة، والشريط بيتشال بعدها من الشجرة عشان مايغطّيش الجدول.
            fade.Completed += (_, _) =>
            {
                if (!_bulkBarShown) BulkBar.Visibility = Visibility.Collapsed;
            };
        }

        BulkBar.BeginAnimation(OpacityProperty, fade);
        BulkBarShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation
        {
            To = show ? 0 : 12,
            Duration = duration,
            EasingFunction = ease,
            FillBehavior = FillBehavior.HoldEnd
        });
    }
}
