using System.Windows.Controls;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.Wpf.Views.Screens;

/// <summary>فصل تصميمات السلك سكرين — الشاشة اللي بتشغّل محرك الفصل وبتعرض القنوات قبل الحفظ.</summary>
public partial class DesignSeparationView : UserControl
{
    private readonly DesignSeparationViewModel _viewModel;

    public DesignSeparationView(DesignSeparationViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, System.Windows.RoutedEventArgs e) =>
        AllamErp.Wpf.Services.UiTask.Run(OnLoadedAsync, nameof(DesignSeparationView));

    private async Task OnLoadedAsync()
    {
        Loaded -= OnLoaded;
        await _viewModel.LoadAsync();
    
    }
}
