using System.Globalization;
using System.Windows.Data;
using AllamErp.Shared;

namespace AllamErp.Wpf.Converters;

/// <summary>Displays a stored payment-method key in Arabic without changing the key.</summary>
public sealed class PaymentMethodToArabicConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        PaymentMethodLabels.ToArabic(value?.ToString());

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
