using System.Windows;
using System.Windows.Controls;

namespace AllamErp.Wpf.Views.Screens;

/// <summary>
/// الشاشة اللي المستخدم مش مسموح له بيها — بتقول اسم الصلاحية المطلوبة وبتخليه يطلبها من المدير
/// بدل ما الشاشة تفتح فاضية.
/// </summary>
public partial class NotAllowedView : UserControl
{
    public NotAllowedView(string moduleTitle)
    {
        InitializeComponent();
        PermissionText.Text = $"محتاج صلاحية «عرض» على «{moduleTitle}» عشان تفتح الشاشة دي. " +
                              "الصفحة دي مقفولة لدورك، وطلب الصلاحية بيتعمل من مدير النظام.";
    }

    private void OnRequestAccess(object sender, RoutedEventArgs e)
    {
        RequestStatus.Text = "اتسجل طلبك — كلّم مدير النظام وهو يفتحلك الصلاحية.";
        RequestStatus.Visibility = Visibility.Visible;
    }
}
