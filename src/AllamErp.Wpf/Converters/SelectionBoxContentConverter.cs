using System.Globalization;
using System.Windows.Data;

namespace AllamErp.Wpf.Converters;

/// <summary>
/// نص الصندوق المقفول في الكومبو.
/// WPF مابيعملش SelectionBoxItemTemplate لما الكومبو معرّف بـDisplayMemberPath، فالـContentPresenter
/// كان بيرسم القيمة الخام وToString بتاعها بيطلع اسم الكلاس (SublimationCustomerOption { Id = ... }).
/// القاعدة: لو فيه DisplayMemberPath نترجم عليه، ولو مفيش نسيب القيمة زي ما هي عشان الـItemTemplate يشتغل.
/// </summary>
public sealed class SelectionBoxContentConverter : IMultiValueConverter
{
    public object Convert(object?[] values, Type targetType, object? parameter, CultureInfo culture)
    {
        var item = values.Length > 0 ? values[0] : null;
        var path = values.Length > 1 ? values[1] as string : null;
        if (string.IsNullOrWhiteSpace(path)) return item ?? string.Empty;
        return ItemLabelConverter.Resolve(item, path);
    }

    public object[] ConvertBack(object? value, Type[] targetTypes, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
