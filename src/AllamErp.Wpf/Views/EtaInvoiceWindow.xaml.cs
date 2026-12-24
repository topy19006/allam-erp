using System.Windows;
using AllamErp.Application.Abstractions;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.Wpf.Views;

/// <summary>
/// نافذة حالة الفاتورة الإلكترونية لفاتورة واحدة: الحالة، الـUUID، وقت الإرسال،
/// رسالة الخطأ، وإعادة الإرسال — بتفتح من جنب الفاتورة في شاشة المبيعات أو من شاشة ETA.
/// </summary>
public partial class EtaInvoiceWindow : Window
{
    private readonly EtaInvoiceDialogViewModel _viewModel;

    public EtaInvoiceWindow(EtaInvoiceDialogViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        viewModel.CloseRequested += (_, _) => Close();
        Loaded += OnLoaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        await _viewModel.LoadAsync();
    }

    /// <summary>بيفتح النافذة على فاتورة واحدة — الشاشة اللي بتفتحها بتدّيها الخدمة من غير أي اعتماد على DI.</summary>
    public static void Open(Window? owner, IEtaInvoicingService eta, int invoiceId, string invoiceNumber)
    {
        var window = new EtaInvoiceWindow(new EtaInvoiceDialogViewModel(eta, invoiceId, invoiceNumber))
        {
            Owner = owner ?? System.Windows.Application.Current?.MainWindow
        };
        window.ShowDialog();
    }
}
