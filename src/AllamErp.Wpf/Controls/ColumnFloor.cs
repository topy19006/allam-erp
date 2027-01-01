using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;

namespace AllamErp.Wpf.Controls;

/// <summary>
/// أرضية عرض افتراضية للأعمدة اللي صاحب الشاشة محدّدلهاش <c>MinWidth</c>:
/// <list type="bullet">
/// <item>بيتفعّل مرة واحدة من ستايل DataGrid في <c>Theme/Controls.xaml</c> — فكل الجداول بتاخده من غير كود في الشاشات، زي <see cref="GridLayout"/> و<see cref="TableKeyboard"/>.</item>
/// <item>بيغطي الأعمدة اللي MinWidth بتاعها لسه على الافتراضي بتاع WPF (٢٠):
/// أعمدة <c>*</c> بتاخد <see cref="DefaultFloor"/>، وأعمدة العرض الثابت الرقمية بتاخد أرضية بعرضها المعلن
/// (مش أكتر — عشان الأعمدة المضغوطة عن قصد تفضل مضغوطة)، وأعمدة <c>Auto</c> بتاخد
/// <see cref="DefaultFloor"/> **لو كانت رقمية** (ستايل الخلية <c>NumericCell</c>) — العمود الرقمي
/// اللي بيسيب عرضه على Auto بيتضغط تحت محتواه لما الجدول يبقى أضيق من مجموع الأعمدة، وده اللي
/// بيقص أول رقم. عمود نصي Auto سايبه Auto: هو بيعرف يقيس نصه، وفرض أرضية عليه بيوسّع أعمدة ضيقة عن قصد.</item>
/// <item>أي عمود عليه <c>controls:ColumnFloor.Ignore="True"</c> بيتخطّى تمامًا — للأعمدة الرقمية
/// الضيقة عن قصد (<c>#</c> · الأيام · النِسب).</item>
/// <item>الأرضية بتمنع الانهيار، مش بتمنع القص: العمود اللي محتوى أطول من ١١٠px (رقم مستند، اسم طرف)
/// لازم يتظبط بأرضيته الحقيقية في الشاشة نفسها — والاختبار
/// <c>scripts/numeric-column-floor-audit.py</c> بيمسك الأعمدة دي في الـCI.</item>
/// </list>
/// </summary>
public static class ColumnFloor
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(ColumnFloor), new PropertyMetadata(false, OnEnabledChanged));

    public static void SetEnabled(DependencyObject element, bool value) => element.SetValue(EnabledProperty, value);

    public static bool GetEnabled(DependencyObject element) => (bool)element.GetValue(EnabledProperty);

    /// <summary>
    /// عمود مضغوط عن قصد: الأداة مالهاش دعوة بيه. بيتحط على الأعمدة الرقمية اللي الشاشة عايزاها
    /// ضيقة (<c>#</c> · الأيام · النِسب) بدل ما تتوسّع لـ<see cref="DefaultFloor"/>.
    /// </summary>
    public static readonly DependencyProperty IgnoreProperty = DependencyProperty.RegisterAttached(
        "Ignore", typeof(bool), typeof(ColumnFloor), new PropertyMetadata(false));

    public static void SetIgnore(DependencyObject element, bool value) => element.SetValue(IgnoreProperty, value);

    public static bool GetIgnore(DependencyObject element) => (bool)element.GetValue(IgnoreProperty);

    /// <summary>أرضية العمود اللي من غير MinWidth — حوالي ١٣ حرفاً بخط الجدول.</summary>
    public const double DefaultFloor = 110;

    /// <summary>ستايل الخلية الرقمية — العلامة اللي بتقول إن العمود رقم/مبلغ.</summary>
    private const string NumericCellKey = "NumericCell";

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
                if (column is DataGridColumn addedColumn) ApplyColumn(grid, addedColumn);
            return;
        }

        foreach (var column in grid.Columns) ApplyColumn(grid, column);
    }

    private static void ApplyColumn(DataGrid grid, DataGridColumn column)
    {
        // العمود مضغوط عن قصد — الشاشة قالتها صريح.
        if (GetIgnore(column)) return;

        // الشاشة حدّدت أرضية بنفسها — بتفضل زي ما هي (شغل #674 كله بيعتمد على ده).
        if (column.MinWidth > WpfDefaultMinWidth) return;

        switch (column.Width.UnitType)
        {
            case DataGridLengthUnitType.Pixel:
                // رقمي بس: أعمدة النص والتاريخ ثابتة العرض مش من شغل الأداة دي.
                // العمود ثابت العرض: الأرضية بتمنع إنه يتضغط تحت عرضه المعلن لما الجدول يبقى
                // أضيق من مجموع الأعمدة. **مش** بترفع العرض المعلن: رفع كل عمود تحت ١١٠px
                // كان هيبوّظ أعمدة مضغوطة عن قصد (#، أيام، نسبة) وبيخلي الجداول تلفّ أفقي.
                // العمود اللي عرضه أصغر من محتواه بيتظبط في شاشته بـMinWidth على مقاس المحتوى.
                if (IsNumeric(grid, column)) column.MinWidth = Math.Max(WpfDefaultMinWidth, column.Width.DisplayValue);
                return;

            case DataGridLengthUnitType.Star:
                // عمود مرن: لازم أرضية، وإلا بينهار لأقل من محتواه.
                column.MinWidth = DefaultFloor;
                return;

            case DataGridLengthUnitType.Auto:
            case DataGridLengthUnitType.SizeToCells:
            case DataGridLengthUnitType.SizeToHeader:
                // Auto سايبه Auto إلا لو رقمي: العمود الرقمي هو اللي بيتضغط تحت محتواه ويقص
                // أول رقم. العمود النصي Auto بيعرف يقيس نصه، وفرض ١١٠ عليه بيوسّع أعمدة ضيقة.
                if (IsNumeric(grid, column)) column.MinWidth = DefaultFloor;
                return;
        }
    }

    /// <summary>
    /// العمود رقم/مبلغ؟ العلامة هي ستايل الخلية <c>NumericCell</c> — نفس اللي الشاشات بتستعمله
    /// على كل عمود رقمي (٦٠٤ عمود في ١١٣ شاشة). مقارنة بالمرجع لأن الستايل بييجي من
    /// <c>StaticResource</c> فكل الأعمدة بتشاور على نفس الكائن.
    /// </summary>
    private static bool IsNumeric(DataGrid grid, DataGridColumn column)
    {
        // ElementStyle مش على DataGridColumn نفسه — على الأعمدة اللي ليها خلية نص/تشيك/كومبو بس.
        Style? style = column switch
        {
            DataGridTextColumn text => text.ElementStyle,
            DataGridCheckBoxColumn check => check.ElementStyle,
            DataGridComboBoxColumn combo => combo.ElementStyle,
            DataGridHyperlinkColumn link => link.ElementStyle,
            _ => null,
        };
        if (style is null) return false;

        // الستايل بييجي من StaticResource في نفس الشجرة — مقارنة بالمرجع تكفي، ومعاها
        // مقارنة بالمفتاح كاحتياط لو الجريد لسه مش متحمّل في الشجرة وقت النداء.
        // الاسم كامل بـSystem.Windows. لأن AllamErp.Application مساحة أسماء في نفس الحل.
        if (grid.TryFindResource(NumericCellKey) is Style numeric) return ReferenceEquals(style, numeric);
        return System.Windows.Application.Current?.TryFindResource(NumericCellKey) is Style appNumeric
               && ReferenceEquals(style, appNumeric);
    }
}
