using System.Windows;
using System.Windows.Controls;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.Wpf.Views.Screens;

public partial class EtaView : UserControl
{
    private readonly EtaViewModel _viewModel;

    public EtaView(EtaViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        Loaded += OnLoaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        await _viewModel.LoadAsync();

        // PasswordBox مش بيقبل ربط، فبنحط المفتاح المحفوظ بعد ما الإعدادات تتحمّل.
        SigningKeyInput.Password = _viewModel.SigningKey;
    }

    private void OnSigningKeyChanged(object sender, RoutedEventArgs e)
    {
        if (DataContext is EtaViewModel viewModel) viewModel.SigningKey = SigningKeyInput.Password;
    }
}
