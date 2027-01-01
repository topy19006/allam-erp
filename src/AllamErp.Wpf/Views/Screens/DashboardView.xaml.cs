using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Media.Animation;
using AllamErp.Application.Services;
using AllamErp.Wpf.Controls;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.Wpf.Views.Screens;

public partial class DashboardView : UserControl
{
    private readonly DashboardViewModel _viewModel;

    public DashboardView(DashboardViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        Loaded += OnLoaded;
        SizeChanged += (_, _) => ApplyResponsiveColumns();
    }

    /// <summary>كروت KPI: ٤ على العريض، ٢ في النص، ١ على الضيق — بدل ٤ ثابتة دايمًا.</summary>
    private void ApplyResponsiveColumns()
    {
        var width = ActualWidth;
        _viewModel.KpiColumns = width >= 1180 ? 4 : width >= 820 ? 2 : 1;
        ApplyOverviewStack(width < 1200);
    }

    /// <summary>
    /// صف النظرة العامة: على نافذة أضيق من ١٢٠٠ بكسل التلاتة (كارت المبيعات + كروت KPI + محتاج
    /// انتباهك) بيترتبوا فوق بعض في ٣ صفوف بدل ٣ أعمدة — عشان كارت KPI ياخد العرض الكامل والرقم
    /// يدخل من غير قص. فوق ١٢٠٠ كل حاجة زي ما هي (صف واحد بثلاث أعمدة).
    /// </summary>
    private void ApplyOverviewStack(bool stacked)
    {
        if (OverviewRow is null) return;
        // الترتيب في الوضع المتراص: التنبيهات (أكشن) فوق أرقام KPI (مرجع).
        var rows = stacked ? new[] { 0, 1, 2 } : new[] { 0, 0, 0 };
        var columns = stacked ? new[] { 0, 0, 0 } : new[] { 0, 1, 2 };
        var span = stacked ? 3 : 1;
        // الموضع بيتظبط على **المكان** (أول مكانين بعد الكارت الغامق)، مش على القسم اللي فيه.
        // لو ظبطناه على القسم، أي ترتيب محفوظ بيتلغي لما الشاشة تتغيّر — والقسمين يركبوا فوق بعض.
        var kpiSlot = _cardSlots?.FrameOf("kpis") ?? (FrameworkElement?)KpiGrid;
        var attentionSlot = _cardSlots?.FrameOf("decisions") ?? (FrameworkElement?)AttentionCard;

        var cards = stacked
            ? new FrameworkElement?[] { HeroCard, attentionSlot, kpiSlot }
            : new FrameworkElement?[] { HeroCard, kpiSlot, attentionSlot };
        for (var i = 0; i < cards.Length; i++)
        {
            if (cards[i] is null) continue;
            Grid.SetRow(cards[i]!, rows[i]);
            Grid.SetColumn(cards[i]!, columns[i]);
            Grid.SetColumnSpan(cards[i]!, span);
        }

        ApplyHeroCompact(stacked);
    }

    /// <summary>
    /// الكارت الغامق في الوضع المتراص: هدف الشهر بيتنقل جنب الرقم الكبير (بدل ما ياخد صف لوحده
    /// تحت)، والمسافات بتضيق — فالكارت بيبقى شريط مضغوط مش كارت نصه فاضي.
    /// </summary>
    private void ApplyHeroCompact(bool compact)
    {
        if (HeroGoalPanel is null || HeroGoalInline is null || HeroGoalBottom is null) return;

        var target = compact ? (Panel)HeroGoalInline : HeroGoalBottom;
        if (!ReferenceEquals(HeroGoalPanel.Parent, target))
        {
            (HeroGoalPanel.Parent as Panel)?.Children.Remove(HeroGoalPanel);
            target.Children.Add(HeroGoalPanel);
        }
        HeroGoalBottom.Margin = compact ? new Thickness(0) : new Thickness(0, 18, 0, 0);
        HeroGoalPanel.Margin = compact ? new Thickness(0) : new Thickness(0);
        // الحاوية اللي شايلة بلوك الهدف في الوضع المضغوط لازم تتفتح، وإلا البلوك بيتنقل جوه حاوية مقفولة ويختفي.
        HeroGoalInline.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
        HeroGoalInline.MinWidth = compact ? 220 : 0;
        if (HeroStats is not null) HeroStats.Margin = compact ? new Thickness(0, 10, 0, 0) : new Thickness(0, 18, 0, 0);
    }

    private void OnLoaded(object sender, RoutedEventArgs e) =>
        AllamErp.Wpf.Services.UiTask.Run(OnLoadedAsync, nameof(DashboardView));

    private async Task OnLoadedAsync()
    {
        Loaded -= OnLoaded;
        // خطة اليوم بقت جوه LoadAsync: نفس حالة التحميل، فالشاشة مش بتفضل نصها فاضي.
        await _viewModel.LoadAsync();

        // بعد ما تفضيلات الأقسام تتقري: بنلفّ كل قسم في مكانه ونطبّق الترتيب المحفوظ.
        BuildCardSlots();

        StaggerIn();
    
    }

