using System;
using System.Windows;
using AllamErp.Application.Abstractions;
using AllamErp.Shared;

namespace AllamErp.Wpf.Controls;

/// <summary>
/// بيربط أي زرار/عنصر بصلاحية المستخدم الحالي:
/// controls:PermissionGate.Module="Sales" controls:PermissionGate.Action="Delete".
/// العنصر بيتشال (أو بيتعطّل لو DisableOnly=true) بدل ما يظهر ويضرب رسالة خطأ بعد الدوس.
/// </summary>
public static class PermissionGate
{
    /// <summary>مصدر الصلاحية. الاختبارات بتستبدله، والتشغيل بيقرأ من الـhost.</summary>
    public static Func<string, PermissionAction, bool> Resolver { get; set; } = FromHost;

    public static readonly DependencyProperty ModuleProperty = DependencyProperty.RegisterAttached(
        "Module", typeof(string), typeof(PermissionGate), new PropertyMetadata(null, OnGateChanged));

    public static readonly DependencyProperty ActionProperty = DependencyProperty.RegisterAttached(
        "Action", typeof(string), typeof(PermissionGate), new PropertyMetadata(null, OnGateChanged));

    /// <summary>true = يتعطّل بدل ما يتشال (مفيد في التصدير عشان الشاشة متتهزش).</summary>
    public static readonly DependencyProperty DisableOnlyProperty = DependencyProperty.RegisterAttached(
        "DisableOnly", typeof(bool), typeof(PermissionGate), new PropertyMetadata(false, OnGateChanged));

    public static void SetModule(DependencyObject element, string? value) => element.SetValue(ModuleProperty, value);
    public static string? GetModule(DependencyObject element) => (string?)element.GetValue(ModuleProperty);
    public static void SetAction(DependencyObject element, string? value) => element.SetValue(ActionProperty, value);
    public static string? GetAction(DependencyObject element) => (string?)element.GetValue(ActionProperty);
    public static void SetDisableOnly(DependencyObject element, bool value) => element.SetValue(DisableOnlyProperty, value);
    public static bool GetDisableOnly(DependencyObject element) => (bool)element.GetValue(DisableOnlyProperty);

    private static void OnGateChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => Apply(d);

    private static void Apply(DependencyObject d)
    {
        if (d is not FrameworkElement element) return;

        var module = GetModule(element);
        var actionName = GetAction(element);
        if (string.IsNullOrWhiteSpace(module) || string.IsNullOrWhiteSpace(actionName)) return;

        var action = Enum.TryParse<PermissionAction>(actionName, ignoreCase: true, out var parsed)
            ? parsed
            : PermissionAction.View;

        var allowed = Resolver(module!, action);
        if (GetDisableOnly(element))
        {
            // معطّل بس ظاهر: الشاشة متتهزش، والمستخدم يشوف الزرار ومش قادر يدوسه.
            element.IsEnabled = allowed;
            element.SetCurrentValue(UIElement.VisibilityProperty, Visibility.Visible);
            return;
        }

        // SetCurrentValue عشان لو العنصر مربوط بـVisibility في XAML مبنكسرش الـbinding.
        element.SetCurrentValue(UIElement.VisibilityProperty,
            allowed ? Visibility.Visible : Visibility.Collapsed);
    }

    private static bool FromHost(string module, PermissionAction action)
    {
        // أي مضيف مش التطبيق (أداة اللقطات، الاختبارات، design-time) بيحط Application.Current
        // من نوع تاني، والـcast المباشر كان بيرمي InvalidCastException جوه XAML parsing
        // فالشاشة كلها تقع. هنا بنعدّي بأمان من غير ما نمسك أي استثناء تاني:
        // لو التطبيق نفسه موجود ورمى حاجة، لازم تبان.
        // System.Windows.Application بالكامل: جوه AllamErp.Wpf.Controls الاسم Application
        // بيتحل على namespace AllamErp.Application مش على كلاس WPF.
        if (System.Windows.Application.Current is not App)
            return true;

        try
        {
            var user = App.Services.GetService(typeof(ICurrentUser)) as ICurrentUser;
            return user is null || user.HasPermission(module, action);
        }
        catch (InvalidOperationException)
        {
            return true; // الـhost لسه مابدأش (اختبار/تصميم): مفيش مستخدم، فمنمنعش الشاشة
        }
    }
}
