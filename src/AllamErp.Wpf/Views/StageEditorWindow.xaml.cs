using System.Windows;
using AllamErp.Wpf.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace AllamErp.Wpf.Views;

/// <summary>نافذة إضافة/تعديل مرحلة إنتاج.</summary>
public partial class StageEditorWindow : Window
{
    private readonly StageEditorViewModel _viewModel;

    public StageEditorWindow(StageEditorViewModel viewModel)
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

    public static bool? ShowEditor(Window? owner, int? stageId)
    {
        var viewModel = App.Services.GetRequiredService<StageEditorViewModel>();
        var window = new StageEditorWindow(viewModel) { Owner = owner };
        AllamErp.Wpf.Services.UiTask.Run(async () => await viewModel.LoadAsync(stageId), nameof(StageEditorWindow));
        return window.ShowDialog();
    }
}
