using System.Windows.Controls;

namespace AllamErp.Wpf.Controls;

/// <summary>
/// شريط موحد لكل شاشات التقارير (بنود ١٧٧ و١٧٨): نفس فلتر الفترة في نفس المكان،
/// ونفس الأدوات — تحديث، PDF، إكسل، طباعة، وإرسال واتساب.
/// </summary>
public partial class ReportToolbar : UserControl
{
    public ReportToolbar()
    {
        InitializeComponent();
    }
}
