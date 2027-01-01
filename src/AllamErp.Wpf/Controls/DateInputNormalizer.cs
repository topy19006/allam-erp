using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using AllamErp.Shared;

namespace AllamErp.Wpf.Controls;

/// <summary>
/// بيحوّل الأرقام العربية-الهندية (٠-٩) والفارسية (۰-۹) لأسكي وقت الكتابة في خانة التاريخ.
///
/// ليه: <c>DatePicker</c> بيبارس النص بنفسه بثقافة الخانة، ومش بيفهم «٠١/٠١/٢٠٢٧» — فالمستخدم
/// بيكتب تاريخ صحيح والخانة بترجع للقيمة القديمة من غير ما تقول حاجة. التحويل بيحصل قبل ما
/// WPF يشوف الحرف، فالبارس العادي بيلاقي «01/01/2027» ويفهمها.
/// </summary>
public static class DateInputNormalizer
{
    public static readonly DependencyProperty NormalizeProperty =
        DependencyProperty.RegisterAttached("Normalize", typeof(bool), typeof(DateInputNormalizer),
            new PropertyMetadata(false, OnNormalizeChanged));

    public static void SetNormalize(DependencyObject element, bool value) => element.SetValue(NormalizeProperty, value);

    public static bool GetNormalize(DependencyObject element) => (bool)element.GetValue(NormalizeProperty);

    private static void OnNormalizeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not DatePickerTextBox box) return;

        box.PreviewTextInput -= OnPreviewTextInput;
        DataObject.RemovePastingHandler(box, OnPasting);

        if (e.NewValue is true)
        {
            box.PreviewTextInput += OnPreviewTextInput;
            DataObject.AddPastingHandler(box, OnPasting);
        }
    }

    private static void OnPreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        var normalized = ArabicInput.Normalize(e.Text);
        if (string.Equals(normalized, e.Text, StringComparison.Ordinal)) return;

        e.Handled = true;
        if (normalized.Length == 0) return;

        if (sender is DatePickerTextBox box)
        {
            var caret = box.CaretIndex;
            box.Text = box.Text.Insert(caret, normalized);
            box.CaretIndex = caret + normalized.Length;
        }
    }

    private static void OnPasting(object sender, DataObjectPastingEventArgs e)
    {
        if (!e.SourceDataObject.GetDataPresent(DataFormats.UnicodeText, true)) return;

        var text = e.SourceDataObject.GetData(DataFormats.UnicodeText) as string;
        var normalized = ArabicInput.Normalize(text);
        if (string.Equals(normalized, text, StringComparison.Ordinal)) return;

        e.DataObject = new DataObject(DataFormats.UnicodeText, normalized);
    }
}
