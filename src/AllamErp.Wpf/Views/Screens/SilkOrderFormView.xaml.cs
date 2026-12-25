using System.Windows;
using System.Windows.Controls;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.Wpf.Views.Screens;

/// <summary>نموذج أمر السلك سكرين جوه القسم — بيتفتح من شاشة الأوامر الموحّدة.</summary>
public partial class SilkOrderFormView : UserControl
{
    private readonly SilkOrderFormViewModel _viewModel;

    public SilkOrderFormView(SilkOrderFormViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e) =>
        AllamErp.Wpf.Services.UiTask.Run(OnLoadedAsync, nameof(SilkOrderFormView));

    private async Task OnLoadedAsync()
    {
        Loaded -= OnLoaded;
        await _viewModel.LoadAsync();
    }
}
