using System.Windows;

namespace AllamErp.Wpf.Controls;

/// <summary>
/// كائن وسيط بيخلّي الـBinding يوصل لـDataContext من مكان مش في الشجرة البصرية
/// (زي خصائص عمود DataGrid). من غير الكائن ده، x:Reference على عنصر لسه بيتقرأ
/// بيرمي «cyclical dependency» وقت تحميل الشاشة.
/// </summary>
public sealed class BindingProxy : Freezable
{
    public static readonly DependencyProperty DataProperty = DependencyProperty.Register(
        nameof(Data), typeof(object), typeof(BindingProxy), new UIPropertyMetadata(null));

    public object? Data
    {
        get => GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    protected override Freezable CreateInstanceCore() => new BindingProxy();
}
