using System.Windows;
using Microsoft.Extensions.DependencyInjection;

namespace AllamErp.Wpf.Services;

/// <summary>
/// فتح نافذة في نطاق (scope) خاص بيها: نوافذ ما قبل الدخول والتفعيل والشل بتاخد خدمات Scoped
/// (AuthService / قاعدة البيانات)، وحلها من الجذر بيرمي
/// «Cannot resolve scoped service from root provider» لأن ValidateScopes = true.
/// النطاق بيفضل عايش طول عمر النافذة وبيتقفل معاها، فمفيش DbContext بيموت تحت النافذة.
/// </summary>
public static class ScopedWindow
{
    public static T Open<T>(IServiceScopeFactory scopes) where T : Window
    {
        var scope = scopes.CreateScope();
        try
        {
            var window = scope.ServiceProvider.GetRequiredService<T>();
            window.Closed += (_, _) => scope.Dispose();
            return window;
        }
        catch
        {
            scope.Dispose();
            throw;
        }
    }
}
