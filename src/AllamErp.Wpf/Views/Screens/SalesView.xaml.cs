using AllamErp.Wpf.Controls;
using System.Windows;
using AllamErp.Wpf.Navigation;
using System.Windows.Controls;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.Wpf.Views.Screens;

public partial class SalesView : UserControl
{
    private readonly SalesViewModel _viewModel;

    public SalesView(SalesViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        Loaded += OnLoaded;
        _viewModel.SearchFocusRequested += (_, _) => SearchInput.Focus();
    }

    private void OnLoaded(object sender, RoutedEventArgs e) =>
        AllamErp.Wpf.Services.UiTask.Run(OnLoadedAsync, nameof(SalesView));

    private async Task OnLoadedAsync()
    {
        Loaded -= OnLoaded;
        await _viewModel.LoadAsync();
        EntranceMotion.Play(this);
    
    }

    private void OnNewInvoiceClick(object sender, RoutedEventArgs e) => ShellNavigation.Show("InvoiceEditor");


    private void OnQuotesClick(object sender, RoutedEventArgs e) => ShellNavigation.Show("Quotes");


    private void OnCreditNotesClick(object sender, RoutedEventArgs e) => ShellNavigation.Show("CreditNotes");


    private void OnCollectionsClick(object sender, RoutedEventArgs e) => ShellNavigation.Show("Collections");


    private void OnStatementClick(object sender, RoutedEventArgs e) => ShellNavigation.Show("PartyStatement");


    private void OnAgingClick(object sender, RoutedEventArgs e) => ShellNavigation.Show("PartyAging");


    private void OnAnalysisClick(object sender, RoutedEventArgs e) => ShellNavigation.Show("SalesAnalysis");
}
