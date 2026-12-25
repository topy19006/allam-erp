using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AllamErp.Shared;

namespace AllamErp.Wpf.Controls;

/// <summary>
/// سلوكيات حقول الإدخال المشتركة.
/// NumericOnly: بيمنع الحروف في خانات الأرقام والكميات والأسعار (كتابة ولصق)،
/// وبيسمح بالأرقام العربية والإنجليزية والعلامة العشرية والفاصلة والسالب.
///
/// والأهم: بيطبّع الأرقام العربية-الهندية (٥٠٠) والفاصلة العربية (٫) للاتيني وقت الكتابة
/// واللصق وخروج المؤشر من الحقل. من غير التطبيع ده، «٥٠٠» بتوصل للـViewModel كنص
/// و`decimal.TryParse` بـInvariantCulture بيرفضها، فالحقل بيتحول صفر بصمت.
/// </summary>
public static class Input
{
    public static readonly DependencyProperty NumericOnlyProperty = DependencyProperty.RegisterAttached(
        "NumericOnly", typeof(bool), typeof(Input), new PropertyMetadata(false, OnNumericOnlyChanged));

    public static void SetNumericOnly(DependencyObject element, bool value) => element.SetValue(NumericOnlyProperty, value);

    public static bool GetNumericOnly(DependencyObject element) => (bool)element.GetValue(NumericOnlyProperty);

    private static readonly Regex Allowed = new(@"^[0-9٠-٩۰-۹.,٫٬\-]+$", RegexOptions.Compiled);

    private static void OnNumericOnlyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBox box) return;

        if (e.NewValue is true)
        {
            box.PreviewTextInput += OnPreviewTextInput;
            box.LostFocus += OnLostFocus;
            DataObject.AddPastingHandler(box, OnPaste);
        }
        else
        {
            box.PreviewTextInput -= OnPreviewTextInput;
            box.LostFocus -= OnLostFocus;
            DataObject.RemovePastingHandler(box, OnPaste);
        }
    }

    /// <summary>
    /// الحرف اللي المستخدم بيطبعه: العربي بيتقبل، بس بيتكتب لاتيني في الخانة على طول،
    /// فالنص اللي بيوصل للـBinding لاتيني من أول حرف. المؤشر بيفضل في مكانه.
    /// </summary>
    private static void OnPreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        if (sender is not TextBox box) return;

        var typed = e.Text;
        if (!Allowed.IsMatch(typed))
        {
            e.Handled = true;
            return;
        }

        if (!ArabicNumbers.HasArabicDigits(typed) && typed.IndexOfAny(new[] { '\u066B', '\u066C' }) < 0) return;

        e.Handled = true;
        var normalized = ArabicNumbers.Normalize(typed);
        var caret = box.CaretIndex;
        box.Text = box.Text.Insert(caret, normalized);
        box.CaretIndex = caret + normalized.Length;
    }

    private static void OnPaste(object sender, DataObjectPastingEventArgs e)
    {
        if (!e.SourceDataObject.GetDataPresent(DataFormats.UnicodeText)) return;
        if (e.SourceDataObject.GetData(DataFormats.UnicodeText) is not string text) return;

        if (!Allowed.IsMatch(text))
        {
            e.CancelCommand();
            return;
        }

        // اللصق بيتطبع عربي زي ما هو، وبعدين بيتحول لاتيني — بدل ما نرفضه.
        var normalized = ArabicNumbers.Normalize(text);
        if (normalized == text) return;

        e.CancelCommand();
        if (sender is TextBox box)
        {
            var caret = box.CaretIndex;
            box.Text = box.Text.Insert(caret, normalized);
            box.CaretIndex = caret + normalized.Length;
        }
    }

    /// <summary>
    /// خروج المؤشر من الحقل: تطبيع النص كله. بيغطي الحالات اللي مابتمرّش على PreviewTextInput،
    /// زي القيمة اللي بتتحمّل من مسودة قديمة أو IME أو تحرير برمجي.
    /// </summary>
    private static void OnLostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is not TextBox box) return;
        var normalized = ArabicNumbers.Normalize(box.Text);
        if (normalized == box.Text) return;

        var caret = box.CaretIndex;
        box.Text = normalized;
        box.CaretIndex = Math.Min(caret, box.Text.Length);
    }
}
