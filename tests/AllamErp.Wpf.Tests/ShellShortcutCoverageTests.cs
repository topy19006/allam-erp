using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// حارس اختصارات الشل: <c>ShellViewModel</c> بيدوّر على أوامر الشاشة الحالية **بالاسم عبر Reflection**
/// (<c>GetProperty("SaveCommand")</c> …). شاشة بتسمّي أمرها باسم تاني = الاختصار ميت.
/// الاختبار ده بيمسك **الجديد** بس: الشاشات اللي كانت ناقصة يوم ٢ يناير ٢٠٢٧ متسجّلة تحت كـbaseline،
/// وأي شاشة جديدة تظهر ناقصة بتفشّل الاختبار. القايمة هي الذاكرة، مش إذن بالسكوت.
/// </summary>
public sealed class ShellShortcutCoverageTests
{
    /// <summary>
    /// حالة الشاشات يوم ٢٠٢٧-٠١-٠٢، مقيسة من المصدر نفسه:
    /// إضافة ٤/١٦٨ · حفظ ١٧/١٦٨ · تحديث ٩٨/١٦٨ · طباعة ١١/١٦٨ · رجوع ٤٠/١٦٨.
    /// المفتاح = أول اسم بيقبله الشل للمجموعة (اللي في <c>RunOnScreen</c> أو <c>CanAddNew</c>).
    /// </summary>
    private static readonly Dictionary<string, string> Baseline = new()
    {
        // Add: 4/168 — الناقص النهارده 164 شاشة.
        ["AddCommand"] = "Accounting, AccountingHub, AccountingReports, AccountingStatements, AdminSettings, Approvals, Assets,
            Attendance, AuditLog, BankReconciliation, Branches, CashBoxes, CashCount, ChartOfAccounts, Cheques,
            Collections, CreditNotes, CustomerFabricCustody, CustomerStatement, Dashboard, DataExchange, DebtAging,
            DepartmentOrders, DepartmentProfits, Designs, DeviceSettings, Dtf, DtfCalculator, DtfOrder, DtfSheets,
            EmployeeFile, Employees, EtaInvoicing, Expenses, FinancialReport, FirstRunImport, GeneralLedger,
            GoodsReceiptEntry, HomeAlerts, HrAdjustmentRules, HrBadgeAttendance, HrContracts, HrDailyAlerts,
            HrEvaluations, HrLeaves, HrLoans, HrPayslips, HrSettlementCalc, HrTimeline, HrTurnover, Integrations, Invoice,
            InvoiceEditor, ItemCard, Items, JournalEntry, LabourCost, ManualJournals, MarginLadder, OpeningBalances,
            OperationModes, OwnerDashboard, PaperCenter, Parties, PartyAging, PartyDuplicates, PartyMerge, PartyProfile,
            PartyStatement, Payroll, PayrollRun, PeriodClose, Permissions, PieceRates, PriceChange, Printing,
            PrintingMaterials, Production, ProductionCapacity, ProductionDailyEntry, ProductionDelivery,
            ProductionDistribution, ProductionLog, ProductionOrderSheet, ProductionReopen, ProductionSchedule,
            ProductionStages, ProductionVariance, ProductionWaste, PurchaseMatch, PurchaseOrderEditor, PurchaseReports,
            PurchaseRequest, Purchases, Quotes, ReportCashForecast, ReportComparison, ReportDailyOps, ReportDeliveries,
            ReportDepartments, ReportIdleStock, ReportLostSales, ReportManagement, ReportMaterialUse,
            ReportOnTimeDelivery, ReportOrderActualCost, ReportPlanVsActual, ReportProductivity, ReportProfitability,
            ReportPurchaseUse, ReportQuality, ReportStockAging, ReportSupplierAging, ReportTopItems, ReportWaste,
            ReportYearOverYear, Reports, Sales, SalesAnalysis, SalesCredit, SalesFieldCollections, SalesInstallments,
            SalesProfitLost, SalesQuoteFollowUp, SalesReps, SalesReturnsQuality, SeparationRecovery, SeparationWorkspace,
            Settings, Settlement, SilkCalculator, SilkChangeLog, SilkJobForm, SilkMaterials, SilkOrderForm, SilkProfit,
            SilkQuality, SilkReceipt, SilkScreen, SilkScreens, SilkTech, SilkTicket, StagePayments, Statements, Stock,
            StockCount, StockReports, StockTransfer, Sublimation, SublimationCalculator, SublimationOrder,
            SublimationRolls, SupplierInvoice, SupplierReturn, SystemStatus, Tools, TopCustomers, Users, VatReturn,
            Vouchers, WarehouseTreeSetup, Warehouses, WorkerDues, WorkshopCustody",
        // Save: 17/168 — الناقص النهارده 151 شاشة.
        ["SaveCommand"] = "Accounting, AccountingHub, AccountingReports, AccountingStatements, Adjustments, AdminSettings, Approvals,
            Assets, Attendance, AuditLog, BankReconciliation, Branches, CashBoxes, Cheques, Collections, CreditNotes,
            CustomerFabricCustody, CustomerStatement, Dashboard, DataExchange, DebtAging, DepartmentOrders,
            DepartmentProfits, Designs, Dtf, DtfCalculator, DtfSheets, EmployeeFile, Employees, EtaInvoicing, Expenses,
            FinancialReport, GeneralLedger, GoodsReceiptEntry, HomeAlerts, HrAdjustmentRules, HrBadgeAttendance,
            HrContracts, HrDailyAlerts, HrEvaluations, HrLeaves, HrLoans, HrPayslips, HrSettlementCalc, HrTimeline,
            HrTurnover, Integrations, Invoice, InvoiceEditor, ItemCard, Items, LabourCost, Leaves, Loans, ManualJournals,
            MarginLadder, OpeningBalances, OperationModes, OwnerDashboard, PaperCenter, Parties, PartyAging,
            PartyDuplicates, PartyMerge, PartyProfile, PartyStatement, Payroll, PayrollRun, PeriodClose, PieceRates,
            PriceChange, Printing, Production, ProductionCapacity, ProductionDistribution, ProductionLog,
            ProductionOrderSheet, ProductionReopen, ProductionSchedule, ProductionStages, ProductionVariance,
            PurchaseMatch, PurchaseOrderEditor, PurchaseReports, PurchaseRequest, Purchases, Quotes, ReportCashForecast,
            ReportComparison, ReportDailyOps, ReportDeliveries, ReportDepartments, ReportIdleStock, ReportLostSales,
            ReportManagement, ReportMaterialUse, ReportOnTimeDelivery, ReportOrderActualCost, ReportPlanVsActual,
            ReportProductivity, ReportProfitability, ReportPurchaseUse, ReportQuality, ReportStockAging,
            ReportSupplierAging, ReportTopItems, ReportWaste, ReportYearOverYear, Reports, Sales, SalesAnalysis,
            SalesCredit, SalesFieldCollections, SalesInstallments, SalesProfitLost, SalesQuoteFollowUp, SalesReps,
            SalesReturnsQuality, SeparationRecovery, SeparationWorkspace, Settlement, SilkCalculator, SilkChangeLog,
            SilkMaterials, SilkOrderForm, SilkProfit, SilkQuality, SilkReceipt, SilkScreen, SilkScreens, SilkTicket,
            StagePayments, Statements, Stock, StockCount, StockReports, StockTransfer, Sublimation, SublimationCalculator,
            SublimationRolls, SupplierReturn, SystemStatus, Tools, TopCustomers, Users, VatReturn, Vouchers,
            WarehouseTreeSetup, Warehouses, WorkerDues, WorkshopCustody",
        // Refresh: 98/168 — الناقص النهارده 70 شاشة.
        ["RefreshCommand"] = "AccountingReports, AccountingStatements, Attendance, AuditLog, BankReconciliation, CustomerStatement,
            Dashboard, DataExchange, DebtAging, DeviceSettings, DtfCalculator, DtfOrder, EmployeeEditor, EmployeeFile,
            Employees, FirstRunImport, GeneralLedger, Integrations, InvoiceEditor, Items, OpeningBalances, OperationModes,
            OwnerDashboard, Parties, PartyMerge, PartyProfile, ProductionCapacity, ProductionDailyEntry, ProductionReopen,
            PurchaseMatch, Purchases, ReportCashForecast, ReportComparison, ReportDailyOps, ReportDeliveries,
            ReportDepartments, ReportIdleStock, ReportLostSales, ReportManagement, ReportMaterialUse,
            ReportOnTimeDelivery, ReportOrderActualCost, ReportPlanVsActual, ReportProductivity, ReportProfitability,
            ReportPurchaseUse, ReportQuality, ReportStockAging, ReportSupplierAging, ReportTopItems, ReportWaste,
            ReportYearOverYear, Reports, Sales, SeparationWorkspace, Settings, SilkCalculator, SilkJobForm, SilkMaterials,
            SilkOrderForm, SilkQuality, SilkReceipt, SilkScreens, SilkTech, SilkTicket, Statements, StockCount,
            SublimationCalculator, SublimationOrder, VatReturn",
        // Print: 11/168 — الناقص النهارده 157 شاشة.
        ["PrintCommand"] = "Accounting, AccountingHub, AccountingReports, AccountingStatements, Adjustments, AdminSettings, Approvals,
            Assets, Attendance, AuditLog, BankReconciliation, Branches, CashBoxes, CashCount, ChartOfAccounts, Cheques,
            Collections, CreditNotes, CustomerStatement, Dashboard, DataExchange, DebtAging, DepartmentOrders,
            DepartmentProfits, Designs, DeviceSettings, Dtf, DtfCalculator, DtfOrder, DtfSheets, EmployeeEditor,
            EmployeeFile, Employees, EtaInvoicing, Expenses, FinancialReport, FirstRunImport, GeneralLedger,
            GoodsReceiptEntry, HomeAlerts, HrAdjustmentRules, HrBadgeAttendance, HrContracts, HrDailyAlerts,
            HrEvaluations, HrLeaves, HrLoans, HrPayslips, HrSettlementCalc, HrTimeline, HrTurnover, Integrations,
            InvoiceEditor, ItemCard, Items, JournalEntry, LabourCost, Leaves, Loans, ManualJournals, MarginLadder,
            OpeningBalances, OperationModes, OwnerDashboard, Parties, PartyAging, PartyDuplicates, PartyMerge,
            PartyProfile, Payroll, PayrollRun, PeriodClose, Permissions, PieceRates, PriceChange, Printing,
            PrintingMaterials, Production, ProductionCapacity, ProductionDailyEntry, ProductionLog, ProductionOrderSheet,
            ProductionReopen, ProductionSchedule, ProductionStages, ProductionVariance, ProductionWaste, PurchaseMatch,
            PurchaseOrderEditor, PurchaseReports, PurchaseRequest, Purchases, Quotes, ReportCashForecast,
            ReportComparison, ReportDailyOps, ReportDeliveries, ReportDepartments, ReportIdleStock, ReportLostSales,
            ReportManagement, ReportMaterialUse, ReportOnTimeDelivery, ReportOrderActualCost, ReportPlanVsActual,
            ReportProductivity, ReportProfitability, ReportPurchaseUse, ReportQuality, ReportStockAging,
            ReportSupplierAging, ReportTopItems, ReportWaste, ReportYearOverYear, Sales, SalesAnalysis, SalesCredit,
            SalesFieldCollections, SalesInstallments, SalesProfitLost, SalesQuoteFollowUp, SalesReps, SalesReturnsQuality,
            SeparationRecovery, SeparationWorkspace, Settings, SilkCalculator, SilkChangeLog, SilkJobForm, SilkMaterials,
            SilkOrderForm, SilkProfit, SilkQuality, SilkReceipt, SilkScreen, SilkScreens, SilkTech, StagePayments,
            Statements, Stock, StockCount, StockReports, StockTransfer, Sublimation, SublimationCalculator,
            SublimationOrder, SublimationRolls, SupplierInvoice, SupplierReturn, SystemStatus, Tools, TopCustomers, Users,
            VatReturn, WarehouseTreeSetup, Warehouses, WorkshopCustody",
        // Back: 40/168 — الناقص النهارده 128 شاشة.
        ["BackCommand"] = "Accounting, AccountingHub, AccountingReports, AccountingStatements, Adjustments, AdminSettings, Approvals,
            Assets, Attendance, AuditLog, BankReconciliation, Branches, CashBoxes, CashCount, ChartOfAccounts, Cheques,
            CustomerStatement, Dashboard, DataExchange, DebtAging, DepartmentOrders, Designs, DeviceSettings, Dtf,
            DtfOrder, DtfSheets, EmployeeEditor, EmployeeFile, Employees, EtaInvoicing, Expenses, FinancialReport,
            FirstRunImport, GeneralLedger, HomeAlerts, HrAdjustmentRules, HrBadgeAttendance, HrContracts, HrDailyAlerts,
            HrEvaluations, HrLeaves, HrLoans, HrPayslips, HrSettlementCalc, HrTimeline, HrTurnover, Integrations, Invoice,
            Items, JournalEntry, LabourCost, Leaves, Loans, ManualJournals, MarginLadder, OpeningBalances, OwnerDashboard,
            PaperCenter, Parties, PartyDuplicates, Payroll, PayrollRun, PeriodClose, Permissions, PieceRates, PriceChange,
            Printing, Production, ProductionCapacity, ProductionDailyEntry, ProductionDelivery, ProductionDistribution,
            ProductionLog, ProductionOrderSheet, ProductionReopen, ProductionSchedule, ProductionStages,
            ProductionVariance, ProductionWaste, PurchaseMatch, Purchases, ReportCashForecast, ReportComparison,
            ReportDailyOps, ReportDeliveries, ReportDepartments, ReportIdleStock, ReportLostSales, ReportManagement,
            ReportMaterialUse, ReportOnTimeDelivery, ReportOrderActualCost, ReportPlanVsActual, ReportProductivity,
            ReportProfitability, ReportPurchaseUse, ReportQuality, ReportStockAging, ReportSupplierAging, ReportTopItems,
            ReportWaste, ReportYearOverYear, Reports, Sales, SalesCredit, SalesFieldCollections, SalesInstallments,
            SalesProfitLost, SalesQuoteFollowUp, SalesReps, SalesReturnsQuality, SeparationRecovery, SeparationWorkspace,
            Settings, Settlement, SilkScreen, SilkScreens, StagePayments, Statements, Stock, Sublimation, SystemStatus,
            Tools, Users, VatReturn, Vouchers, Warehouses, WorkerDues",
    };

