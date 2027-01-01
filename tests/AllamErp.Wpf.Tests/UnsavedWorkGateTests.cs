using System.Reflection;
using System.Windows.Input;
using AllamErp.Wpf.Shell;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// حارس «شاشة بتحفظ لازم تسأل قبل ما الشغل يضيع».
///
/// Esc مربوط بـ«رجوع» على مستوى النافذة كلها. أي شاشة إدخال فيها أمر حفظ ومش منفّذة
/// <see cref="IUnsavedWork"/> معناها إن Esc بيخرج منها وياخد اللي اتكتب معاه.
///
/// الفحص بالـreflection على الأنواع نفسها، مش على نص ملف: الملف بيتغيّر والفحص النصي
/// بيتنسى أو بيتكسر على تعليق.
/// </summary>
public sealed class UnsavedWorkGateTests
{
    /// <summary>
    /// الشاشات اللي لسه ما اتحوّلتش. كل اسم هنا لازم يتشال في نفس الدفعة اللي بتحوّله —
    /// والقايمة دي مش إذن دائم، هي عدّاد شغل متبقّي.
    /// </summary>
    private static readonly HashSet<string> Pending = new(StringComparer.Ordinal)
    {
        // بيحفظ تلقائي بمؤقّت (AutosaveAsync) فمفيش شغل بيضيع منه — محتاج قرار:
        // ينفّذ الواجهة ويرجّع false دايمًا، ولا يفضل في القايمة.
        "InvoiceEditorViewModel",
        "AssetsViewModel",
        "BankReconciliationViewModel",
        "BranchesViewModel",
        "CashBoxesViewModel",
        "CashCountViewModel",
        "CreditNotesViewModel",
        "DeviceSettingsViewModel",
        "DtfOrderViewModel",
        "EmployeeEditorViewModel",
        "ExpensesViewModel",
        "IntegrationsViewModel",
        "PermissionsViewModel",
        "PrintingMaterialsViewModel",
        "ProductionDailyEntryViewModel",
        "ProductionDeliveryViewModel",
        "ProductionWasteViewModel",
        "PurchaseRequestViewModel",
        "QuotesViewModel",
        "SettingsViewModel",
        "SilkJobFormViewModel",
        "SilkTechViewModel",
        "StageEditorViewModel",
        "StockTransferViewModel",
        "SublimationOrderViewModel",
        "SupplierEditorViewModel",
        "SupplierInvoiceViewModel",
        "SupplierReturnViewModel",
        "UsersViewModel",
        "WorkshopCustodyViewModel",
    };

    [Fact]
    public void Every_screen_with_a_save_command_asks_before_escape_throws_the_work_away()
    {
        var offenders = new List<string>();

        foreach (var type in Screens())
        {
            var commands = SaveCommands(type).ToList();
            if (commands.Count == 0) continue;                       // شاشة عرض، مالهاش حفظ
            if (typeof(IUnsavedWork).IsAssignableFrom(type)) continue; // متغطّاة
            if (Pending.Contains(type.Name)) continue;                // لسه في الطابور

            offenders.Add($"{type.Name}: أوامر الحفظ اللي لقيتها [{string.Join(", ", commands)}]");
        }

        offenders.Should().BeEmpty(
            "شاشة فيها أمر حفظ ومش منفّذة IUnsavedWork — Esc هيخرج منها ويضيّع الشغل:\n"
            + string.Join("\n", offenders));
    }

    [Fact]
    public void Converted_screens_are_removed_from_the_pending_list()
    {
        var stillListed = Screens()
            .Where(type => typeof(IUnsavedWork).IsAssignableFrom(type))
            .Where(type => Pending.Contains(type.Name))
            .Select(type => type.Name)
            .ToList();

        stillListed.Should().BeEmpty("الشاشات دي اتحوّلت — شيلها من Pending: " + string.Join(", ", stillListed));
    }

    private static IEnumerable<Type> Screens() =>
        typeof(AllamErp.Wpf.Shell.IUnsavedWork).Assembly.GetTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false })
            .Where(type => type.Namespace == "AllamErp.Wpf.ViewModels")
            .Where(type => type.Name.EndsWith("ViewModel", StringComparison.Ordinal));

    private static IEnumerable<string> SaveCommands(Type type) =>
        type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(property => typeof(ICommand).IsAssignableFrom(property.PropertyType))
            .Select(property => property.Name)
            .Where(name => name.StartsWith("Save", StringComparison.Ordinal)
                        || name.StartsWith("Create", StringComparison.Ordinal)
                        || name.StartsWith("Post", StringComparison.Ordinal));
}
