using System.Windows;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.Wpf.Views;

/// <summary>نافذة «حول القسم»: النسخة والمحرك والمخرجات + فحص التحديث الإجباري.</summary>
public partial class AboutSeparationWindow : Window
{
    public AboutSeparationWindow() : this(null)
    {
    }

    public AboutSeparationWindow(string? manifestPath)
    {
        InitializeComponent();
        this.CloseOnEscape();
        DataContext = new AboutSeparationViewModel(manifestPath);
    }

    public AboutSeparationViewModel ViewModel => (AboutSeparationViewModel)DataContext;

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
