using System.Windows.Controls;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.Wpf.Views.Screens;

/// <summary>شاشة موظف جديد/تعديل — المسار الوحيد لإضافة عامل للبرنامج.</summary>
public partial class EmployeeEditorView : UserControl
{
    private readonly EmployeeEditorViewModel _viewModel;

    public EmployeeEditorView(EmployeeEditorViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, System.Windows.RoutedEventArgs e) =>
        AllamErp.Wpf.Services.UiTask.Run(OnLoadedAsync, nameof(EmployeeEditorView));

    private async Task OnLoadedAsync()
    {
        Loaded -= OnLoaded;
        await _viewModel.LoadAsync();
    }
}
