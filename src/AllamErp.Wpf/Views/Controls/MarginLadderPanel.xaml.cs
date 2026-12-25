using System.Windows.Controls;

namespace AllamErp.Wpf.Views.Controls;

/// <summary>
/// لوحة حاسبة الهامش المشتركة: أي قسم بيحطها في شاشته ويظبط لها التكلفة والوحدة
/// عن طريق <see cref="AllamErp.Wpf.ViewModels.MarginLadderViewModel.Configure"/>.
/// </summary>
public partial class MarginLadderPanel : UserControl
{
    public MarginLadderPanel() => InitializeComponent();
}
