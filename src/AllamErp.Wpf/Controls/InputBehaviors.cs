using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace AllamErp.Wpf.Controls;

/// <summary>
/// سلوكيات إدخال مشتركة لشاشات المخزون والمشتريات:
/// Enter في صندوق البحث/الباركود بينفّذ أمر، والصندوق بيفضل فاضي وجاهز للمسح اللي بعده،
/// وتركيز تلقائي أول ما الشاشة تفتح عشان قارئ الباركود يكتب على طول.
/// </summary>
public static class InputBehaviors
{
    // ---------------- Enter command ----------------

    public static readonly DependencyProperty EnterCommandProperty = DependencyProperty.RegisterAttached(
        "EnterCommand", typeof(ICommand), typeof(InputBehaviors),
        new PropertyMetadata(null, OnEnterCommandChanged));

    public static void SetEnterCommand(DependencyObject element, ICommand? value) =>
        element.SetValue(EnterCommandProperty, value);

    public static ICommand? GetEnterCommand(DependencyObject element) =>
        (ICommand?)element.GetValue(EnterCommandProperty);

    /// <summary>لو 1، الصندوق بيفضل فاضي بعد Enter عشان يبقى جاهز للمسح اللي بعده.</summary>
    public static readonly DependencyProperty ClearOnEnterProperty = DependencyProperty.RegisterAttached(
        "ClearOnEnter", typeof(bool), typeof(InputBehaviors), new PropertyMetadata(true));

    public static void SetClearOnEnter(DependencyObject element, bool value) =>
        element.SetValue(ClearOnEnterProperty, value);

    public static bool GetClearOnEnter(DependencyObject element) => (bool)element.GetValue(ClearOnEnterProperty);

    private static void OnEnterCommandChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBox box) return;
        box.KeyDown -= BoxOnKeyDown;
        box.KeyDown += BoxOnKeyDown;
    }

    private static void BoxOnKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox box || e.Key != Key.Enter) return;

        var command = GetEnterCommand(box);
        var text = box.Text;
        if (command is not null && command.CanExecute(text))
        {
            command.Execute(text);
            e.Handled = true;
        }

        if (GetClearOnEnter(box))
        {
            box.Text = string.Empty;
            box.SelectAll();
        }
    }

    // ---------------- Focus on load ----------------

    public static readonly DependencyProperty FocusOnLoadProperty = DependencyProperty.RegisterAttached(
        "FocusOnLoad", typeof(bool), typeof(InputBehaviors), new PropertyMetadata(false, OnFocusOnLoadChanged));

    public static void SetFocusOnLoad(DependencyObject element, bool value) =>
        element.SetValue(FocusOnLoadProperty, value);

    public static bool GetFocusOnLoad(DependencyObject element) => (bool)element.GetValue(FocusOnLoadProperty);

    private static void OnFocusOnLoadChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element || e.NewValue is not true) return;
        element.Loaded += (_, _) =>
        {
            element.Focus();
            if (element is TextBox box) box.SelectAll();
        };
    }
}
