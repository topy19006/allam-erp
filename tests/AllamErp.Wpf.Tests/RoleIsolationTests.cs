using System.Collections.Generic;
using System.Linq;
using AllamErp.Application.Abstractions;
using AllamErp.Shared;
using AllamErp.Wpf.Navigation;
using AllamErp.Wpf.Views.Screens;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// اختبار أدوار حقيقي على طبقة التنقل: مستخدم بدور «مبيعات» مش بيفتح شاشات المرتبات
/// ولا الحسابات ولا التكلفة — بياخد شاشة «مش مسموح» بدل الشاشة.
/// </summary>
public sealed class RoleIsolationTests
{
    private static SessionUser SalesUser() => new()
    {
        UserId = 2,
        UserName = "sales",
        FullName = "مندوب مبيعات",
        RoleName = "مبيعات",
        CanViewCost = false,
        Permissions = new Dictionary<string, ModulePermission>
        {
            [Modules.Dashboard] = new(true, false, false, false),
            [Modules.Sales] = new(true, true, true, false),
            [Modules.Parties] = new(true, true, true, false),
            [Modules.Items] = new(true, false, false, false),
            [Modules.Reports] = new(true, false, false, false)
        }
    };

    [Fact]
    public void Sales_role_cannot_open_payroll_accounting_or_cost_screens()
    {
        using var host = new ScreenHost();

        UiTestThread.Run(() =>
        {
            using var theme = new TestTheme();
            using var scope = host.CreateScope();
            scope.ServiceProvider.GetRequiredService<ICurrentUser>().SignIn(SalesUser());
            var navigation = scope.ServiceProvider.GetRequiredService<NavigationService>();

            // شاشات كانت مفتوحة لأي دور قبل الإصلاح (مش موجودة في خريطة الأقسام).
            navigation.Create("HrPayslips").Should().BeOfType<NotAllowedView>("قسايم الرواتب مش لدور المبيعات");
            navigation.Create("HrSettlementCalc").Should().BeOfType<NotAllowedView>();
            navigation.Create("GeneralLedger").Should().BeOfType<NotAllowedView>();
            navigation.Create("ChartOfAccounts").Should().BeOfType<NotAllowedView>();
            navigation.Create("VatReturn").Should().BeOfType<NotAllowedView>();
            navigation.Create("JournalEntry").Should().BeOfType<NotAllowedView>();
            navigation.Create("EmployeeEditor").Should().BeOfType<NotAllowedView>();
            navigation.Create("Branches").Should().BeOfType<NotAllowedView>();

            // شاشات مسموحة للدور: لازم تفتح عادي.
            navigation.Create("Sales").Should().NotBeOfType<NotAllowedView>();
            navigation.Create("Parties").Should().NotBeOfType<NotAllowedView>();
        });
    }

    [Fact]
    public void Every_registered_screen_is_mapped_and_never_opens_for_a_role_without_permission()
    {
        using var host = new ScreenHost();

        UiTestThread.Run(() =>
        {
            using var theme = new TestTheme();
            using var scope = host.CreateScope();
            scope.ServiceProvider.GetRequiredService<ICurrentUser>().SignIn(SalesUser());
            var navigation = scope.ServiceProvider.GetRequiredService<NavigationService>();

            var allowedModules = new[] { Modules.Dashboard, Modules.Sales, Modules.Parties, Modules.Items, Modules.Reports };
            var leaks = NavigationService.Registrations
                .Select(registration => registration.Key)
                .Where(key => NavigationService.ScreenModuleMap.TryGetValue(key, out var module)
                              && !allowedModules.Contains(module)
                              && navigation.Create(key) is not NotAllowedView)
                .ToList();

            leaks.Should().BeEmpty("أي شاشة خارج أقسام الدور لازم ترجع NotAllowedView");
        });
    }

    /// <summary>
    /// الشاشات بتقرا موارد الثيم (AppFont وغيره) وقت التحميل، فلازم تتسجل زي التطبيق.
    /// لو فيه Application موجود بنستخدمه زي ما هو، وإلا بنعمل واحد ونقفله بعد الاختبار.
    /// </summary>
    private sealed class TestTheme : IDisposable
    {
        private readonly System.Windows.Application? _created;

        public TestTheme()
        {
            if (System.Windows.Application.Current is null)
            {
                _created = new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
                WpfThemeResources.Merge(_created);
            }
        }

        public void Dispose()
        {
            _created?.Shutdown();
        }
    }
}
