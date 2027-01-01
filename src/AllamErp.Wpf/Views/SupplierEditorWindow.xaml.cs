using System.Windows;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.Wpf.Views;

/// <summary>نافذة إضافة/تعديل مورد.</summary>
public partial class SupplierEditorWindow : Window
{
    private readonly SupplierEditorViewModel _viewModel;

    public SupplierEditorWindow(SupplierEditorViewModel viewModel)
    {
        // الارتفاع بيتحدد من مساحة العمل: على ٧٦٨ بيدخل، وعلى شاشة كبيرة بياخد راحته
        MaxHeight = SystemParameters.WorkArea.Height;
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        _viewModel.Saved += OnSaved;
        Closed += (_, _) => _viewModel.Saved -= OnSaved;
    }

    private void OnSaved(object? sender, EventArgs e)
    {
        DialogResult = true;
        Close();
    }

    private void OnCancel(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    public static bool? ShowEditor(SupplierEditorViewModel viewModel, int? partyId, string kind = "supplier")
    {
        var window = new SupplierEditorWindow(viewModel) { Owner = System.Windows.Application.Current?.MainWindow };
        AllamErp.Wpf.Services.UiTask.Run(async () => await viewModel.LoadAsync(partyId, kind),
            nameof(SupplierEditorWindow));
        return window.ShowDialog();
    }
}
