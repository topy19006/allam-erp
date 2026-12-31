using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;

namespace AllamErp.Wpf.Controls;

/// <summary>
/// أرضية عرض افتراضية للأعمدة اللي صاحب الشاشة محدّدلهاش <c>MinWidth</c>:
/// <list type="bullet">
/// <item>بيتفعّل مرة واحدة من ستايل DataGrid في <c>Theme/Controls.xaml</c> — فكل الجداول بتاخده من غير كود في الشاشات، زي <see cref="GridLayout"/> و<see cref="TableKeyboard"/>.</item>
/// <item>بيلمس الأعمدة اللي Width بتاعها <c>*</c> و MinWidth لسه على الافتراضي بتاع WPF (٢٠) بس. أي عمود محدّدله MinWidth صريح بيتساب زي ما هو.</item>
/// <item>الأرضية بتمنع الانهيار، مش بتمنع القص: العمود اللي محتوى أطول من ١١٠px (رقم مستند، اسم طرف) لازم يتظبط بأرضيته الحقيقية في الشاشة نفسها.</item>
/// </list>
/// </summary>
public static class ColumnFloor
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(ColumnFloor), new PropertyMetadata(false, OnEnabledChanged));

    public static void SetEnabled(DependencyObject element, bool value) => element.SetValue(EnabledProperty, value);

    public static bool GetEnabled(DependencyObject element) => (bool)element.GetValue(EnabledProperty);

    /// <summary>أرضية عمود <c>*</c> من غير MinWidth — حوالي ١٣ حرفاً بخط الجدول.</summary>
    public const double DefaultFloor = 110;

    /// <summary>
    /// الافتراضي في WPF لـ<c>DataGridColumn.MinWidth</c>. أي قيمة أعلى منه معناها إن الشاشة
    /// حدّدت أرضية بنفسها، وساعتها الأداة دي مالهاش دعوة.
    /// </summary>
    private const double WpfDefaultMinWidth = 20.0;

    private static readonly DependencyProperty WiredProperty = DependencyProperty.RegisterAttached(
        "Wired", typeof(bool), typeof(ColumnFloor), new PropertyMetadata(false));

    private static void OnEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not DataGrid grid || e.NewValue is not true) return;
        if ((bool)grid.GetValue(WiredProperty)) return;
        grid.SetValue(WiredProperty, true);

        grid.Loaded += (_, _) => Apply(grid, null);
        ((INotifyCollectionChanged)grid.Columns).CollectionChanged += (_, args) => Apply(grid, args.NewItems);
    }

    private static void Apply(DataGrid grid, System.Collections.IList? added)
    {
        if (added is { Count: > 0 })
        {
            foreach (var column in added)
                if (column is DataGridColumn addedColumn) Apply(addedColumn);
            return;
        }

        foreach (var column in grid.Columns) Apply(column);
    }

    private static void Apply(DataGridColumn column)
    {
        // عمود ثابت العرض أو Auto: صاحبه اختار عرضه، والأداة مش بتدخل.
        if (column.Width.UnitType != DataGridLengthUnitType.Star) return;

        // الشاشة حدّدت أرضية بنفسها — بتفضل زي ما هي (شغل #674 كله بيعتمد على ده).
        if (column.MinWidth > WpfDefaultMinWidth) return;

        column.MinWidth = DefaultFloor;
    }
}
