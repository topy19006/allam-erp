using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace AllamErp.Wpf.Controls;

/// <summary>
/// تقارير القسم ٩ بتبني أعمدتها من الداتا وقت التشغيل، فمالهاش أعمدة مكتوبة في XAML
/// ينفع يتحط عليها <c>NumericCell</c>. الخاصية دي بتلزق الستايل على أي عمود رقمي
/// أول ما يتولّد: بالاسم لو الاسم معروف، وإلا بقراءة أول قيم في العمود.
/// تصميم بس — مش بتغيّر الأعمدة ولا الداتا ولا الترتيب.
/// </summary>
public static class NumericColumns
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(NumericColumns), new PropertyMetadata(false, OnEnabledChanged));

    public static void SetEnabled(DependencyObject element, bool value) => element.SetValue(EnabledProperty, value);

    public static bool GetEnabled(DependencyObject element) => (bool)element.GetValue(EnabledProperty);

    private static readonly string[] NumericWords =
    {
        "مبلغ", "قيمة", "ج.م", "٪", "عدد", "كمية", "قطعة", "تكلفة", "ربح", "هامش", "سعر",
        "إجمالي", "الصافي", "أيام", "يوم", "رصيد", "مستحق", "سداد", "تحصيل", "متوسط", "فرق"
    };

    private static void OnEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not DataGrid grid) return;
        grid.AutoGeneratingColumn -= OnAutoGeneratingColumn;
        if (e.NewValue is true) grid.AutoGeneratingColumn += OnAutoGeneratingColumn;
    }

    private static void OnAutoGeneratingColumn(object? sender, DataGridAutoGeneratingColumnEventArgs e)
    {
        // ده ستايل عمود بس — لو أي حاجة غريبة في الداتا، العمود يفضل زي ما هو ومش بنكسر الشاشة
        try
        {
            if (sender is not DataGrid grid) return;
            if (e.Column is not DataGridTextColumn column) return;
            if (!LooksNumeric(grid, e.PropertyName)) return;

            if (grid.TryFindResource("NumericCell") is Style cell) column.ElementStyle = cell;
            if (grid.TryFindResource("NumericCellEditor") is Style editor) column.EditingElementStyle = editor;
        }
        catch (Exception)
        {
            // تجاهل: أسوأ حالة إن العمود يظهر بنص عادي
        }
    }

    private static bool LooksNumeric(DataGrid grid, string name)
    {
        foreach (var word in NumericWords)
            if (name.Contains(word, StringComparison.Ordinal)) return true;

        if (grid.ItemsSource is not System.Data.DataView view || view.Count == 0) return false;

        var checkedRows = 0;
        foreach (System.Data.DataRowView row in view)
        {
            var text = row[name]?.ToString();
            if (string.IsNullOrWhiteSpace(text) || text == "—") continue;
            if (!IsNumber(text)) return false;
            if (++checkedRows == 5) break;
        }

        return checkedRows > 0;
    }

    private static bool IsNumber(string text)
    {
        var trimmed = text.Trim().TrimEnd('٪', '%', '\u00A0', ' ');
        return double.TryParse(trimmed, NumberStyles.Number, CultureInfo.InvariantCulture, out _);
    }
}