    // ---------- بند ٤٦: سحب وإفلات كروت الرئيسية ----------

    private Point _dragStart;
    private CardPreferenceRow? _dragged;

    private void Card_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragStart = e.GetPosition(null);
        _dragged = (sender as FrameworkElement)?.DataContext as CardPreferenceRow;
    }

    private void Card_MouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _dragged is null) return;
        var delta = e.GetPosition(null) - _dragStart;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        if (sender is FrameworkElement element)
            DragDrop.DoDragDrop(element, _dragged, DragDropEffects.Move);
    }

    private void Card_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = _dragged is null ? DragDropEffects.None : DragDropEffects.Move;
        e.Handled = true;
    }

    private void Card_Drop(object sender, DragEventArgs e) => AllamErp.Wpf.Services.UiTask.Run(async () =>
    {
        if (_dragged is null) return;
        if ((sender as FrameworkElement)?.DataContext is not CardPreferenceRow target) return;

        var from = _dragged;
        _dragged = null;
        if (ReferenceEquals(from, target)) return;

        await _viewModel.MoveCardToAsync(from.Key, target.SortOrder);
    }, "Dashboard");

    /// <summary>الكروت بتدخل واحدة ورا التانية (سبرينج A) — Transform وOpacity بس.</summary>
    private void StaggerIn() => EntranceMotion.PlayItems(new FrameworkElement?[]
    {
        PageHeader, HeroCard, KpiGrid, AttentionCard, ChartCard, OrdersCard, StagesCard, OverdueCard
    });

    // ---------- ترتيب أقسام النظرة العامة بالسحب ----------

    private DashboardCardSlotHost? _cardSlots;

    /// <summary>
    /// بيلفّ التسعة أقسام في أماكنهم (مكان لكل قسم) مرة واحدة، وبعد كده أي تغيير في ترتيب
    /// «تخصيص الكروت» بيعيد توزيعهم — الأماكن نفسها ما بتتحركش، اللي بيتغيّر مين قاعد فين.
    /// </summary>
    private void BuildCardSlots()
    {
        if (_cardSlots is not null) return;

        _cardSlots = DashboardCardSlotHost.Build(new (string Key, FrameworkElement? Card)[]
        {
            ("kpis", KpiGrid),
            ("decisions", AttentionCard),
            ("production", ChartCard),
            ("orders", OrdersCard),
            ("overdue", OverdueCard),
            ("treasury", TreasuryCard),
            ("goal", GoalCard),
            ("operations", OperationsCard),
            ("materials", MaterialsCard)
        }, OnCardDropped);

        if (_cardSlots is null) return;

        // الـViewModel بيفضّي القايمة ويعيد تعبئتها بعد كل ترتيب أو إخفاء — فبنعيد التوزيع بعدها.
        _viewModel.CardPreferences.CollectionChanged += OnCardPreferencesChanged;
        ArrangeCardSlots();
        ApplyOverviewStack(ActualWidth > 0 && ActualWidth < 1200);
    }

    private void OnCardPreferencesChanged(object? sender, NotifyCollectionChangedEventArgs e) =>
        Dispatcher.BeginInvoke(new Action(ArrangeCardSlots), System.Windows.Threading.DispatcherPriority.Loaded);

    /// <summary>بيوزّع الأقسام على الأماكن حسب ترتيب المستخدم المحفوظ.</summary>
    private void ArrangeCardSlots()
    {
        if (_cardSlots is null) return;
        _cardSlots.Arrange(_viewModel.CardPreferences.OrderBy(card => card.SortOrder).Select(card => card.Key).ToList());
    }

    /// <summary>قسم اتحط على قسم تاني: الترتيب بيتحفظ لحساب المستخدم وبعدين الشاشة بتتوزّع تاني.</summary>
    private void OnCardDropped(string fromKey, string toKey)
    {
        var order = _viewModel.CardPreferences.OrderBy(card => card.SortOrder).Select(card => card.Key).ToList();
        var target = DashboardCardSlots.TargetIndexFor(order, toKey);
        if (target < 0) return;

        AllamErp.Wpf.Services.UiTask.Run(async () => await _viewModel.MoveCardToAsync(fromKey, target), "Dashboard");
    }

    /// <summary>تشخيص: مين قاعد فين دلوقتي (٩ أماكن) — بيتطبع في أداة اللقطات للمراجعة.</summary>
    internal string DescribeCardSlots() => _cardSlots?.Describe() ?? "slots=none";

    /// <summary>معاينة سحب قسم لقسم تاني لحد نسبة معيّنة — للقطات بس.</summary>
    internal bool PreviewCardDrag(int fromSlot, int toSlot, double progress) =>
        _cardSlots?.PreviewDrag(fromSlot, toSlot, progress) ?? false;

    /// <summary>تثبيت المعاينة: بينفّذ نفس اللي الإفلات بيعمله (حفظ + إعادة توزيع).</summary>
    internal bool CommitCardDrag() => _cardSlots?.CommitPreviewDrag() ?? false;
}
