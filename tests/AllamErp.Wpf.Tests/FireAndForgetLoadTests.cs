using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// `_ = LoadAsync();` بيسيب الاستثناء في Task محدش بيقراه: الشاشة تفضل فاضية أو ببيانات
/// قديمة، والمستخدم مش عارف ليه. الطريق الصح <c>UiTask.Fire</c> — بيمسك ويعرض برقم مرجعي.
/// الاختبار بيمنع رجوع النمط في الملفات اللي اتحوّلت، وبيتأكد إن كل استثناء في البيسلاين ليه سبب.
/// </summary>
public sealed class FireAndForgetLoadTests
{
    private static readonly Regex FireAndForgetLoad =
        new(@"_ = (?:[\w\.]*\.)?(?:Load|Reload|Refresh)\w*Async\(", RegexOptions.Compiled);

    [Theory]
    [InlineData("ViewModels", "EmployeesViewModel.cs")]
    [InlineData("ViewModels", "EtaInvoicingViewModel.cs")]
    [InlineData("ViewModels", "ItemCardViewModel.cs")]
    [InlineData("ViewModels", "PartyProfileViewModel.cs")]
    [InlineData("ViewModels", "PrintingMaterialsViewModel.cs")]
    [InlineData("ViewModels", "ProductionDeliveryViewModel.cs")]
    [InlineData("ViewModels", "ProductionDistributionViewModel.cs")]
    [InlineData("ViewModels", "ProductionOrderSheetViewModel.cs")]
    [InlineData("ViewModels", "PurchaseReportsViewModel.cs")]
    [InlineData("ViewModels", "SettlementViewModel.cs")]
    [InlineData("ViewModels", "StagePaymentsViewModel.cs")]
    [InlineData("ViewModels", "StockReportsViewModel.cs")]
    [InlineData("ViewModels", "WorkerDuesViewModel.cs")]
    [InlineData("ViewModels", "InventoryViewModel.cs")]
    [InlineData("ViewModels", "PartiesViewModel.cs")]
    [InlineData("ViewModels", "PurchasesViewModel.cs")]
    [InlineData("ViewModels", "SalesViewModel.cs")]
    [InlineData("ViewModels", "StockViewModel.cs")]
    [InlineData("ViewModels", "SupplierReturnViewModel.cs")]
    [InlineData("ViewModels", "WorkshopCustodyViewModel.cs")]
    [InlineData("ViewModels", "SilkJobFormViewModel.cs")]
    [InlineData("ViewModels", "SilkScreenViewModel.cs")]
    [InlineData("ViewModels", "CustomerFabricCustodyViewModel.cs")]
    [InlineData("ViewModels", "SalesHrViewModels3.cs")]
    public void Loads_go_through_UiTask(string folder, string file)
    {
        var path = Path.Combine(RepoRoot(), "src", "AllamErp.Wpf", folder, file);
        File.Exists(path).Should().BeTrue("الملف لازم يكون موجود: " + path);

        var offenders = File.ReadAllLines(path)
            .Where(line => !line.TrimStart().StartsWith("//") && FireAndForgetLoad.IsMatch(line))
            .ToList();

        offenders.Should().BeEmpty("التحميل لازم يمر على UiTask.Fire عشان الاستثناء ما يتوهش: "
            + string.Join(" | ", offenders));
    }

    [Fact]
    public void Every_fire_and_forget_baseline_line_carries_a_reason()
    {
        var baseline = Path.Combine(RepoRoot(), "scripts", "fire-and-forget-baseline.txt");
        File.Exists(baseline).Should().BeTrue("بيسلاين البوابة لازم يكون في الريبو: " + baseline);

        var lines = File.ReadAllLines(baseline)
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && !line.StartsWith("#"))
            .ToList();

        lines.Should().NotBeEmpty();

        foreach (var line in lines)
        {
            var parts = line.Split('|');
            parts.Should().HaveCountGreaterThanOrEqualTo(3, "الشكل: المسار | الدالة | السبب — " + line);
            parts[1].Trim().Should().NotBeNullOrWhiteSpace("اسم الدالة مطلوب: " + line);
            parts[2].Trim().Should().NotBeNullOrWhiteSpace("سطر من غير سبب = تجاهل مكتوب مش قرار: " + line);
        }
    }

    private static string RepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        for (var level = 0; level < 10 && directory is not null; level++, directory = directory.Parent)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "src", "AllamErp.Wpf")))
                return directory.FullName;
        }

        throw new DirectoryNotFoundException("مش لاقي جذر الريبو من " + AppContext.BaseDirectory);
    }
}
