using System.Windows;
using System.Windows.Controls;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.Wpf.Views.Screens;

public partial class InvoiceView : UserControl
{
    private readonly InvoiceViewModel _viewModel;

    public InvoiceView(InvoiceViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        Loaded += OnLoaded;
    }

    /// <summary>
    /// الفاتورة اللي الشاشة بتفتح عليها: طلب من شاشة المبيعات (<see cref="Navigation.ScreenRequest"/>)
    /// وإلا آخر فاتورة مسجلة.
    /// </summary>
    private void OnLoaded(object sender, RoutedEventArgs e) =>
        AllamErp.Wpf.Services.UiTask.Run(OnLoadedAsync, nameof(InvoiceView));

    private async Task OnLoadedAsync()
    {
        Loaded -= OnLoaded;
        var requested = AllamErp.Wpf.Navigation.ScreenRequest.Take("Invoice");
        await _viewModel.LoadAsync(requested);
    }
}
