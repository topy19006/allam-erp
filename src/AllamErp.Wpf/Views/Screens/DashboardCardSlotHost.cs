using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.Wpf.Views.Screens;

/// <summary>
/// بيوزّع أقسام الرئيسية على الأماكن الثابتة في الشاشة، وبيخلي المستخدم يسحب قسم ويحطه على قسم تاني.
/// <para>
/// كل قسم بيتلف في <see cref="Grid"/> في نفس مكانه بالظبط (بياخد `Grid.Row`/`Grid.Column`
/// والهامش والمحاذاة من القسم نفسه)، والقسم بيتحط جواه. بعد كده الترتيب بيبدّل **مين يقعد فين**:
/// الأماكن وعروضها وارتفاعاتها ما بتتغيّرش، فشكل الصفحة اللي محمد وافق عليه بيفضل زي ما هو.
/// </para>
/// السحب بيبدأ من أي جزء في القسم مش تفاعلي (عنوان، رقم، مساحة فاضية)، والضغط على زرار أو
/// جدول أو مربع نص بيفضل زي ما هو — عشان السحب ما يلغيش ضغطة عادية.
/// </summary>
internal sealed class DashboardCardSlotHost
{
    private const double DragOpacity = 0.55;

    private readonly List<Slot> _slots = new();
    private readonly Action<string, string> _onDrop;

    private Slot? _pressedSlot;
    private Point _pressPoint;
    private DependencyObject? _pressSource;
    private string? _dragKey;

    private Slot? _hot;
    private Slot? _previewFrom;
    private Slot? _previewTo;
    private Transform? _previewOriginalTransform;
    private Effect? _previewOriginalEffect;

    private DashboardCardSlotHost(Action<string, string> onDrop) => _onDrop = onDrop;

    /// <summary>أماكن الشاشة بترتيب <paramref name="cards"/> — فاضية لو أي قسم مش جاهز.</summary>
    public IReadOnlyList<FrameworkElement> Frames => _slots.Select(slot => (FrameworkElement)slot.Frame).ToList();

    /// <summary>المكان اللي شايل القسم <paramref name="key"/> (أو <c>null</c> لو مش موجود).</summary>
    public FrameworkElement? FrameOf(string key) =>
        _slots.FirstOrDefault(slot => string.Equals(slot.Key, key, StringComparison.Ordinal))?.Frame;

    /// <summary>
    /// بيلفّ كل قسم في مكانه. بيرجّع <c>null</c> لو أي قسم مش جاهز (ساعتها الشاشة بتفضل زي ما هي).
    /// </summary>
    public static DashboardCardSlotHost? Build(IReadOnlyList<(string Key, FrameworkElement? Card)> cards,
        Action<string, string> onDrop)
    {
        foreach (var (key, card) in cards)
        {
            if (string.IsNullOrWhiteSpace(key) || card is null) return null;
            if (card.Parent is not Panel parent) return null;
            if (parent.Children.IndexOf(card) < 0) return null;
        }

        var host = new DashboardCardSlotHost(onDrop);
        host.WrapAll(cards);
        return host;
    }

    /// <summary>بيلفّ الأقسام في أماكنها وبيوصل أحداث السحب على كل مكان.</summary>
    private void WrapAll(IReadOnlyList<(string Key, FrameworkElement? Card)> cards)
    {
        foreach (var (key, card) in cards)
        {
            var parent = (Panel)card!.Parent;
            var index = parent.Children.IndexOf(card);

            var highlight = new Border
            {
                BorderThickness = new Thickness(2),
                CornerRadius = new CornerRadius(18),
                BorderBrush = AccentBrush(card),
                Background = Brushes.Transparent,
                IsHitTestVisible = false,
                Visibility = Visibility.Collapsed
            };

            var frame = new Grid
            {
                Tag = key,
                Background = Brushes.Transparent,
                AllowDrop = true,
                Margin = card.Margin,
                HorizontalAlignment = card.HorizontalAlignment,
                VerticalAlignment = card.VerticalAlignment
            };
            Grid.SetRow(frame, Grid.GetRow(card));
            Grid.SetColumn(frame, Grid.GetColumn(card));
            Grid.SetRowSpan(frame, Grid.GetRowSpan(card));
            Grid.SetColumnSpan(frame, Grid.GetColumnSpan(card));

            // المسافات بقت على المكان مش على القسم، فأي قسم ييجي هنا بياخد نفس الإيقاع.
            card.Margin = new Thickness(0);
            card.Tag = key;

            parent.Children.RemoveAt(index);
            parent.Children.Insert(index, frame);
            frame.Children.Add(card);
            frame.Children.Add(highlight);

            var slot = new Slot(key, frame, card, highlight);
            frame.PreviewMouseLeftButtonDown += (_, e) => OnPress(slot, e);
            frame.PreviewMouseMove += (_, e) => OnMove(slot, e);
            frame.DragOver += (_, e) => OnDragOver(slot, e);
            frame.DragLeave += (_, e) => OnDragLeave(slot, e);
            frame.Drop += (_, e) => OnDrop(slot, e);
            AutomationProperties.SetHelpText(frame, "اسحب القسم ده وحطه على قسم تاني عشان تغيّر مكانه — الترتيب بيتحفظ لحسابك.");

            _slots.Add(slot);
        }
    }

