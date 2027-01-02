using System.IO;
using FluentAssertions;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// بوابة تقريب الفلوس: في مسارات الفلوس ممنوع <c>Math.Round</c> من غير <c>MidpointRounding</c> صريح.
///
/// السبب: الافتراضي في .NET هو <b>ToEven</b> (٠٫١٢٥ ← ٠٫١٢)، و<c>RoundingPolicy</c> بتستخدم
/// <b>AwayFromZero</b> (٠٫١٢٥ ← ٠٫١٣). الاتنين «صح» رياضيًا، فاختيار واحد منهم لازم يكون
/// **قرار مكتوب** مش الافتراضي بتاع اللغة. الحالة اللي ضربتنا: معاينة الفاتورة كانت بتقرّب
/// بقاعدة والمخزّن بقاعدة — رقم على الشاشة ورقم تاني في القاعدة.
///
/// البوابة على **مسارات الفلوس بس** (قايمة محددة) مش على الـ٢٧٤ موضع كلهم: تقريب البكسل
/// والحركة والوقت مش فلوس، وبوابة بتصرخ على السليم بتعلّم الناس يتجاهلوها.
/// </summary>
public sealed class MoneyRoundingPathGateTests
{
    /// <summary>
    /// مسارات الفلوس: أي ملف هنا بيحسب مبلغ أو ضريبة أو تكلفة أو ربح بيتخزن أو بيتطبع.
    /// إضافة ملف جديد للقايمة = تغطية أكتر، مش تصليح.
    /// </summary>
    private static readonly string[] MoneyPaths =
    {
        Path.Combine("src", "AllamErp.Domain", "Common", "RoundingPolicy.cs"),
        Path.Combine("src", "AllamErp.Domain", "Calculators", "InvoiceCalculator.cs"),
        Path.Combine("src", "AllamErp.Domain", "Calculators", "SilkOrderCosting.cs"),
        Path.Combine("src", "AllamErp.Domain", "Calculators", "SilkScreenCosting.cs"),
        Path.Combine("src", "AllamErp.Domain", "Calculators", "PartyAging.cs"),
        Path.Combine("src", "AllamErp.Domain", "Calculators", "PayrollTaxCalculator.cs"),
        Path.Combine("src", "AllamErp.Application", "Services", "SettlementService.cs"),
        Path.Combine("src", "AllamErp.Application", "Services", "DtfProductionOrderLinker.cs"),
        Path.Combine("src", "AllamErp.Application", "Services", "SalesService.Extras.cs"),
        Path.Combine("src", "AllamErp.Application", "Services", "DataIntegrityService.FullAudit.cs"),
        Path.Combine("src", "AllamErp.Infrastructure", "Import", "OldSystem", "OldSampleFactory.cs"),
        Path.Combine("src", "AllamErp.Wpf", "ViewModels", "InvoiceEditorViewModel.cs")
    };

    [Fact]
    public void Money_paths_never_round_with_the_language_default()
    {
        var root = SourceRoot();
        var problems = new List<string>();

        foreach (var relative in MoneyPaths)
        {
            var path = Path.Combine(root, relative);
            File.Exists(path).Should().BeTrue(
                "ملف من مسارات الفلوس مش موجود — لو اتنقل، حرّك سطره في القايمة: " + relative);

            var text = File.ReadAllText(path);
            foreach (var (call, start) in MathRoundCalls(text))
            {
                if (call.Contains("MidpointRounding", StringComparison.Ordinal)) continue;
                var line = text[..start].Count(c => c == '\n') + 1;
                problems.Add($"{relative}:{line} {call}");
            }
        }

        problems.Should().BeEmpty(
            "التقريب في مسارات الفلوس بيعدّي على RoundingPolicy (AwayFromZero) — "
            + "أو Math.Round مع MidpointRounding صريح لو القاعدة مختلفة عن قصد:\n"
            + string.Join("\n", problems));
    }

    /// <summary>
    /// كل نداءات <c>Math.Round(...)</c> كاملةً مع أقواسها — القوس الداخلي في
    /// <c>Math.Round((a - b) * 100m, MidpointRounding.AwayFromZero)</c> مش نهاية النداء.
    /// </summary>
    private static IEnumerable<(string Call, int Start)> MathRoundCalls(string text)
    {
        const string marker = "Math.Round(";
        var index = 0;
        while (true)
        {
            var start = text.IndexOf(marker, index, StringComparison.Ordinal);
            if (start < 0) yield break;

            // سطور التعليق مش كود: تعليق بيشرح العطل القديم مش نداء حقيقي.
            var lineStart = text.LastIndexOf('\n', Math.Max(0, start - 1)) + 1;
            var isComment = text[lineStart..start].TrimStart().StartsWith("//", StringComparison.Ordinal);

            var open = start + marker.Length;
            var depth = 1;
            var i = open;
            while (i < text.Length && depth > 0)
            {
                if (text[i] == '(') depth++;
                else if (text[i] == ')') depth--;
                i++;
            }

            index = i;
            if (!isComment) yield return (text[start..i], start);
        }
    }

    private static string SourceRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        for (var level = 0; level < 10 && directory is not null; level++, directory = directory.Parent)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "src", "AllamErp.Domain", "Calculators")))
                return directory.FullName;
        }

        throw new DirectoryNotFoundException("مش لاقي شجرة المصدر من " + AppContext.BaseDirectory);
    }
}
