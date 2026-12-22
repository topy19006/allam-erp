using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace AllamErp.Wpf.Controls;

/// <summary>
/// بند ٣٤: التنقل بالكيبورد في كل الجداول — الأسهم بتنقل (أصلي في DataGrid)،
/// وHome/End أول وآخر صف، وPgUp/PgDn صفحة، وEnter يبدأ التحرير في الخلية الحالية.
/// بيتفعّل مرة واحدة من ستايل DataGrid، فكل الجداول بتاخده من غير ما كل شاشة تظبطه.
/// </summary>
public static class TableKeyboard
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(TableKeyboard), new PropertyMetadata(false, OnEnabledChanged));

    public static void SetEnabled(DependencyObject element, bool value) => element.SetValue(EnabledProperty, value);

    public static bool GetEnabled(DependencyObject element) => (bool)element.GetValue(EnabledProperty);

    private static void OnEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not DataGrid grid) return;
        grid.PreviewKeyDown -= OnPreviewKeyDown;
        if (e.NewValue is true) grid.PreviewKeyDown += OnPreviewKeyDown;
    }

    private static void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not DataGrid grid || grid.Items.Count == 0) return;

        switch (e.Key)
        {
            case Key.Home:
                MoveTo(grid, 0);
                e.Handled = true;
                break;

            case Key.End:
                MoveTo(grid, grid.Items.Count - 1);
                e.Handled = true;
                break;

            case Key.PageDown:
                MoveTo(grid, Math.Min(grid.Items.Count - 1, grid.SelectedIndex + PageSize(grid)));
                e.Handled = true;
                break;

            case Key.PageUp:
                MoveTo(grid, Math.Max(0, grid.SelectedIndex - PageSize(grid)));
                e.Handled = true;
                break;

            case Key.Enter:
                if (grid.CurrentCell.Column is not null && !grid.CurrentCell.IsEditing)
                {
                    grid.BeginEdit();
                    e.Handled = true;
                }
                break;
        }
    }

    private static int PageSize(DataGrid grid) => Math.Max(1, grid.DisplayedRowCount(false) - 1);

    private static void MoveTo(DataGrid grid, int index)
    {
        if (index < 0 || index >= grid.Items.Count) return;
        grid.SelectedIndex = index;
        grid.ScrollIntoView(grid.Items[index]);
        grid.CurrentCell = new DataGridCellInfo(grid.Items[index], grid.Columns.FirstOrDefault());
        grid.Focus();
    }
}
