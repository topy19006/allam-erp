using System.Windows;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using Microsoft.Extensions.DependencyInjection;

namespace AllamErp.Wpf.Views;

/// <summary>
/// شاشة القفل (بند ٨): بدل ما الخمول يسجّل خروج ويضيّع الشغل غير المحفوظ،
/// الشاشة بتتقفل وفكّها بكلمة سر المستخدم نفسه — والشغل بيفضل مكانه.
/// </summary>
public partial class LockWindow : Window
{
    private readonly Action? _onSignOut;
    private readonly IServiceScopeFactory _scopes;

    public LockWindow(IServiceScopeFactory scopes, Action? onSignOut = null)
    {
        InitializeComponent();
        _scopes = scopes;
        _onSignOut = onSignOut;
        Loaded += (_, _) => PasswordInput.Focus();
    }

    private async void OnUnlock(object sender, RoutedEventArgs e)
    {
        try
        {
            using var scope = _scopes.CreateScope();
            var locker = scope.ServiceProvider.GetRequiredService<SessionLockService>();
            var result = await locker.UnlockAsync(PasswordInput.Password);

            if (result.IsFailure)
            {
                ErrorText.Text = result.Error.Message;
                ErrorText.Visibility = Visibility.Visible;
                PasswordInput.Clear();
                PasswordInput.Focus();
                return;
            }

            var audit = scope.ServiceProvider.GetService<SecurityAuditService>();
            if (audit is not null) await audit.LogAsync("session.unlock", "User", null);

            DialogResult = true;
            Close();
        }
        catch (Exception ex)
        {
            // الرسالة inline للمستخدم، والتفاصيل في سجل الأخطاء — قفل الشاشة كان بيفشل بصمت.
            Serilog.Log.Error(ex, "Unlock failed");
            ErrorText.Text = "تعذر فك القفل: " + AllamErp.Application.Services.FriendlyErrors.Message(ex);
            ErrorText.Visibility = Visibility.Visible;
        }
    }

    private void OnSignOut(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
        _onSignOut?.Invoke();
    }
}
