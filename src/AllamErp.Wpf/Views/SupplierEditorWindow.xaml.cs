using System.Windows;
using AllamErp.Wpf.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace AllamErp.Wpf.Views;

/// <summary>نافذة إضافة/تعديل مورد.</summary>
public partial class SupplierEditorWindow : Window
{
    private readonly SupplierEditorViewModel _viewModel;

    public SupplierEditorWindow(SupplierEditorViewModel viewModel)
    {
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

    public static bool? ShowEditor(Window? owner, int? supplierId)
    {
        var viewModel = App.Services.GetRequiredService<SupplierEditorViewModel>();
        var window = new SupplierEditorWindow(viewModel) { Owner = owner };
        AllamErp.Wpf.Services.UiTask.Run(async () => await viewModel.LoadAsync(supplierId), nameof(SupplierEditorWindow));
        return window.ShowDialog();
    }
}
