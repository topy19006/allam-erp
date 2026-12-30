using System.Linq;
using AllamErp.Wpf.Navigation;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// بند الصلاحيات: مفيش شاشة مسجّلة من غير قسم، ومفيش قسم مش معروف،
/// والشاشات المالية/المرتبات بتطلب «يشوف التكلفة».
/// الاختبارات دي بتمنع رجوع الفجوة اللي كانت بتخلي ٣٤ شاشة تفتح لأي مستخدم.
/// </summary>
public sealed class ScreenPermissionCoverageTests
{
    [Fact]
    public void Every_registered_screen_is_bound_to_a_module()
    {
        var unmapped = NavigationService.Registrations
            .Select(r => r.Key)
            .Where(key => !NavigationService.ScreenModuleMap.ContainsKey(key))
            .OrderBy(key => key)
            .ToList();

        unmapped.Should().BeEmpty(
            "الشاشة اللي مش مربوطة بقسم بتفتح لأي مستخدم مسجل — ودي كانت ثغرة في ٣٤ شاشة");
    }

    [Fact]
    public void Every_screen_module_is_a_known_module()
    {
        var known = AllamErp.Shared.Modules.All.ToHashSet(System.StringComparer.Ordinal);

        var unknown = NavigationService.ScreenModuleMap
            .Where(pair => !known.Contains(pair.Value))
            .Select(pair => pair.Key + " → " + pair.Value)
            .ToList();

        unknown.Should().BeEmpty("مفتاح قسم مش موجود في Modules.All مش هيتفحص صح");
    }

    [Fact]
    public void Payroll_and_profit_screens_require_cost_permission()
    {
        NavigationService.CostOnlyScreenKeys.Should().Contain(new[]
        {
            "Payroll", "PayrollRun", "HrPayslips", "HrSettlementCalc", "HrLoans",
            "SalesProfitLost", "ReportProfitability", "DepartmentProfits"
        });
    }

    [Fact]
    public void Sensitive_screens_are_not_left_unmapped()
    {
        // العينة دي كانت كلها مفتوحة لأي دور قبل الإصلاح.
        var mustBeMapped = new[]
        {
            "HrPayslips", "HrSettlementCalc", "HrLoans", "GeneralLedger", "ChartOfAccounts",
            "VatReturn", "DebtAging", "JournalEntry", "SalesProfitLost", "SalesCredit",
            "EmployeeEditor", "Branches", "DeviceSettings", "FirstRunImport"
        };

        var missing = mustBeMapped
            .Where(key => !NavigationService.ScreenModuleMap.ContainsKey(key))
            .ToList();

        missing.Should().BeEmpty();
    }
}
