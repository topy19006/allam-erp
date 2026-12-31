using System;
using System.Windows;
using System.Windows.Markup;

namespace AllamErp.Wpf.Theme;

/// <summary>
/// بتحوّل رقم بالمللي ثانية لـ<c>Duration</c> جوّه XAML، والرقم نفسه بييجي من
/// <see cref="MotionTokens"/> عن طريق <c>{x:Static}</c>:
/// <code>&lt;motion:MsDuration x:Key="MotionQuick" Value="{x:Static motion:MotionTokens.HoverMs}" /&gt;</code>
/// كده مفيش مدة حركة مكتوبة بإيدها في أي ورقة XAML، وتعديل الإحساس من مكان واحد.
/// </summary>
public sealed class MsDuration : MarkupExtension
{
    public MsDuration() { }

    public MsDuration(int value) => Value = value;

    /// <summary>المدة بالمللي ثانية.</summary>
    public int Value { get; set; }

    public override object ProvideValue(IServiceProvider serviceProvider) =>
        new Duration(TimeSpan.FromMilliseconds(Value));
}
