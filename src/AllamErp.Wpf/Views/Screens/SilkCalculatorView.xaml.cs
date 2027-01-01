using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.Wpf.Views.Screens;

public partial class SilkCalculatorView : UserControl
{
    private readonly SilkCalculatorViewModel _viewModel;

    public SilkCalculatorView(SilkCalculatorViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;

        // وميض خفيف ١٥٠ms على شريط النتيجة كل ما رقم يتغيّر — تعرف إن الحساب اتحدّث.
        _viewModel.PropertyChanged += OnViewModelChanged;
        Unloaded += (_, _) => _viewModel.PropertyChanged -= OnViewModelChanged;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e) =>
        AllamErp.Wpf.Services.UiTask.Run(OnLoadedAsync, nameof(SilkCalculatorView));

    private async Task OnLoadedAsync()
    {
        Loaded -= OnLoaded;
        await _viewModel.LoadAsync();
    
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(SilkCalculatorViewModel.UnitCost) or nameof(SilkCalculatorViewModel.JobCost)))
            return;

        Flash();
    }

    private void Flash()
    {
        // احترام إعدادات ويندوز: لو الحركة مقفولة، مفيش وميض — بنقرا نفس قرار الشل.
        if (AllamErp.Wpf.Navigation.ShellMotionSpec.ReducedMotion)
        {
            FlashLayer.Opacity = 0;
            return;
        }

        var flash = new DoubleAnimationUsingKeyFrames();
        flash.KeyFrames.Add(new LinearDoubleKeyFrame(0.45, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        flash.KeyFrames.Add(new LinearDoubleKeyFrame(0.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(150))));
        FlashLayer.BeginAnimation(OpacityProperty, flash);
    }
}
