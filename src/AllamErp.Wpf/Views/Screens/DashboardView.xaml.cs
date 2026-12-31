using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Media.Animation;
using AllamErp.Application.Services;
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
        var cards = stacked
            ? new FrameworkElement[] { HeroCard, AttentionCard, KpiGrid }
            : new FrameworkElement[] { HeroCard, KpiGrid, AttentionCard };
        for (var i = 0; i < cards.Length; i++)
        {
            if (cards[i] is null) continue;

            // القسم بقى جوه مكان ثابت (ContentControl) — الموضع بيتظبط على المكان مش على القسم.
            var target = SlotFor(cards[i]);
            Grid.SetRow(target, rows[i]);
            Grid.SetColumn(target, columns[i]);
            Grid.SetColumnSpan(target, span);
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
        await _viewModel.LoadAsync();

        // بعد ما تفضيلات الأقسام تتقري: بنلفّ كل قسم في مكانه ونطبّق الترتيب المحفوظ.
        BuildCardSlots();

        await _viewModel.LoadTodayPlanAsync();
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
    private void StaggerIn() => DashboardMotion.StaggerIn(new FrameworkElement?[]
    {
        PageHeader, HeroCard, KpiGrid, AttentionCard, ChartCard, OrdersCard, StagesCard, OverdueCard
    });

    // ---------- ترتيب أقسام النظرة العامة (البند ٣) ----------

    private IReadOnlyList<ContentControl> _cardSlots = Array.Empty<ContentControl>();

    /// <summary>
    /// بيلفّ التسعة أقسام في أماكنها (ContentControl لكل واحد) مرة واحدة، وبعد كده أي تغيير
    /// في ترتيب «تخصيص الكروت» بيعيد توزيعهم — الأماكن نفسها ما بتتحركش.
    /// </summary>
    private void BuildCardSlots()
    {
        if (_cardSlots.Count > 0) return;

        _cardSlots = DashboardCardSlotHost.Wrap(new (string Key, FrameworkElement? Card)[]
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
        });

        if (_cardSlots.Count == 0) return;

        // الـViewModel بيفضّي القايمة ويعيد تعبئتها بعد كل ترتيب أو إخفاء — فبنعيد التوزيع بعدها.
        _viewModel.CardPreferences.CollectionChanged += OnCardPreferencesChanged;
        ArrangeCardSlots();
    }

    private void OnCardPreferencesChanged(object? sender, NotifyCollectionChangedEventArgs e) =>
        Dispatcher.BeginInvoke(new Action(ArrangeCardSlots), System.Windows.Threading.DispatcherPriority.Loaded);

    /// <summary>بيوزّع الأقسام على الأماكن حسب ترتيب المستخدم المحفوظ.</summary>
    private void ArrangeCardSlots()
    {
        if (_cardSlots.Count == 0) return;

        var order = _viewModel.CardPreferences
            .OrderBy(card => card.SortOrder)
            .Select(card => card.Key)
            .ToList();

        DashboardCardSlotHost.Arrange(_cardSlots, order);
    }

    /// <summary>تشخيص: مين قاعد فين دلوقتي (٩ أماكن) — بيتطبع في أداة اللقطات للمراجعة.</summary>
    internal string DescribeCardSlots()
    {
        if (_cardSlots.Count == 0) return "slots=none";

        var parts = new List<string>(_cardSlots.Count);
        for (var index = 0; index < _cardSlots.Count; index++)
            parts.Add($"{index}:{DashboardCardSlotHost.KeyInSlot(_cardSlots, index)}");

        return string.Join(",", parts);
    }

    /// <summary>المكان اللي القسم قاعد فيه دلوقتي — أو القسم نفسه لو لسه ما اتلفّش.</summary>
    private FrameworkElement SlotFor(FrameworkElement card)
    {
        foreach (var slot in _cardSlots)
            if (ReferenceEquals(slot.Content, card)) return slot;

        return card;
    }
}
