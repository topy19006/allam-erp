using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace AllamErp.Wpf.Controls;

/// <summary>
/// سلوكيات حقول الإدخال المشتركة.
/// NumericOnly: بيمنع الحروف في خانات الأرقام والكميات والأسعار (كتابة ولصق)،
/// وبيسمح بالأرقام العربية والإنجليزية والعلامة العشرية والفاصلة والسالب.
/// </summary>
public static class Input
{
    public static readonly DependencyProperty NumericOnlyProperty = DependencyProperty.RegisterAttached(
        "NumericOnly", typeof(bool), typeof(Input), new PropertyMetadata(false, OnNumericOnlyChanged));

    public static void SetNumericOnly(DependencyObject element, bool value) => element.SetValue(NumericOnlyProperty, value);

    public static bool GetNumericOnly(DependencyObject element) => (bool)element.GetValue(NumericOnlyProperty);

    private static readonly Regex Allowed = new(@"^[0-9٠-٩.,\-]+$", RegexOptions.Compiled);

    private static void OnNumericOnlyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBox box) return;

        if (e.NewValue is true)
        {
            box.PreviewTextInput += OnPreviewTextInput;
            DataObject.AddPastingHandler(box, OnPaste);
        }
        else
        {
            box.PreviewTextInput -= OnPreviewTextInput;
            DataObject.RemovePastingHandler(box, OnPaste);
        }
    }

    private static void OnPreviewTextInput(object sender, TextCompositionEventArgs e) =>
        e.Handled = !Allowed.IsMatch(e.Text);

    private static void OnPaste(object sender, DataObjectPastingEventArgs e)
    {
        if (!e.SourceDataObject.GetDataPresent(DataFormats.UnicodeText)) return;
        if (e.SourceDataObject.GetData(DataFormats.UnicodeText) is string text && !Allowed.IsMatch(text))
            e.CancelCommand();
    }
}
