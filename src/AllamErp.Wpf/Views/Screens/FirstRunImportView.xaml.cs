using System.Windows.Controls;

namespace AllamErp.Wpf.Views.Screens;

/// <summary>شاشة الاستيراد الأول (بند ١٨٤).</summary>
public partial class FirstRunImportView : UserControl
{
    public FirstRunImportView(ViewModels.FirstRunImportViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}
