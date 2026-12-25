using System.Windows;
using AllamErp.Wpf.Navigation;
using System.Windows.Controls;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.Wpf.Views.Screens;

public partial class PartiesView : UserControl
{
    private readonly PartiesViewModel _viewModel;

    public PartiesView(PartiesViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        Loaded += OnLoaded;
    }

    // التبديل السريع بين عملاء/موردين كان بيفتح تحميلين على نفس الـDbContext —
    // بيمر على بوابة UiTask زي تحميل الشاشة نفسه.
    private void OnCustomersClick(object sender, RoutedEventArgs e) =>
        AllamErp.Wpf.Services.UiTask.Run(() => _viewModel.SetKindAsync("customer"), nameof(PartiesView));

    private void OnSuppliersClick(object sender, RoutedEventArgs e) =>
        AllamErp.Wpf.Services.UiTask.Run(() => _viewModel.SetKindAsync("supplier"), nameof(PartiesView));

    private void OnLoaded(object sender, RoutedEventArgs e) =>
        AllamErp.Wpf.Services.UiTask.Run(OnLoadedAsync, nameof(PartiesView));

    private async Task OnLoadedAsync()
    {
        Loaded -= OnLoaded;
        await _viewModel.LoadAsync();
    
    }

    private void OnProfileClick(object sender, RoutedEventArgs e) => ShellNavigation.Show("PartyProfile");


    private void OnStatementClick(object sender, RoutedEventArgs e) => ShellNavigation.Show("PartyStatement");


    private void OnAgingClick(object sender, RoutedEventArgs e) => ShellNavigation.Show("PartyAging");


    private void OnTopCustomersClick(object sender, RoutedEventArgs e) => ShellNavigation.Show("TopCustomers");


    private void OnMergeClick(object sender, RoutedEventArgs e) => ShellNavigation.Show("PartyMerge");
}
