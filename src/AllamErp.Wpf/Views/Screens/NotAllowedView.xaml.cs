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
        PermissionText.Text = $"محتاج صلاحية «عرض {moduleTitle}» عشان تفتح الشاشة دي.";
    }

    private void OnRequestAccess(object sender, RoutedEventArgs e)
    {
        RequestStatus.Text = "اتسجل طلبك — كلّم مدير النظام وهو يفتحلك الصلاحية.";
        RequestStatus.Visibility = Visibility.Visible;
    }
}
