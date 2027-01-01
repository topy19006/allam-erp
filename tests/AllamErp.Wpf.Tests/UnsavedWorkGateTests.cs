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
        // فاضية عن قصد: كل شاشة ليها أمر حفظ بقت منفّذة IUnsavedWork.
        // أي اسم بيتحط هنا لازم يكون شغل متبقّي بجدّ — والقايمة بتنقص لحد ما تفضل فاضية.
    };

    /// <summary>
    /// شاشات معفاة بسبب مكتوب — مش شغل متبقّي:
    /// `InvoiceEditorViewModel` بيحفظ تلقائي بمؤقّت (AutosaveAsync)، فمفيش لحظة فيها
    /// شغل غير محفوظ، والسؤال «تحفظ؟» مالوش معنى هناك. لو الحفظ التلقائي اتشال يوم،
    /// الاسم ده لازم يخرج من هنا فورًا.
    /// </summary>
    private static readonly HashSet<string> Exempt = new(StringComparer.Ordinal)
    {
        "InvoiceEditorViewModel",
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
            if (Exempt.Contains(type.Name)) continue;                 // معفاة بسبب مكتوب

            offenders.Add($"{type.Name}: أوامر الحفظ اللي لقيتها [{string.Join(", ", commands)}]");
        }

        // العدد في أول سطر: القايمة المقطوعة خدعتنا مرتين (٥ بدل ٣٢، و٣٢ بدل ٣٣).
        offenders.Should().BeEmpty(
            $"شاشة فيها أمر حفظ ومش منفّذة IUnsavedWork — Esc هيخرج منها ويضيّع الشغل. العدد: {offenders.Count}\n"
            + string.Join("\n", offenders));
    }

    [Fact]
    public void A_pdf_export_command_is_not_treated_as_a_save_command()
    {
        // أمر التشغيل بيصدّر PDF بس — مفيش حفظ بيانات فيه، فمش شاشة إدخال محتاجة سؤال.
        var sheet = typeof(AllamErp.Wpf.ViewModels.ProductionOrderSheetViewModel);
        SaveCommands(sheet).Should().BeEmpty("تصدير PDF مش حفظ");

        sheet.GetProperties().Select(property => property.Name)
            .Should().Contain("SaveWorkSheetPdfCommand", "الأمر موجود — بس مستثنى عن قصد");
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

    /// <summary>
    /// أوامر الحفظ الحقيقية. **التصدير مش حفظ**: `SaveWorkSheetPdfCommand` بيطلّع PDF
    /// ومابيحفظش بيانات، فلو عدّيناه «حفظ» الحارس هيطلب من شاشات مالهاش ذنب — وبعدها
    /// الناس هتزوّد استثناءات لحد ما الحارس يبقى بلا معنى.
    /// </summary>
    internal static IEnumerable<string> SaveCommands(Type type) =>
        type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(property => typeof(ICommand).IsAssignableFrom(property.PropertyType))
            .Select(property => property.Name)
            .Where(name => name.StartsWith("Save", StringComparison.Ordinal)
                        || name.StartsWith("Create", StringComparison.Ordinal)
                        || name.StartsWith("Post", StringComparison.Ordinal))
            .Where(name => !name.Contains("Pdf", StringComparison.OrdinalIgnoreCase))
            .Where(name => !name.StartsWith("Export", StringComparison.Ordinal));
}
