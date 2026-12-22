using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Wpf.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace AllamErp.Wpf.Services;

/// <summary>
/// خروج تلقائي بعد خمول (١١.٩): بعد الدقايق المحددة في الإعدادات من غير أي إدخال،
/// الجلسة بتتقفل والبرنامج بيرجع لشاشة الدخول عشان الجهاز مايفضلش مفتوح على حساب المدير.
/// </summary>
public sealed class IdleSessionService : IHostedService, IDisposable
{
    private readonly SettingsService _settings;
    private readonly ICurrentUser _currentUser;
    private DispatcherTimer? _timer;
    private DateTime _lastActivity = DateTime.UtcNow;
    private int _minutes = 15;
    private bool _loggingOut;

    public IdleSessionService(SettingsService settings, ICurrentUser currentUser)
    {
        _settings = settings;
        _currentUser = currentUser;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            _minutes = (int)_settings
                .GetDecimalAsync(AdminSettingKeys.IdleLogoutMinutes, 15m, cancellationToken)
                .GetAwaiter().GetResult();

            InputManager.Current.PreProcessInput += OnInput;
            _timer = new DispatcherTimer(TimeSpan.FromSeconds(20), DispatcherPriority.Background, OnTick,
                Dispatcher.CurrentDispatcher);
            _timer.Start();
        }
        catch
        {
            // مراقبة الخمول مش حرجة: أي فشل في تشغيلها مايمنعش البرنامج من العمل
        }

        return Task.CompletedTask;
    }

    private void OnInput(object sender, PreProcessInputEventArgs e)
    {
        if (e.StagingItem.Input is not (MouseEventArgs or KeyboardEventArgs)) return;
        _lastActivity = DateTime.UtcNow;
    }

    private void OnTick(object? sender, EventArgs e)
    {
        if (_minutes <= 0 || _loggingOut) return;
        if (_currentUser.UserId is null) return;
        if (DateTime.UtcNow - _lastActivity < TimeSpan.FromMinutes(_minutes)) return;

        _loggingOut = true;
        try
        {
            _currentUser.SignOut();
            var login = App.Services.GetRequiredService<LoginWindow>();
            System.Windows.Application.Current.MainWindow = login;
            login.Show();

            foreach (Window window in System.Windows.Application.Current.Windows)
            {
                if (window is ShellWindow shell && !ReferenceEquals(window, login)) shell.Close();
            }
        }
        catch
        {
            // لو الشل مقفول خلاص، مفيش حاجة تتعمل
        }
        finally
        {
            _loggingOut = false;
            _lastActivity = DateTime.UtcNow;
        }
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _timer?.Stop();
        InputManager.Current.PreProcessInput -= OnInput;
        return Task.CompletedTask;
    }

    public void Dispose() => _timer?.Stop();
}