    /// <summary>بيحط كل قسم في مكانه حسب ترتيب المستخدم المحفوظ.</summary>
    public void Arrange(IReadOnlyList<string> orderedKeys)
    {
        if (_slots.Count == 0) return;

        var cards = _slots.ToDictionary(slot => slot.Key, slot => slot.Card, StringComparer.Ordinal);
        var assignments = DashboardCardSlots.Assign(_slots.Select(slot => slot.Key).ToList(), orderedKeys);
        if (assignments.Count != _slots.Count) return;

        // بنفضّي الأماكن الأول (العنصر ما يبقاش له أبين)، وبعدين نحط كل قسم في مكانه الجديد.
        foreach (var slot in _slots)
            if (slot.Frame.Children.Contains(slot.Card)) slot.Frame.Children.Remove(slot.Card);

        for (var index = 0; index < _slots.Count; index++)
        {
            if (!cards.TryGetValue(assignments[index], out var card)) continue;
            _slots[index].Frame.Children.Insert(0, card);
        }
    }

    /// <summary>مين قاعد فين دلوقتي — بيتطبع في أداة اللقطات كدليل.</summary>
    public string Describe() =>
        string.Join(",", _slots.Select((slot, index) => $"{index}:{KeyIn(index)}"));

    /// <summary>
    /// مفتاح القسم اللي قاعد في المكان رقم <paramref name="index"/> دلوقتي — بنقرا الطفل الفعلي
    /// جوه المكان مش القسم اللي المكان اتبني بيه، وإلا التشخيص بيفضل يقول الترتيب القديم بعد أي ترتيب.
    /// </summary>
    private string? KeyIn(int index)
    {
        if (index < 0 || index >= _slots.Count) return null;
        var children = _slots[index].Frame.Children;
        return children.Count > 0 && children[0] is FrameworkElement card ? card.Tag as string : null;
    }

    // ===================== السحب والإفلات =====================

    private void OnPress(Slot slot, MouseButtonEventArgs e)
    {
        _pressedSlot = slot;
        _pressPoint = e.GetPosition(null);
        _pressSource = e.OriginalSource as DependencyObject;
    }

    private void OnMove(Slot slot, MouseEventArgs e)
    {
        // مؤشر السحب بيبان على الأجزاء اللي السحب بيشتغل منها بس — مش فوق زرار أو جدول.
        var source = e.OriginalSource as DependencyObject;
        if (source is not null)
            slot.Frame.Cursor = IsInteractive(source, slot.Frame) ? null : Cursors.SizeAll;

        if (e.LeftButton != MouseButtonState.Pressed) return;

        // السحب بيبدأ من المكان اللي اتضغط عليه، حتى لو المؤشر خرج منه في أول حركة.
        var pressed = _pressedSlot;
        if (pressed is null) return;
        if (_pressSource is null || IsInteractive(_pressSource, pressed.Frame)) return;

        var delta = e.GetPosition(null) - _pressPoint;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        _dragKey = pressed.Key;
        _pressedSlot = null;
        pressed.Card.Opacity = DragOpacity;
        try
        {
            DragDrop.DoDragDrop(pressed.Frame, pressed.Key, DragDropEffects.Move);
        }
        finally
        {
            pressed.Card.Opacity = 1;
            _dragKey = null;
            ClearHot();
        }
    }

    private void OnDragOver(Slot slot, DragEventArgs e)
    {
        var key = DraggedKey(e);
        if (key is null || string.Equals(key, slot.Key, StringComparison.Ordinal))
        {
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            return;
        }

        SetHot(slot);
        e.Effects = DragDropEffects.Move;
        e.Handled = true;
    }

    private void OnDragLeave(Slot slot, DragEventArgs e)
    {
        if (ReferenceEquals(_hot, slot)) ClearHot();
    }

