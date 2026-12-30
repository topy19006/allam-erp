using System;
using System.Windows;
using System.Windows.Controls;
using AllamErp.Application.Abstractions;

namespace AllamErp.Wpf.Controls;

/// <summary>
/// بيخفي رقم التكلفة (عمود في جدول أو لابل) لمستخدم مش عنده صلاحية «يشوف التكلفة»،
/// من غير ما يقفل الشاشة كلها — أمين المخزن بيفتح الأصناف والمخزون عادي.
/// </summary>
public static class CostGate
{
    /// <summary>مصدر الصلاحية. الاختبارات بتستبدله، والتشغيل بيقرأ من الـhost.</summary>
    public static Func<bool> Resolver { get; set; } = FromHost;

    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(CostGate), new PropertyMetadata(false, OnChanged));

    public static void SetEnabled(DependencyObject element, bool value) => element.SetValue(EnabledProperty, value);
    public static bool GetEnabled(DependencyObject element) => (bool)element.GetValue(EnabledProperty);

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is not true) return;

        var visibility = Resolver() ? Visibility.Visible : Visibility.Collapsed;

        switch (d)
        {
            case DataGridColumn column:
                column.Visibility = visibility;
                break;
            case UIElement element:
                element.SetCurrentValue(UIElement.VisibilityProperty, visibility);
                break;
        }
    }

    private static bool FromHost()
    {
        try
        {
            var user = App.Services.GetService(typeof(ICurrentUser)) as ICurrentUser;
            return user is null || user.CanViewCost;
        }
        catch (Exception)
        {
            return true; // مفيش host (تصميم/اختبار)
        }
    }
}
