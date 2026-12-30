using System;
using System.Collections.Generic;
using System.IO;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// حارس على الشاشات: أزرار المستندات الحساسة (اعتماد مسير، إغلاق فترة، اعتماد طلب،
/// إلغاء أمر شراء، حذف نهائي) لازم تفضل مربوطة بـPermissionGate.
/// </summary>
public sealed class PermissionGateCoverageTests
{
    private static readonly (string File, string Action)[] GatedButtons =
    {
        ("PayrollRunView.xaml", "Edit"),
        ("PeriodCloseView.xaml", "Edit"),
        ("AccountingView.xaml", "Edit"),
        ("ManualJournalsView.xaml", "Edit"),
        ("ManualJournalsView.xaml", "Delete"),
        ("PurchasesView.xaml", "Delete"),
        ("PurchaseRequestView.xaml", "Edit"),
        ("LeavesView.xaml", "Edit"),
        ("HrLeavesView.xaml", "Edit"),
        ("ApprovalsView.xaml", "Edit"),
        ("StockCountView.xaml", "Edit"),
        ("SeparationRecoveryView.xaml", "Delete"),
        ("ToolsView.xaml", "Delete")
    };

    [Fact]
    public void Sensitive_document_buttons_stay_behind_a_permission_gate()
    {
        var screens = Path.Combine(FindRepositoryRoot(), "src", "AllamErp.Wpf", "Views", "Screens");

        var missing = new List<string>();
        foreach (var (file, action) in GatedButtons)
        {
            var path = Path.Combine(screens, file);
            if (!File.Exists(path))
            {
                missing.Add($"{file}: الملف مش موجود");
                continue;
            }

            var text = File.ReadAllText(path);
            if (!text.Contains($"controls:PermissionGate.Action=\"{action}\"", StringComparison.Ordinal))
                missing.Add($"{file}: مفيش PermissionGate.Action=\"{action}\"");
            if (!text.Contains("xmlns:controls=\"clr-namespace:AllamErp.Wpf.Controls\"", StringComparison.Ordinal))
                missing.Add($"{file}: مفيش xmlns:controls");
        }

        missing.Should().BeEmpty("كل زرار مستند حساس لازم يفضل مربوط بالصلاحية");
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
