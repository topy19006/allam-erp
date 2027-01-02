using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace AllamErp.Wpf.Controls;

/// <summary>
/// التركيز بيرجع على الحقل اللي سبب الخطأ بعد ما رسالة الخطأ تظهر.
///
/// ليه: المستخدم بيدوس «حفظ»، الرسالة بتظهر تحت، والتركيز واقف مكانه — فيا إما يدوّر
/// على الحقل بعينه، يا إما يدوس «حفظ» تاني وهو فاكر نفسه في الحقل الغلط. الحقل الغلط
/// هو أول حاجة محتاجة تتصلّح، فالمؤشر بيروح عليه.
///
/// الطريقة (الأساس أولًا، والتحسين يزيد من غير ما نستنى حد):
/// <list type="number">
/// <item>لو العنصر اللي عليه السلوك عنده <c>ErrorFieldName</c> في الـDataContext — أو
/// <c>ErrorFocus.Field</c> مكتوبة في XAML — التركيز بيروح للحقل اللي اسمه كده
/// (بيتقارن بـ<see cref="AutomationProperties.Name"/> وبـ<see cref="FrameworkElement.Name"/> وبالـTag).</item>
/// <item>غير كده — أو الاسم مش موجود في الشاشة — التركيز بيروح **أول حقل إدخال**.
/// ده الأساس اللي بيشتغل من أول يوم على كل حوار، ومفيش ViewModel محتاج يتغيّر عشانه.</item>
/// </list>
///
/// ما بيسحبش التركيز تاني لو الرسالة اتغيّرت من نص لنص: المستخدم ممكن يكون بدأ يصلّح
/// الحقل، وسحب التركيز منه كل مرة بيكسر الكتابة.
/// </summary>
public static class ErrorFocus
{
    /// <summary>نص رسالة الخطأ (Binding على خاصية الرسالة في الـViewModel).</summary>
    public static readonly DependencyProperty MessageProperty = DependencyProperty.RegisterAttached(
        "Message", typeof(string), typeof(ErrorFocus), new PropertyMetadata(null, OnMessageChanged));

    public static void SetMessage(DependencyObject element, string? value) => element.SetValue(MessageProperty, value);

    public static string? GetMessage(DependencyObject element) => (string?)element.GetValue(MessageProperty);

    /// <summary>اسم الحقل اللي التركيز يروح عليه — اختياري، وبيكسب على <c>ErrorFieldName</c>.</summary>
    public static readonly DependencyProperty FieldProperty = DependencyProperty.RegisterAttached(
        "Field", typeof(string), typeof(ErrorFocus), new PropertyMetadata(null));

    public static void SetField(DependencyObject element, string? value) => element.SetValue(FieldProperty, value);

    public static string? GetField(DependencyObject element) => (string?)element.GetValue(FieldProperty);

    private static void OnMessageChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement root) return;
        if (string.IsNullOrWhiteSpace(e.NewValue as string)) return;

        // رسالة بتتغيّر من نص لنص: المستخدم بدأ يصلّح — مانسحبش التركيز منه تاني.
        if (!string.IsNullOrWhiteSpace(e.OldValue as string)) return;

        var field = GetField(root) ?? FieldFromDataContext(root);
        root.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => Focus(root, field)));
    }

    /// <summary>التحسين التدريجي: أي ViewModel بيعلن <c>ErrorFieldName</c> بياخده من غير أي XAML.</summary>
    private static string? FieldFromDataContext(FrameworkElement root) =>
        root.DataContext?.GetType()
            .GetProperty("ErrorFieldName", BindingFlags.Public | BindingFlags.Instance)
            ?.GetValue(root.DataContext) as string;

    private static void Focus(FrameworkElement root, string? field)
    {
        if (!root.IsVisible) return;

        var inputs = Descendants(root)
            .Where(element => element is FrameworkElement)
            .Cast<FrameworkElement>()
            .Where(element => element.IsVisible && element.IsEnabled && element.Focusable
                            && KeyboardNavigation.GetIsTabStop(element))
            .Where(IsInput)
            .ToList();

        FrameworkElement? target = null;
        if (!string.IsNullOrWhiteSpace(field))
            target = inputs.FirstOrDefault(input => Matches(input, field));

        target ??= inputs.FirstOrDefault();
        if (target is null) return;

        Keyboard.Focus(target);
        if (target is TextBox box) box.SelectAll();
    }

    private static bool Matches(FrameworkElement element, string field) =>
        string.Equals(AutomationProperties.GetName(element), field, StringComparison.Ordinal)
        || string.Equals(element.Name, field, StringComparison.Ordinal)
        || string.Equals(element.Tag as string, field, StringComparison.Ordinal);

    private static bool IsInput(FrameworkElement element) => element switch
    {
        TextBox box => !box.IsReadOnly,
        PasswordBox => true,
        ComboBox => true,
        DatePicker => true,
        _ => false
    };

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var nested in Descendants(child)) yield return nested;
        }
    }
}
