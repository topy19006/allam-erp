using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace AllamErp.Wpf.Controls.ProdHr;

/// <summary>
/// إدخال بالكيبورد: Enter ينقل للخلية اللي بعدها، والرقم بيتحدد كله أول ما الخلية تتفتح
/// عشان تكتب على طول من غير ما تمسح اللي مكتوب.
/// </summary>
public static class GridKeyboard
{
    public static readonly DependencyProperty EnterAdvancesProperty = DependencyProperty.RegisterAttached(
        "EnterAdvances", typeof(bool), typeof(GridKeyboard), new PropertyMetadata(false, OnEnterChanged));

    public static readonly DependencyProperty SelectAllOnFocusProperty = DependencyProperty.RegisterAttached(
        "SelectAllOnFocus", typeof(bool), typeof(GridKeyboard), new PropertyMetadata(false, OnSelectChanged));

    public static void SetEnterAdvances(DependencyObject element, bool value) => element.SetValue(EnterAdvancesProperty, value);
    public static bool GetEnterAdvances(DependencyObject element) => (bool)element.GetValue(EnterAdvancesProperty);

    public static void SetSelectAllOnFocus(DependencyObject element, bool value) => element.SetValue(SelectAllOnFocusProperty, value);
    public static bool GetSelectAllOnFocus(DependencyObject element) => (bool)element.GetValue(SelectAllOnFocusProperty);

    private static void OnEnterChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBox box) return;
        box.PreviewKeyDown -= OnPreviewKeyDown;
        if (e.NewValue is true) box.PreviewKeyDown += OnPreviewKeyDown;
    }

    private static void OnSelectChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBox box) return;
        box.GotKeyboardFocus -= OnGotFocus;
        box.PreviewMouseLeftButtonDown -= OnPreviewMouseDown;
        if (e.NewValue is true)
        {
            box.GotKeyboardFocus += OnGotFocus;
            box.PreviewMouseLeftButtonDown += OnPreviewMouseDown;
        }
    }

    private static void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Return)) return;
        if (sender is not UIElement element) return;

        element.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
        e.Handled = true;
    }

    private static void OnGotFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is TextBox box) box.Dispatcher.BeginInvoke(new Action(box.SelectAll));
    }

    private static void OnPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not TextBox box || box.IsKeyboardFocusWithin) return;
        box.Focus();
        e.Handled = true;
        box.SelectAll();
    }
}
