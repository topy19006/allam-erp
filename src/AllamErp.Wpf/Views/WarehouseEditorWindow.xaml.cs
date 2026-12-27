using System.Windows;
using AllamErp.Wpf.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace AllamErp.Wpf.Views;

/// <summary>نافذة إضافة/تعديل مخزن.</summary>
public partial class WarehouseEditorWindow : Window
{
    private readonly WarehouseEditorViewModel _viewModel;

    public WarehouseEditorWindow(WarehouseEditorViewModel viewModel)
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

    public static bool? ShowEditor(Window? owner, int? warehouseId)
    {
        var viewModel = App.Services.GetRequiredService<WarehouseEditorViewModel>();
        var window = new WarehouseEditorWindow(viewModel) { Owner = owner };
        AllamErp.Wpf.Services.UiTask.Run(async () => await viewModel.LoadAsync(warehouseId), nameof(WarehouseEditorWindow));
        return window.ShowDialog();
    }
}
