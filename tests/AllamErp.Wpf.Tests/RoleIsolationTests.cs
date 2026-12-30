using System.Collections.Generic;
using System.Linq;
using AllamErp.Application.Abstractions;
using AllamErp.Shared;
using AllamErp.Wpf.Navigation;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// اختبار أدوار على حكم التنقل نفسه: مستخدم بدور «مبيعات» مش بيفتح شاشات المرتبات
/// ولا الحسابات ولا التكلفة. الاختبار بيستخدم <see cref="NavigationService.DenialReason"/>
/// عشان يفحص الحكم من غير ما ينشئ شاشات (ومن غير ما يحتاج موارد ثيم أو خيط واجهة).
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
            [Modules.Stock] = new(true, false, false, false),
            [Modules.Reports] = new(true, false, false, false)
        }
    };

    private sealed class SignedIn : ICurrentUser
    {
        private readonly SessionUser _user;
        public SignedIn(SessionUser user) => _user = user;

        public int? UserId => _user.UserId;
        public string? UserName => _user.UserName;
        public string? FullName => _user.FullName;
        public string? RoleName => _user.RoleName;
        public bool CanViewCost => _user.CanViewCost;
        public bool HasPermission(string moduleKey, PermissionAction action) =>
            _user.Permissions.TryGetValue(moduleKey, out var permission) && permission.CanView && action == PermissionAction.View
                ? true
                : _user.Permissions.TryGetValue(moduleKey, out var p) && action switch
                {
                    PermissionAction.View => p.CanView,
                    PermissionAction.Create => p.CanCreate,
                    PermissionAction.Edit => p.CanEdit,
                    PermissionAction.Delete => p.CanDelete,
                    PermissionAction.Export => p.CanExport,
                    _ => false
                };
        public void SignIn(SessionUser user) { }
        public void SignOut() { }
    }

    [Fact]
    public void Sales_role_cannot_open_payroll_accounting_or_cost_screens()
    {
        var user = new SignedIn(SalesUser());

        var denied = new[]
        {
            "HrPayslips", "HrSettlementCalc", "GeneralLedger", "ChartOfAccounts", "VatReturn",
            "JournalEntry", "EmployeeEditor", "Branches", "Payroll", "PayrollRun",
            "ReportOrderActualCost", "SalesAnalysis", "TopCustomers"
        };

        foreach (var key in denied)
            NavigationService.DenialReason(key, user).Should().NotBeNull($"«{key}» مش لدور المبيعات");

        // شاشات الدور نفسه لازم تفضل مفتوحة.
        foreach (var key in new[] { "Sales", "Parties", "Items", "Stock", "Dashboard" })
            NavigationService.DenialReason(key, user).Should().BeNull($"«{key}» من شاشات دور المبيعات");
    }

    [Fact]
    public void No_screen_outside_the_role_modules_opens_for_a_sales_user()
    {
        var user = new SignedIn(SalesUser());
        var allowedModules = new[]
        {
            Modules.Dashboard, Modules.Sales, Modules.Parties, Modules.Items, Modules.Stock, Modules.Reports
        };

        var leaks = NavigationService.ScreenModuleMap
            .Where(pair => !allowedModules.Contains(pair.Value))
            .Where(pair => NavigationService.DenialReason(pair.Key, user) is null)
            .Select(pair => pair.Key + " → " + pair.Value)
            .OrderBy(text => text)
            .ToList();

        leaks.Should().BeEmpty("أي شاشة خارج أقسام الدور لازم ترجع سبب منع");
    }

    [Fact]
    public void Cost_screens_stay_closed_for_a_user_without_cost_permission()
    {
        var user = new SignedIn(SalesUser());

        var costScreens = NavigationService.CostOnlyScreenKeys.ToList();
        costScreens.Should().NotBeEmpty();

        var open = costScreens.Where(key => NavigationService.DenialReason(key, user) is null).ToList();
        open.Should().BeEmpty("شاشات التكلفة والربح والمرتبات مقفولة على اللي مش بيشوف التكلفة");
    }
}
