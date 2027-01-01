using System.Windows;
using System.Windows.Controls;

namespace AllamErp.Wpf.Controls;

/// <summary>
/// الجدول اللي عليه <c>MaxHeight</c> جوّه حاوية بتقيس بارتفاع لانهائي (صف <c>Auto</c> في Grid،
/// أو <c>StackPanel</c>) بيسأل عن ارتفاعه من حاوية مش عارفة ارتفاعها: الـScrollViewer الداخلي
/// مش بيعرف الـviewport، فالصفوف اللي بعد الحد مش بتتعمل realize، والـ<see cref="FrameworkElement.MaxHeight"/>
/// بيقصّ الشكل، ومفيش سكرولر — البادج بيعدّ ٥ صفوف والجدول بيرسم ٤.
///
/// الحل مش <c>EnableRowVirtualization="False"</c> (ده بيرسم كل الصفوف ويبطّأ الجداول الكبيرة):
/// الحل إن الجدول ياخد ارتفاع محدود حقيقي. الأداة دي بتنقل الحد من الجدول للحاوية:
/// <list type="bullet">
/// <item>صف <c>Auto</c> في Grid: الصف بيتحوّل <c>*</c> والـGrid بياخد <c>MaxHeight</c> — فالجدول
/// بيملأ صف محدود، والـviewport بيبقى معروف، والـvirtualization بتشتغل صح والسكرولر بيظهر.</item>
/// <item><c>StackPanel</c>: مفيش صف نغيّره، فالجدول بياخد <c>Height</c> ثابت بالحد — viewport معروف
/// برضه، والتكلفة إن الجدول القصير بياخد نفس الارتفاع.</item>
/// <item>حاوية بارتفاع محدود أصلًا: مفيش حاجة تتعمل.</item>
/// </list>
/// بيتفعّل من ستايل DataGrid في <c>Theme/Controls.xaml</c> زي <c>ColumnFloor</c>، أو
/// <c>ui:TableFit.Enabled="True"</c> على جدول واحد.
/// </summary>
public static class TableFit
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(TableFit), new PropertyMetadata(false, OnEnabledChanged));

    public static void SetEnabled(DependencyObject element, bool value) => element.SetValue(EnabledProperty, value);

    public static bool GetEnabled(DependencyObject element) => (bool)element.GetValue(EnabledProperty);

    private static void OnEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not DataGrid grid) return;
        if (e.NewValue is true)
        {
            grid.Loaded -= OnLoaded;
            grid.Loaded += OnLoaded;
        }
        else
        {
            grid.Loaded -= OnLoaded;
        }
    }

    private static void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not DataGrid grid) return;
        grid.Loaded -= OnLoaded;
        Apply(grid);
    }

    /// <summary>بيتنفّذ مرة واحدة عند التحميل. عام عشان الاختبار يناديه من غير نافذة.</summary>
    public static void Apply(DataGrid grid)
    {
        var cap = grid.MaxHeight;
        if (double.IsNaN(cap) || double.IsInfinity(cap) || cap <= 0) return;

        if (grid.Parent is not FrameworkElement host) return;

        // الحاوية اللي بتقيس بارتفاع لانهائي بس — غير كده الحد على الجدول سليم ومش محتاج تغيير.
        if (host is Grid owner
            && grid.GetValue(Grid.RowProperty) is int rowIndex
            && rowIndex >= 0 && rowIndex < owner.RowDefinitions.Count
            && owner.RowDefinitions[rowIndex].Height.IsAuto)
        {
            grid.MaxHeight = double.PositiveInfinity;
            owner.RowDefinitions[rowIndex].Height = new GridLength(1, GridUnitType.Star);
            if (double.IsNaN(owner.MaxHeight) || owner.MaxHeight > cap) owner.MaxHeight = cap;
            return;
        }

        if (host is StackPanel)
        {
            grid.MaxHeight = double.PositiveInfinity;
            grid.Height = cap;
        }
    }
}
