using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace AllamErp.Wpf.Shell;

/// <summary>
/// زر قفل ترتيب لوحة: بيقلب القفل ويحدّث شكله، وأي تغيير في القفل من مكان تاني
/// (كيبورد/إعدادات) بيوصل له من <see cref="WidgetBoard.LockChanged"/>.
/// </summary>
public partial class WidgetBoardLock : UserControl
{
    public static readonly DependencyProperty BoardProperty = DependencyProperty.Register(
        nameof(Board), typeof(string), typeof(WidgetBoardLock),
        new PropertyMetadata(null, (d, _) => ((WidgetBoardLock)d).Subscribe()));

    public WidgetBoardLock()
    {
        InitializeComponent();
        Loaded += (_, _) => Subscribe();
        Unloaded += (_, _) => WidgetBoard.LockChanged -= OnLockChanged;
    }

    /// <summary>مفتاح اللوحة اللي الزرار بيقفلها (نفس WidgetBoard.Board على الـItemsControl).</summary>
    public string? Board
    {
        get => (string?)GetValue(BoardProperty);
        set => SetValue(BoardProperty, value);
    }

    private void Subscribe()
    {
        WidgetBoard.LockChanged -= OnLockChanged;
        if (!string.IsNullOrWhiteSpace(Board)) WidgetBoard.LockChanged += OnLockChanged;
        Apply(string.IsNullOrWhiteSpace(Board) || WidgetBoard.IsBoardLocked(Board!));
    }

    private void OnLockChanged(string boardKey, bool locked)
    {
        if (!string.Equals(boardKey, Board, StringComparison.Ordinal)) return;
        Apply(locked);
    }

    private void OnClick(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(Board)) return;
        Apply(WidgetBoard.ToggleLocked(Board!));
    }

    private void Apply(bool locked)
    {
        // E72E قفل / E785 قفل مفتوح — نفس خط الأيقونات في البرنامج.
        Glyph.Text = locked ? "\uE785" : "\uE72E";
        ToolTip = locked
            ? "افتح ترتيب الكروت — بترجع لترتيبك المحفوظ"
            : "اقفل ترتيب الكروت — الواجهة ترجع للترتيب الافتراضي والمحفوظ بيفضل";
        AutomationProperties.SetName(Toggle, locked ? "فتح ترتيب الكروت" : "قفل ترتيب الكروت");
    }
}
