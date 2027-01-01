using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Application.Services;
using AllamErp.Wpf.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace AllamErp.Wpf.Services;

/// <summary>
/// الخمول (بند ٨ + ١١.٩): بعد الدقايق المحددة في الإعدادات من غير أي إدخال،
/// الشاشة بتدّي تحذير ٣٠ ثانية (توست + عد تنازلي)، وبعدها بتتقفل بكلمة سر المستخدم —
/// مش تسجيل خروج — عشان الشغل غير المحفوظ مايضيعش.
/// الخروج الفعلي بيفضل متاح من شاشة القفل.
/// </summary>
public sealed class IdleSessionService : IHostedService, IDisposable
{
    // مش بناخد SettingsService مباشرة: هو Scoped وبيمسك DbContext، والخدمة دي Singleton
    // بتعيش طول عمر البرنامج — الحقن المباشر بيسرّب DbContext واحد للـSingleton (captive dependency)
    // وبيتصادم مع أي قراءة تانية على نفس الـcontext.
    private readonly IServiceScopeFactory _scopes;
    private readonly ICurrentUser _currentUser;
    private DispatcherTimer? _timer;
    private DateTime _lastActivity = DateTime.UtcNow;
    private int _minutes = 15;
    private bool _warningShown;
    private bool _lockShowing;

    public IdleSessionService(IServiceScopeFactory scopes, ICurrentUser currentUser)
    {
        _scopes = scopes;
        _currentUser = currentUser;
    }

    /// <summary>قراءة إعداد من scope قصير العمر — مفيش DbContext بيعيش مع الـSingleton.</summary>
    private async Task<decimal> ReadSettingAsync(string key, decimal fallback, CancellationToken cancellationToken)
    {
        using var scope = _scopes.CreateScope();
        var settings = scope.ServiceProvider.GetRequiredService<SettingsService>();
        return await settings.GetDecimalAsync(key, fallback, cancellationToken);
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            _minutes = (int)await ReadSettingAsync(AdminSettingKeys.IdleLogoutMinutes, 15m, cancellationToken);

            InputManager.Current.PreProcessInput += OnInput;
            _timer = new DispatcherTimer(TimeSpan.FromSeconds(5), DispatcherPriority.Background, OnTick,
                Dispatcher.CurrentDispatcher);
            _timer.Start();
        }
        catch (Exception ex)
        {
            // مراقبة الخمول مش حرجة: أي فشل في تشغيلها مايمنعش البرنامج من العمل —
            // بس لازم يتكتب. catch فاضي كان بيدفن العيب: الخدمة بتفشل بصمت،
            // مراقبة الخمول ميتة، ومحدش عارف ليه.
            Serilog.Log.Warning(ex, "IdleSessionService: قراءة إعداد الخمول فشلت — مراقبة الخمول متوقفة");
        }
    }

    private void OnInput(object sender, PreProcessInputEventArgs e)
    {
        if (e.StagingItem.Input is not (MouseEventArgs or KeyboardEventArgs)) return;
        _lastActivity = DateTime.UtcNow;
        if (!_warningShown && !_lockShowing) return;

        _warningShown = false;
        try
        {
            App.Services.GetRequiredService<ScreenLockState>().CancelWarning();
        }
        catch
        {
            // مفيش حالة قفل بعد
        }
    }

    private void OnTick(object? sender, EventArgs e)
    {
        if (_minutes <= 0 || _lockShowing) return;
        if (_currentUser.UserId is null) return;

        var idle = DateTime.UtcNow - _lastActivity;
        var threshold = TimeSpan.FromMinutes(_minutes);

        if (idle >= threshold + TimeSpan.FromSeconds(ScreenLockState.WarningSeconds))
        {
            LockNow();
            return;
        }

        if (idle < threshold || _warningShown) return;

        _warningShown = true;
        try
        {
            App.Services.GetRequiredService<ScreenLockState>().StartWarning(DateTime.UtcNow);
            if (System.Windows.Application.Current.MainWindow is ShellWindow { DataContext: var context }
                && context is ViewModels.ShellViewModel shell)
            {
                shell.ShowToast($"مفيش أي إدخال — الشاشة هتقفل بعد {ScreenLockState.WarningSeconds} ثانية");
            }
        }
        catch
        {
            // لو الشل مش جاهز، القفل نفسه بيحصل في الدورة الجاية
        }
    }

    private void LockNow()
    {
        _lockShowing = true;
        try
        {
            App.Services.GetRequiredService<ScreenLockState>().Lock(DateTime.UtcNow);

            // سجل القفل بيتكتب في الخلفية بنطاقه الخاص — مفيش انتظار متزامن قبل شاشة القفل.
            _ = Task.Run(async () =>
            {
                try
                {
                    using var scope = App.Services.CreateScope();
                    var audit = scope.ServiceProvider.GetService<SecurityAuditService>();
                    if (audit is not null)
                        await audit.LogAsync("session.lock", "User", null, "قفل تلقائي بعد خمول");
                }
                catch (Exception ex)
                {
                    // سجل القفل مش حرج للتشغيل — بس سجل أمان ناقص حاجة لازم نعرفها.
                    Serilog.Log.Warning(ex, "IdleSessionService: كتابة حدث القفل في سجل الأمان فشلت");
                }
            });

            var window = new LockWindow(App.Services.GetRequiredService<IServiceScopeFactory>(), ForceLogout);
            var owner = System.Windows.Application.Current.MainWindow;
            if (owner is not null && !ReferenceEquals(owner, window)) window.Owner = owner;
            window.ShowDialog();
        }
        catch (Exception ex)
        {
            // لو الشل مقفول خلاص مفيش حاجة تتعمل — بس بنسجّل عشان نعرف إن القفل ما ظهرش.
            Serilog.Log.Warning(ex, "IdleSessionService: شاشة القفل ما ظهرتش");
        }
        finally
        {
            _lockShowing = false;
            _warningShown = false;
            _lastActivity = DateTime.UtcNow;
        }
    }

    /// <summary>«تسجيل الخروج» من شاشة القفل — الطريق القديم زي ما هو.</summary>
    private void ForceLogout()
    {
        try
        {
            var userName = _currentUser.UserName ?? string.Empty;
            _ = Task.Run(async () =>
            {
                try
                {
                    using var scope = App.Services.CreateScope();
                    var audit = scope.ServiceProvider.GetService<SecurityAuditService>();
                    if (audit is not null)
                        await audit.LogSignOutAsync(userName, "خروج من شاشة القفل");
                }
                catch (Exception ex)
                {
                    // سجل الخروج مش حرج للتشغيل — بس حدث خروج ضايع من سجل الأمان.
                    Serilog.Log.Warning(ex, "IdleSessionService: كتابة حدث الخروج في سجل الأمان فشلت");
                }
            });

            _currentUser.SignOut();
            var login = App.Services.GetRequiredService<LoginWindow>();
            System.Windows.Application.Current.MainWindow = login;
            login.Show();

            foreach (Window window in System.Windows.Application.Current.Windows)
            {
                if (window is ShellWindow shell && !ReferenceEquals(window, login)) shell.Close();
            }
        }
        catch (Exception ex)
        {
            // لو الشل مقفول خلاص — بس بنسجّل عشان نعرف إن الخروج ما كمّلش.
            Serilog.Log.Warning(ex, "IdleSessionService: تسجيل الخروج من شاشة القفل ما كمّلش");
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