    private void OnDrop(Slot slot, DragEventArgs e)
    {
        ClearHot();
        e.Handled = true;

        var key = DraggedKey(e);
        if (key is null || string.Equals(key, slot.Key, StringComparison.Ordinal)) return;
        _onDrop(key, slot.Key);
    }

    private string? DraggedKey(DragEventArgs e) =>
        e.Data.GetDataPresent(DataFormats.StringFormat)
            ? e.Data.GetData(DataFormats.StringFormat) as string
            : _dragKey;

    private void SetHot(Slot slot)
    {
        if (ReferenceEquals(_hot, slot)) return;
        ClearHot();
        slot.Highlight.Visibility = Visibility.Visible;
        _hot = slot;
    }

    private void ClearHot()
    {
        if (_hot is null) return;
        _hot.Highlight.Visibility = Visibility.Collapsed;
        _hot = null;
    }

    /// <summary>
    /// الضغط جوه زرار/جدول/مربع نص/سكرول مش بداية سحب — عشان السحب ما يلغيش استخدام عادي للكارت.
    /// </summary>
    private static bool IsInteractive(DependencyObject source, FrameworkElement stopAt)
    {
        for (var node = source; node is not null && !ReferenceEquals(node, stopAt); node = ParentOf(node))
        {
            if (node is ButtonBase or TextBoxBase or PasswordBox or ComboBox or ScrollBar or Thumb
                or DataGrid or ScrollViewer) return true;
        }

        return false;
    }

    private static DependencyObject? ParentOf(DependencyObject node) =>
        node is Visual or System.Windows.Media.Media3D.Visual3D
            ? VisualTreeHelper.GetParent(node) ?? LogicalTreeHelper.GetParent(node)
            : LogicalTreeHelper.GetParent(node);

    // ===================== معاينة السحب للقطات =====================

    /// <summary>
    /// بيمثّل سحب شغال بين مكانين لحد نسبة <paramref name="progress"/> — القسم المرفوع بيطلع شفاف
    /// وبظل وبيمشي ناحية المكان التاني، والمكان اللي تحته بيتحدد. نفس اللي بيحصل في السحب الحقيقي.
    /// </summary>
    public bool PreviewDrag(int fromSlot, int toSlot, double progress)
    {
        if (fromSlot < 0 || toSlot < 0) return false;
        if (fromSlot >= _slots.Count || toSlot >= _slots.Count) return false;
        if (fromSlot == toSlot) return false;

        ResetPreview();

        var from = _slots[fromSlot];
        var to = _slots[toSlot];

        var offset = to.Frame.TranslatePoint(new Point(0, 0), from.Frame);
        var ratio = Math.Clamp(progress, 0, 1);

        _previewOriginalTransform = from.Card.RenderTransform;
        _previewOriginalEffect = from.Card.Effect;
        from.Card.RenderTransform = new TranslateTransform(offset.X * ratio, offset.Y * ratio);
        from.Card.Opacity = 0.7;
        from.Card.Effect = new DropShadowEffect
        {
            BlurRadius = 28,
            ShadowDepth = 8,
            Direction = 270,
            Opacity = 0.26,
            Color = Colors.Black
        };
        Panel.SetZIndex(from.Frame, 1000);
        to.Highlight.Visibility = Visibility.Visible;

        _previewFrom = from;
        _previewTo = to;
        return true;
    }

    /// <summary>بيثبّت المعاينة: بيرجّع الشكل لطبيعته وبينفّذ نفس اللي الإفلات بيعمله.</summary>
    public bool CommitPreviewDrag()
    {
        if (_previewFrom is null || _previewTo is null) return false;

        var from = _previewFrom.Key;
        var to = _previewTo.Key;
        ResetPreview();
        _onDrop(from, to);
        return true;
    }

    private void ResetPreview()
    {
        if (_previewFrom is not null)
        {
            _previewFrom.Card.RenderTransform = _previewOriginalTransform;
            _previewFrom.Card.Effect = _previewOriginalEffect;
            _previewFrom.Card.Opacity = 1;
            Panel.SetZIndex(_previewFrom.Frame, 0);
        }

        if (_previewTo is not null) _previewTo.Highlight.Visibility = Visibility.Collapsed;

        _previewFrom = null;
        _previewTo = null;
        _previewOriginalTransform = null;
        _previewOriginalEffect = null;
    }

    private static Brush AccentBrush(FrameworkElement element) =>
        element.TryFindResource("PrimaryBrush") as Brush ?? new SolidColorBrush(Color.FromRgb(0x0E, 0x6B, 0x4E));

    private sealed record Slot(string Key, Grid Frame, FrameworkElement Card, Border Highlight);
}
