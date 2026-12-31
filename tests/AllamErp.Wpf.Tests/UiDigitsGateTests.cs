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
        "Views/ActivationWindow.xaml",
        "Views/FilmPrintWindow.xaml",
        "Views/PricingWindow.xaml",
        "Views/RecoveryCodeWindow.xaml",
        "Views/Screens/AdminSettingsView.xaml",
        "Views/Screens/ChequesView.xaml",
        "Views/Screens/DashboardView.xaml",
        "Views/Screens/DeviceSettingsView.xaml",
        "Views/Screens/DtfCalculatorView.xaml",
        "Views/Screens/HrDailyAlertsView.xaml",
        "Views/Screens/HrEvaluationsView.xaml",
        "Views/Screens/InvoiceEditorView.xaml",
        "Views/Screens/InvoiceView.xaml",
        "Views/Screens/MarginLadderView.xaml",
        "Views/Screens/PartyProfileView.xaml",
        "Views/Screens/PayrollRunView.xaml",
        "Views/Screens/PriceChangeView.xaml",
        "Views/Screens/ProductionView.xaml",
        "Views/Screens/ProductionWasteView.xaml",
        "Views/Screens/ReportCashForecastView.xaml",
        "Views/Screens/ReportIdleStockView.xaml",
        "Views/Screens/ReportQualityView.xaml",
        "Views/Screens/ReportStockAgingView.xaml",
        "Views/Screens/SalesInstallmentsView.xaml",
        "Views/Screens/SalesView.xaml",
        "Views/Screens/SeparationWorkspaceView.xaml",
        "Views/Screens/SewingOrderFormView.xaml",
        "Views/Screens/SilkCalculatorView.xaml",
        "Views/Screens/SilkReceiptView.xaml",
        "Views/Screens/StagePaymentsView.xaml",
        "Views/Screens/StockTransferView.xaml",
        "Views/Screens/SublimationCalculatorView.xaml",
        "Views/Screens/SublimationView.xaml",
        "Views/Screens/UsersView.xaml",
        "Views/SeparationPreferencesWindow.xaml",
        "ViewModels/AccountingViewModel.cs",
        "ViewModels/CollectionsViewModel.cs",
        "ViewModels/CustomerFabricCustodyViewModel.cs",
        "ViewModels/DashboardViewModel.cs",
        "ViewModels/DepartmentOrdersViewModel.cs",
        "ViewModels/DtfCalculatorViewModel.cs",
        "ViewModels/Insights/ReportCashForecastViewModel.cs",
        "ViewModels/Insights/ReportSupplierAgingViewModel.cs",
        "ViewModels/Insights/ReportYearOverYearViewModel.cs",
        "ViewModels/InventoryViewModel.cs",
        "ViewModels/InvoiceEditorViewModel.cs",
        "ViewModels/InvoiceViewModel.cs",
        "ViewModels/ItemCardViewModel.cs",
        "ViewModels/MarginLadderViewModel.cs",
        "ViewModels/PaperCenterViewModel.cs",
        "ViewModels/PartiesViewModel.cs",
        "ViewModels/PartyProfileViewModel.cs",
        "ViewModels/PayrollRunViewModel.cs",
        "ViewModels/PriceChangeViewModel.cs",
        "ViewModels/PricingViewModel.cs",
        "ViewModels/ProductionCapacityViewModel.cs",
        "ViewModels/ProductionOrderSheetViewModel.cs",
        "ViewModels/PurchaseReportsViewModel.cs",
        "ViewModels/QuotesViewModel.cs",
        "ViewModels/ReportIdleStockViewModel.cs",
        "ViewModels/ReportStockAgingViewModel.cs",
        "ViewModels/SalesViewModel.cs",
        "ViewModels/SeparationWorkspaceViewModel.cs",
        "ViewModels/SewingOrderFormViewModel.cs",
        "ViewModels/ShellViewModel.cs",
        "ViewModels/SilkMaterialsViewModel.cs",
        "ViewModels/SilkOrderFormViewModel.cs",
        "ViewModels/SilkReceiptViewModel.cs",
        "ViewModels/SilkTechViewModel.cs",
        "ViewModels/StockCountViewModel.cs",
        "ViewModels/StockReportsViewModel.cs",
        "ViewModels/StockViewModel.cs",
        "ViewModels/SublimationCalculatorViewModel.cs",
        "ViewModels/WorkshopCustodyViewModel.cs",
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
