using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace AllamErp.Wpf.Converters;

public sealed class EmptyToCollapsedConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var text = value as string;
        return string.IsNullOrWhiteSpace(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>بند ٢٩: بيظهر لما المجموعة تبقى فاضية (Count = 0).</summary>
public sealed class EmptyCollectionToVisibleConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var count = value switch
        {
            null => 0,
            int number => number,
            System.Collections.ICollection collection => collection.Count,
            _ => 1
        };

        return count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>بيختفي لما المجموعة تبقى فاضية — عشان الجدول يسيب مكانه لرسالة «مفيش بيانات».</summary>
public sealed class FilledCollectionToVisibleConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var count = value switch
        {
            null => 0,
            int number => number,
            System.Collections.ICollection collection => collection.Count,
            _ => 1
        };

        return count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class InverseBoolToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var flag = value is bool b && b;
        return flag ? Visibility.Collapsed : Visibility.Visible;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Visible while the bound text is empty (used for input placeholders).</summary>
public sealed class CollapsedWhenFilledConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var text = value as string;
        return string.IsNullOrWhiteSpace(text) ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>نسبة مئوية (0-100) إلى عرض عمود Grid — بتستخدم في شريط التكلفة المتقسّم.</summary>
public sealed class RatioStarConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var ratio = value is double d ? d : 0d;
        if (ratio < 0d) ratio = 0d;
        if (ratio > 100d) ratio = 100d;
        var isRest = parameter is string text && text == "rest";
        return new GridLength(isRest ? 100d - ratio : ratio, GridUnitType.Star);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
