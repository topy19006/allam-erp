using System.Windows;
using System.Windows.Controls;
using AllamErp.Wpf.Theme;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.Wpf.Views.Screens;

public partial class SettingsView : UserControl
{
    private readonly SettingsViewModel _viewModel;

    public SettingsView(SettingsViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e) =>
        AllamErp.Wpf.Services.UiTask.Run(OnLoadedAsync, nameof(SettingsView));

    private async Task OnLoadedAsync()
    {
        // البند ٢٠٠: الشاشة بتقرا حالة الثيم الحالية، وبعدها بتسمع أي تبديل من الهيدر.
        _viewModel.SyncTheme(ThemeService.IsDark);
        ThemeService.Changed += OnThemeChanged;
        Loaded -= OnLoaded;
        await _viewModel.LoadAsync();
    
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => ThemeService.Changed -= OnThemeChanged;

    private void OnThemeChanged(bool dark) => _viewModel.SyncTheme(dark);

    private void OnOpenAdvancedSettings(object sender, RoutedEventArgs e) =>
        AllamErp.Wpf.Navigation.ShellNavigation.Show("AdminSettings");
}
