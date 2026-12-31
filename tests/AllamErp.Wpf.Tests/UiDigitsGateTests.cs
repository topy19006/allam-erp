using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// بوابة الأرقام: كل رقم في الواجهة لاتيني (0-9). الأرقام العربي-هندية (٠-٩) كانت بتتسرّب
/// في نصوص زي شرائح أعمار الديون «٣١-٦٠» و«هامش ٢٠٪»، والمستخدم بيشوف شكلين للأرقام
/// في نفس الشاشة. الاختبار بيمسح نصوص الواجهة (XAML وViewModels) ويفشل لو رجع أي رقم عربي-هندي.
///
/// ملفات لسه ما اتحوّلتش مسجّلة في Pending — القايمة دي لازم **تقصر** كل مرحلة، وممنوع تزيد.
/// </summary>
public sealed class UiDigitsGateTests
{
    private static readonly Regex XamlText = new("(Text|Content|Header|ToolTip)=\"([^\"]*)\"", RegexOptions.Compiled);
    private static readonly Regex CsLiteral = new("\"([^\"\n]*)\"", RegexOptions.Compiled);

    private static bool HasArabicIndic(string text) =>
        text.Any(ch => (ch >= '\u0660' && ch <= '\u0669') || (ch >= '\u06F0' && ch <= '\u06F9'));

    [Fact]
    public void No_ui_text_uses_arabic_indic_digits()
    {
        var root = SourceRoot();
        var problems = new List<string>();

        foreach (var file in Directory.GetFiles(Path.Combine(root, "src", "AllamErp.Wpf"), "*.xaml", SearchOption.AllDirectories))
        {
            var relative = Relative(root, file);
            if (Pending.Contains(relative)) continue;

            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                if (lines[i].TrimStart().StartsWith("<!--", StringComparison.Ordinal)) continue;
                foreach (Match match in XamlText.Matches(lines[i]))
                {
                    if (!HasArabicIndic(match.Groups[2].Value)) continue;
                    problems.Add($"{relative}:{i + 1} {match.Groups[2].Value}");
                    break;
                }
            }
        }

