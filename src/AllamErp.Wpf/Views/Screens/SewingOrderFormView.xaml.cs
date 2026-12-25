using System.Windows.Controls;

namespace AllamErp.Wpf.Views.Screens;

/// <summary>
/// فورم أمر الخياطة كعنصر مستقل — بيتعرض جوه شاشة قسم الخياطة، وشاشة الأوامر الموحّدة
/// بتستضيفه برضه عن طريق <see cref="AllamErp.Wpf.Navigation.IDepartmentOrderForm"/>.
/// </summary>
public partial class SewingOrderFormView : UserControl
{
    public SewingOrderFormView()
    {
        InitializeComponent();
    }
}
