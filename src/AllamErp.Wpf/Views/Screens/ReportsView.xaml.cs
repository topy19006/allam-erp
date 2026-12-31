using System.Windows;
using System.Windows.Controls;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.Wpf.Views.Screens;

public partial class ReportsView : UserControl
{
    private readonly ReportsViewModel _viewModel;

    public ReportsView(ReportsViewModel viewModel, IServiceProvider? services = null)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        // كارت «اللي اتغير من آخر مرة» بيقرا أرقامه من نفس حاوية خدمات الشاشة.
        ChangeCard.Services = services;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e) =>
        AllamErp.Wpf.Services.UiTask.Run(OnLoadedAsync, nameof(ReportsView));

    private async Task OnLoadedAsync()
    {
        Loaded -= OnLoaded;
        await _viewModel.LoadAsync();
    
    }

    /// <summary>زر «جدولة تقرير» بينزّل على كارت التقارير المجدولة.</summary>
    private void OnScheduleClick(object sender, RoutedEventArgs e) => SchedulesCard.BringIntoView();
}