    [Fact]
    public void Every_screen_covers_the_commands_the_shell_looks_up_by_name()
    {
        var groups = ShellCommandGroups();
        groups.Should().NotBeEmpty("الشل لازم يدوّر على أوامر الشاشة بالاسم، وإلا الاختبار ده مالوش معنى");

        var screens = ScreenNames();
        screens.Should().NotBeEmpty("لازم نلاقي شاشات مسجّلة في الشل");

        var declared = DeclaredCommandsByViewModel();
        var problems = new List<string>();

        foreach (var (key, alternatives) in groups)
        {
            var missing = screens
                .Where(screen => !alternatives.Any(name => declared.TryGetValue(screen + "ViewModel", out var set) && set.Contains(name)))
                .ToList();

            var known = (Baseline.TryGetValue(key, out var raw) ? raw : string.Empty)
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToHashSet(StringComparer.Ordinal);

            var fresh = missing.Where(screen => !known.Contains(screen)).ToList();
            if (fresh.Count == 0) continue;

            problems.Add($"[{key}] ناقص جديد ({fresh.Count}): " + string.Join(", ", fresh));
        }

        problems.Should().BeEmpty(
            $"فحصت {screens.Count}/{screens.Count} شاشة · " +
            $"{problems.Count} مجموعة فيها شاشات ناقصة جديدة · " +
            "الشاشة اللي مالهاش الأمر، الاختصار بتاعه بيسكت من غير ما يقول حاجة:\n" +
            string.Join("\n", problems));
    }

