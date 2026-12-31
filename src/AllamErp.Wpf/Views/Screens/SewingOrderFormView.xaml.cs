using System.Windows;
using System.Windows.Controls;
using AllamErp.Wpf.Controls;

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

        // دخول العناصر بسبرينج السطح بعد أول تحميل — نفس باقي شاشات الإنتاج.
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        EntranceMotion.Play(this);
    }
}
