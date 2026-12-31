using AllamErp.Wpf.Controls;
using System.Windows;
using System.Windows.Controls;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.Wpf.Views.Screens;

public partial class EmployeeFileView : UserControl
{
    private readonly EmployeeFileViewModel _viewModel;

    public EmployeeFileView(EmployeeFileViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e) =>
        AllamErp.Wpf.Services.UiTask.Run(OnLoadedAsync, nameof(EmployeeFileView));

    private async Task OnLoadedAsync()
    {
        Loaded -= OnLoaded;
        await _viewModel.LoadAsync();
        EntranceMotion.Play(this);
    
    }

    /// <summary>السحب فوق منطقة المستندات: بنقبل ملفات بس.</summary>
    private void OnDocumentDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    /// <summary>إفلات مستند: كل ملف بيتسجل في ملف الموظف بمساره.</summary>
    private void OnDocumentDrop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths) return;

        e.Handled = true;
        AllamErp.Wpf.Services.UiTask.Run(async () =>
        {
            foreach (var path in paths)
            {
                await _viewModel.AddDroppedFileAsync(path);
            }
        }, nameof(EmployeeFileView));
    }
}
