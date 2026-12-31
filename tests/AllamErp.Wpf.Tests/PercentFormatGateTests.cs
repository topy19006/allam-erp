using System.IO;
using System.Text.RegularExpressions;
using AllamErp.Wpf.Formatting;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// بوابة النسب: أي نسبة مئوية في الواجهة لازم تعدّي على ArFormat.Percent.
/// السبب: النسبة اللي بتتبني بسلسلة مباشرة («{x:0.##}%» أو x.ToString("N1") + "%")
/// بتخرج من غير لف اتجاه، وفي RTL علامة النسبة بتتقفّل قبل الرقم وعلامة السالب بعده،
/// فالنسبة السالبة تظهر «%67.9-» بدل «-67.9%». ده حصل فعلاً في شاشة أرباح الأقسام،
/// وكان مستني يحصل في أي شاشة فيها هامش خسارة أو فرق مبيعات نازل.
/// </summary>
public sealed class PercentFormatGateTests
{
    private static readonly (string Name, Regex Pattern)[] ForbiddenInCode =
    {
        ("سلسلة منسّقة مباشرة", new Regex(@"\{\s*[^{}:]+\s*:\s*[#0.,Nn]+\s*\}\s*%", RegexOptions.Compiled)),
        ("ToString جوه سلسلة متبوعة بـ%", new Regex(@"\.ToString\([^)]*\)\s*\}\s*%", RegexOptions.Compiled)),
        ("ToString + \"%\"", new Regex(@"\.ToString\([^)]*\)\s*\+\s*""%""", RegexOptions.Compiled)),
        ("خاصية متبوعة بـ%", new Regex(@"\{\s*[A-Za-z_][A-Za-z0-9_.]*\s*\}%", RegexOptions.Compiled)),
        ("صيغة P", new Regex(@":\s*[Pp][0-9]?\s*\}", RegexOptions.Compiled)),
    };

    private static readonly Regex PercentInXaml = new(
        @"StringFormat=[^""\n]*\{0[^}]*\}\s*%", RegexOptions.Compiled);

    [Fact]
    public void No_view_model_builds_a_percent_string_by_hand()
    {
        var root = SourceRoot();
        var folder = Path.Combine(root, "src", "AllamErp.Wpf", "ViewModels");
        Directory.Exists(folder).Should().BeTrue("مجلد الـViewModels لازم يكون موجود: " + folder);

        var problems = new List<string>();
        foreach (var file in Directory.GetFiles(folder, "*.cs", SearchOption.AllDirectories))
        {
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                if (line.TrimStart().StartsWith("//", StringComparison.Ordinal)) continue;
                foreach (var (name, pattern) in ForbiddenInCode)
                {
                    if (!pattern.IsMatch(line)) continue;
                    problems.Add($"{Path.GetFileName(file)}:{i + 1} ({name}) {line.Trim()}");
                    break;
                }
            }
        }

        problems.Should().BeEmpty("أي نسبة في الواجهة لازم تعدّي على ArFormat.Percent:\n" + string.Join("\n", problems));
    }

    [Fact]
    public void No_xaml_appends_a_percent_sign_to_a_bound_number()
    {
        var root = SourceRoot();
        var views = Path.Combine(root, "src", "AllamErp.Wpf", "Views");
        Directory.Exists(views).Should().BeTrue("مجلد الـViews لازم يكون موجود: " + views);

        var problems = new List<string>();
        foreach (var file in Directory.GetFiles(views, "*.xaml", SearchOption.AllDirectories))
        {
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                if (!PercentInXaml.IsMatch(lines[i])) continue;
                problems.Add($"{Path.GetFileName(file)}:{i + 1} {lines[i].Trim()}");
            }
        }

        problems.Should().BeEmpty("علامة النسبة بتتحط في ArFormat.Percent (أو محوّل Percent) مش في XAML:\n" + string.Join("\n", problems));
    }

    [Fact]
    public void A_negative_percent_reads_with_the_sign_first()
    {
        var shown = ArFormat.Strip(ArFormat.Percent(-67.9m, "0.##"));

        shown.Should().Be("-67.9%");
        shown.Should().NotContain("%-");
    }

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
