using System.IO;
using System.Text.RegularExpressions;
using AllamErp.Domain.Common;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// تناقض التقريب على الفلوس: الشاشة كانت بتحسب إجمالي السطر بـ<c>Math.Round(x, 2)</c>
/// (الافتراضي في .NET = ToEven)، والبرنامج بيحسب ويخزّن بـ<c>RoundingPolicy</c>
/// (AwayFromZero، ٤ منازل، والتقريب على النهاية بس).
///
/// على نص قرش (٠٫١٢٥ جنيه) الاتنين بيتفقوا؟ لأ: <c>Math.Round(0.125, 2) = 0.12</c>
/// و<c>RoundingPolicy.Round(0.125, 2) = 0.13</c>. يعني رقم على الشاشة ورقم تاني في القاعدة،
/// وفرق بيتكرر في كل فاتورة فيها كسر نص قرش.
///
/// المدقّق (<c>DataIntegrityService</c>) كان بيعمل نفس الحاجة: بيقارن الإجماليات المخزّنة
/// (ToEven) بضرب السطور (AwayFromZero) — فبيطلع بلاغات كاذبة عند نص القرش، والناس بتتعلم تتجاهله.
/// </summary>
public sealed class InvoiceRoundingParityTests
{
    [Fact]
    public void Bankers_rounding_differs_from_the_policy_on_half_a_piaster()
    {
        // الرقم اللي بيفرّق: ٠٫١٢٥ جنيه = نص قرش.
        Math.Round(0.125m, 2).Should().Be(0.12m,
            "ده اللي كان بيحصل في الشاشة والمدقّق: الافتراضي ToEven بينزل للنص الزوجي");
        RoundingPolicy.Round(0.125m, 2).Should().Be(0.13m,
            "وسياسة البرنامج بتقرّب بعيد عن الصفر — ده اللي بيتخزن");

        RoundingPolicy.Money(0.125m).Should().Be(0.125m,
            "المخزّن ٤ منازل: التقريب على النهاية بس، مش على كل سطر");
        RoundingPolicy.Money(0.125m * 1000m).Should().Be(125m);

        // والفرق مش نظري: ١٠٠٠ سطر بنص قرش = ١٠ جنيه مش موجودة في التقارير.
        Enumerable.Range(0, 1000).Sum(_ => Math.Round(0.125m, 2))
            .Should().Be(120m);
        Enumerable.Range(0, 1000).Sum(_ => RoundingPolicy.Round(0.125m, 2))
            .Should().Be(130m);
    }

    [Fact]
    public void Invoice_preview_and_the_integrity_auditor_round_money_with_the_policy()
    {
        var root = SourceRoot();
        var files = new (string Name, string Path)[]
        {
            ("معاينة الفاتورة", Path.Combine(root, "src", "AllamErp.Wpf", "ViewModels", "InvoiceEditorViewModel.cs")),
            ("مدقّق التكامل", Path.Combine(root, "src", "AllamErp.Application", "Services", "DataIntegrityService.FullAudit.cs"))
        };

        foreach (var (name, path) in files)
        {
            File.Exists(path).Should().BeTrue($"{name}: الملف مش موجود — {path}");
            var text = File.ReadAllText(path);

            // Math.Round مسموح بس لما يحدد MidpointRounding صريح (يعني قرار واعي).
            // سطور التعليق بتتشال: تعليق بيشرح العطل القديم مش كود.
            var code = string.Join("\n", text.Split('\n').Where(line => !line.TrimStart().StartsWith("//")));
            var bare = Regex.Matches(code, @"Math\.Round\([^;]*?\)")
                .Select(m => m.Value)
                .Where(call => !call.Contains("MidpointRounding", StringComparison.Ordinal))
                .ToList();

            bare.Should().BeEmpty(
                $"{name}: التقريب الافتراضي (ToEven) بيفرّق عن اللي بيتخزن — استخدم RoundingPolicy\n"
                + string.Join("\n", bare));
        }
    }

    private static string SourceRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        for (var level = 0; level < 10 && directory is not null; level++, directory = directory.Parent)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "src", "AllamErp.Wpf", "ViewModels")))
                return directory.FullName;
        }

        throw new DirectoryNotFoundException("مش لاقي شجرة المصدر من " + AppContext.BaseDirectory);
    }
}
