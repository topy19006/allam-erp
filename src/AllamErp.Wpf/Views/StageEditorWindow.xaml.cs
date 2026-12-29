using System.Windows;
using AllamErp.Wpf.ViewModels;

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

    /// <summary>
    /// الـViewModel بييجي من بره (نطاق خاص بالمحرر — <see cref="AllamErp.Wpf.Services.IStageEditorDialog"/>)،
    /// فالمحرر مابيعتمدش على App.Services اللي مش موجود في أي مضيف غير التطبيق نفسه.
    /// </summary>
    public static bool? ShowEditor(StageEditorViewModel viewModel, int? stageId)
    {
        var window = new StageEditorWindow(viewModel) { Owner = System.Windows.Application.Current?.MainWindow };
        AllamErp.Wpf.Services.UiTask.Run(async () => await viewModel.LoadAsync(stageId), nameof(StageEditorWindow));
        return window.ShowDialog();
    }
}
