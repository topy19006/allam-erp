using System.Windows;
using System.Windows.Controls;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.Wpf.Views.Screens;

public partial class InvoiceEditorView : UserControl
{
    private readonly InvoiceEditorViewModel _viewModel;

    public InvoiceEditorView(InvoiceEditorViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        Loaded += OnLoaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        await _viewModel.LoadAsync();
    }
}