    /// <summary>المجموعات اللي الشل بيدوّر عليها، مقروءة من <c>ShellViewModel.cs</c> نفسه — مش قايمة مكتوبة بإيد.</summary>
    private static Dictionary<string, string[]> ShellCommandGroups()
    {
        var text = File.ReadAllText(Path.Combine(SourceRoot(), "src", "AllamErp.Wpf", "ViewModels", "ShellViewModel.cs"));
        var groups = new Dictionary<string, string[]>(StringComparer.Ordinal);

        foreach (Match call in Regex.Matches(text, @"RunOnScreen\(([^)]*)\)"))
        {
            if (call.Groups[1].Value.Contains("params")) continue;
            var names = Regex.Matches(call.Groups[1].Value, "\"([A-Za-z]\\w*)\"")
                .Select(match => match.Groups[1].Value)
                .ToArray();
            if (names.Length > 0) groups[names[0]] = names;
        }

        var canAdd = Regex.Match(text, @"private bool CanAddNew\(\)\s*\{(?<body>.*?)\n    \}", RegexOptions.Singleline);
        if (canAdd.Success)
        {
            var names = Regex.Matches(canAdd.Groups["body"].Value, "\"([A-Za-z]\\w*)\"")
                .Select(match => match.Groups[1].Value)
                .ToArray();
            if (names.Length > 0) groups[names[0]] = names;
        }

        return groups;
    }