        problems.Should().BeEmpty("نصوص الواجهة بأرقام لاتينية بس:\n" + string.Join("\n", problems));
    }

    [Fact]
    public void No_view_model_string_uses_arabic_indic_digits()
    {
        var root = SourceRoot();
        var problems = new List<string>();
        var folder = Path.Combine(root, "src", "AllamErp.Wpf", "ViewModels");

        foreach (var file in Directory.GetFiles(folder, "*.cs", SearchOption.AllDirectories))
        {
            var relative = Relative(root, file);
            if (Pending.Contains(relative)) continue;

            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                if (lines[i].TrimStart().StartsWith("//", StringComparison.Ordinal)) continue;
                foreach (Match match in CsLiteral.Matches(lines[i]))
                {
                    if (!HasArabicIndic(match.Groups[1].Value)) continue;
                    problems.Add($"{relative}:{i + 1} {match.Groups[1].Value}");
                    break;
                }
            }
        }

        problems.Should().BeEmpty("نصوص الـViewModels بأرقام لاتينية بس:\n" + string.Join("\n", problems));
    }

    /// <summary>الملفات اللي لسه فيها أرقام عربي-هندية — بتقصر كل مرحلة وممنوع تزيد.</summary>
    private static readonly string[] Pending =
    {
        "src/AllamErp.Wpf/Views/ActivationWindow.xaml",
        "src/AllamErp.Wpf/Views/FilmPrintWindow.xaml",
        "src/AllamErp.Wpf/Views/PricingWindow.xaml",
        "src/AllamErp.Wpf/Views/RecoveryCodeWindow.xaml",
        "src/AllamErp.Wpf/Views/Screens/AdminSettingsView.xaml",
        "src/AllamErp.Wpf/Views/Screens/ChequesView.xaml",
        "src/AllamErp.Wpf/Views/Screens/DashboardView.xaml",
        "src/AllamErp.Wpf/Views/Screens/DeviceSettingsView.xaml",
        "src/AllamErp.Wpf/Views/Screens/DtfCalculatorView.xaml",
        "src/AllamErp.Wpf/Views/Screens/HrDailyAlertsView.xaml",
        "src/AllamErp.Wpf/Views/Screens/HrEvaluationsView.xaml",
        "src/AllamErp.Wpf/Views/Screens/InvoiceEditorView.xaml",
        "src/AllamErp.Wpf/Views/Screens/InvoiceView.xaml",
        "src/AllamErp.Wpf/Views/Screens/MarginLadderView.xaml",
        "src/AllamErp.Wpf/Views/Screens/PartyProfileView.xaml",
        "src/AllamErp.Wpf/Views/Screens/PayrollRunView.xaml",
        "src/AllamErp.Wpf/Views/Screens/PriceChangeView.xaml",
        "src/AllamErp.Wpf/Views/Screens/ProductionView.xaml",
        "src/AllamErp.Wpf/Views/Screens/ProductionWasteView.xaml",
        "src/AllamErp.Wpf/Views/Screens/ReportCashForecastView.xaml",
        "src/AllamErp.Wpf/Views/Screens/ReportIdleStockView.xaml",
        "src/AllamErp.Wpf/Views/Screens/ReportQualityView.xaml",
        "src/AllamErp.Wpf/Views/Screens/ReportStockAgingView.xaml",
        "src/AllamErp.Wpf/Views/Screens/SalesInstallmentsView.xaml",
        "src/AllamErp.Wpf/Views/Screens/SalesView.xaml",
        "src/AllamErp.Wpf/Views/Screens/SeparationWorkspaceView.xaml",
        "src/AllamErp.Wpf/Views/Screens/SewingOrderFormView.xaml",
        "src/AllamErp.Wpf/Views/Screens/SilkCalculatorView.xaml",
        "src/AllamErp.Wpf/Views/Screens/SilkReceiptView.xaml",
        "src/AllamErp.Wpf/Views/Screens/StagePaymentsView.xaml",
        "src/AllamErp.Wpf/Views/Screens/StockTransferView.xaml",
        "src/AllamErp.Wpf/Views/Screens/SublimationCalculatorView.xaml",
        "src/AllamErp.Wpf/Views/Screens/SublimationView.xaml",
        "src/AllamErp.Wpf/Views/Screens/UsersView.xaml",
        "src/AllamErp.Wpf/Views/SeparationPreferencesWindow.xaml",
        "src/AllamErp.Wpf/ViewModels/AccountingViewModel.cs",
        "src/AllamErp.Wpf/ViewModels/CollectionsViewModel.cs",
        "src/AllamErp.Wpf/ViewModels/CustomerFabricCustodyViewModel.cs",
        "src/AllamErp.Wpf/ViewModels/DashboardViewModel.cs",
        "src/AllamErp.Wpf/ViewModels/DepartmentOrdersViewModel.cs",
        "src/AllamErp.Wpf/ViewModels/DtfCalculatorViewModel.cs",
        "src/AllamErp.Wpf/ViewModels/Insights/ReportCashForecastViewModel.cs",
        "src/AllamErp.Wpf/ViewModels/Insights/ReportSupplierAgingViewModel.cs",
        "src/AllamErp.Wpf/ViewModels/Insights/ReportYearOverYearViewModel.cs",
        "src/AllamErp.Wpf/ViewModels/InventoryViewModel.cs",
        "src/AllamErp.Wpf/ViewModels/InvoiceEditorViewModel.cs",
        "src/AllamErp.Wpf/ViewModels/InvoiceViewModel.cs",
        "src/AllamErp.Wpf/ViewModels/ItemCardViewModel.cs",
        "src/AllamErp.Wpf/ViewModels/MarginLadderViewModel.cs",
        "src/AllamErp.Wpf/ViewModels/PaperCenterViewModel.cs",
        "src/AllamErp.Wpf/ViewModels/PartiesViewModel.cs",
        "src/AllamErp.Wpf/ViewModels/PartyProfileViewModel.cs",
        "src/AllamErp.Wpf/ViewModels/PayrollRunViewModel.cs",
        "src/AllamErp.Wpf/ViewModels/PriceChangeViewModel.cs",
        "src/AllamErp.Wpf/ViewModels/PricingViewModel.cs",
        "src/AllamErp.Wpf/ViewModels/ProductionCapacityViewModel.cs",
        "src/AllamErp.Wpf/ViewModels/ProductionOrderSheetViewModel.cs",
        "src/AllamErp.Wpf/ViewModels/PurchaseReportsViewModel.cs",
        "src/AllamErp.Wpf/ViewModels/QuotesViewModel.cs",
        "src/AllamErp.Wpf/ViewModels/ReportIdleStockViewModel.cs",
        "src/AllamErp.Wpf/ViewModels/ReportStockAgingViewModel.cs",
        "src/AllamErp.Wpf/ViewModels/SalesViewModel.cs",
        "src/AllamErp.Wpf/ViewModels/SeparationWorkspaceViewModel.cs",
        "src/AllamErp.Wpf/ViewModels/SewingOrderFormViewModel.cs",
        "src/AllamErp.Wpf/ViewModels/ShellViewModel.cs",
        "src/AllamErp.Wpf/ViewModels/SilkMaterialsViewModel.cs",
        "src/AllamErp.Wpf/ViewModels/SilkOrderFormViewModel.cs",
        "src/AllamErp.Wpf/ViewModels/SilkReceiptViewModel.cs",
        "src/AllamErp.Wpf/ViewModels/SilkTechViewModel.cs",
        "src/AllamErp.Wpf/ViewModels/StockCountViewModel.cs",
        "src/AllamErp.Wpf/ViewModels/StockReportsViewModel.cs",
        "src/AllamErp.Wpf/ViewModels/StockViewModel.cs",
        "src/AllamErp.Wpf/ViewModels/SublimationCalculatorViewModel.cs",
        "src/AllamErp.Wpf/ViewModels/WorkshopCustodyViewModel.cs",
    };

    private static string Relative(string root, string file) =>
        Path.GetRelativePath(root, file).Replace('\\', '/');

    private static string SourceRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        for (var level = 0; level < 10 && directory is not null; level++, directory = directory.Parent)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "src", "AllamErp.Wpf", "ViewModels")))
            {
                return directory.FullName;
            }
        }

        throw new DirectoryNotFoundException("مش لاقي شجرة المصدر من " + AppContext.BaseDirectory);
    }
}
