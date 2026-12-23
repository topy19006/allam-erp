using System.Windows.Controls;

namespace AllamErp.Wpf.Views.Screens;

/// <summary>شاشة حالة النظام (بند ١٧٢): بتقرأ كل حاجة من مصدرها وتعرضها في صفحة واحدة.</summary>
public partial class SystemStatusView : UserControl
{
    public SystemStatusView(ViewModels.SystemStatusViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        Loaded += async (_, _) => await viewModel.LoadAsync();
    }
}