    private static List<string> ScreenNames()
    {
        var directory = Path.Combine(SourceRoot(), "src", "AllamErp.Wpf", "Navigation", "Registrations");
        return Directory.GetFiles(directory, "*.cs")
            .Select(path => Regex.Match(File.ReadAllText(path), @"typeof\((\w+)View\)"))
            .Where(match => match.Success)
            .Select(match => match.Groups[1].Value)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>أوامر كل ViewModel: اللي بيتولّد من <c>[RelayCommand]</c> + أي <c>ICommand</c> مكتوب بإيد — في كل ملفات الـpartial بتاعته.</summary>
    private static Dictionary<string, HashSet<string>> DeclaredCommandsByViewModel()
    {
        var filesByClass = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var directory = Path.Combine(SourceRoot(), "src", "AllamErp.Wpf", "ViewModels");

        foreach (var path in Directory.GetFiles(directory, "*.cs"))
        {
            var text = File.ReadAllText(path);
            foreach (Match match in Regex.Matches(text, @"\bclass\s+(\w+)"))
            {
                if (!filesByClass.TryGetValue(match.Groups[1].Value, out var list))
                {
                    list = new List<string>();
                    filesByClass[match.Groups[1].Value] = list;
                }
                if (!list.Contains(path)) list.Add(path);
            }
        }

        var result = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var (name, files) in filesByClass)
        {
            var commands = new HashSet<string>(StringComparer.Ordinal);
            foreach (var path in files)
            {
                var lines = File.ReadAllLines(path);
                for (var index = 0; index < lines.Length; index++)
                {
                    if (lines[index].Contains("[RelayCommand"))
                    {
                        for (var probe = index; probe < Math.Min(index + 6, lines.Length); probe++)
                        {
                            var method = Regex.Match(lines[probe], @"\b(?:public|private|internal|protected)\s+(?:async\s+)?(?:Task|void|ValueTask|bool)\s+(\w+)\s*\(");
                            if (!method.Success) continue;
                            var methodName = method.Groups[1].Value;
                            if (methodName.EndsWith("Async", StringComparison.Ordinal)) methodName = methodName[..^5];
                            commands.Add(methodName + "Command");
                            break;
                        }
                    }

                    foreach (Match property in Regex.Matches(lines[index], @"\bpublic\s+(?:ICommand|IAsyncRelayCommand|IRelayCommand|RelayCommand|AsyncRelayCommand)\s+(\w+)"))
                    {
                        commands.Add(property.Groups[1].Value);
                    }
                }
            }
            result[name] = commands;
        }

        return result;
    }

    private static string SourceRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        for (var level = 0; level < 10 && directory is not null; level++, directory = directory.Parent)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "src", "AllamErp.Wpf", "Theme")))
            {
                return directory.FullName;
            }
        }

        throw new DirectoryNotFoundException("مش لاقي شجرة المصدر من " + AppContext.BaseDirectory);
    }
}
