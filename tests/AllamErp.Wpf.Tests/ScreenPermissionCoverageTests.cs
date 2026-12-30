using System;
using System.Collections.Generic;
using System.IO;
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
            "SalesProfitLost", "ReportProfitability", "DepartmentProfits",
            "ReportOrderActualCost", "SalesAnalysis", "TopCustomers", "SalesReturnsQuality",
            "ReportTopItems", "ReportQuality", "ReportIdleStock", "Items", "ItemCard", "Stock",
            "ProductionVariance", "ProductionWaste"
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

    /// <summary>
    /// بوابة ضد التكرار: أي View جديد في Views/Screens لازم يكون مسجّل في التنقل
    /// (وبالتالي مربوط بقسم في ScreenModules)، إلا اللي في الاستثناءات المعلّلة تحت.
    /// </summary>
    [Fact]
    public void Every_view_file_is_registered_in_navigation()
    {
        // مش شاشات تنقل: شاشة «مش مسموح» نفسها، ونموذج إدخال بيتفتح كحوار جوه شاشة الأوامر.
        var exempt = new HashSet<string>(StringComparer.Ordinal)
        {
            "NotAllowedView", "SewingOrderFormView"
        };

        var registered = NavigationService.Registrations
            .Select(registration => registration.ViewType.Name)
            .ToHashSet(StringComparer.Ordinal);

        var screensFolder = Path.Combine(FindRepositoryRoot(), "src", "AllamErp.Wpf", "Views", "Screens");
        var onDisk = Directory.GetFiles(screensFolder, "*.xaml")
            .Select(path => Path.GetFileNameWithoutExtension(path))
            .Where(name => !exempt.Contains(name))
            .Where(name => !registered.Contains(name))
            .OrderBy(name => name)
            .ToList();

        onDisk.Should().BeEmpty(
            "أي View مش مسجّل في التنقل مش بيتفحص صلاحيته أصلاً — سجّله أو ضيفه للاستثناءات بسبب واضح");
    }

    [Fact]
    public void Every_mapped_screen_still_has_a_view_type_that_exists()
    {
        var viewTypes = NavigationService.Registrations
            .Select(registration => registration.ViewType)
            .ToHashSet();

        var missing = NavigationService.ScreenModuleMap.Keys
            .Where(key => NavigationService.Registrations.All(registration => registration.Key != key))
            .OrderBy(key => key)
            .ToList();

        missing.Should().BeEmpty("خريطة الأقسام فيها شاشة مش مسجّلة في التنقل");
        viewTypes.Should().NotBeEmpty();
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "src", "AllamErp.Wpf")))
                return directory.FullName;
            directory = directory.Parent;
        }

        throw new InvalidOperationException("مش لاقي جذر الريبو من " + AppContext.BaseDirectory);
    }
}
