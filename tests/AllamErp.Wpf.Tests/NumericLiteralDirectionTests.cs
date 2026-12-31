using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// الأرقام اللي جنبها علامة نسبة أو عملة لازم تتقري بنفس ترتيبها. النص «98.6%» جوه بلوك RTL
/// بيطلع «%98.6» لأن علامة النسبة محايدة اتجاهيًا، فبتتاخد لآخر الجملة. الحل اللي بيثبت:
/// FlowDirection="LeftToRight" على العنصر نفسه (نفس مبدأ NumericCellFlow) — مش حروف التحكم،
/// لأن WPF بيتجاهلها.
/// </summary>
public sealed class NumericLiteralDirectionTests
{
    private static readonly Regex OpeningTag = new("<(TextBlock|Run)\\b[^>]*>", RegexOptions.Singleline | RegexOptions.Compiled);

    /// <summary>نص رقمي صافي: أرقام وفواصل ونقطة وبعدهم علامة نسبة — زي «98.6%».</summary>
    private static readonly Regex PurePercentLiteral =
        new("Text=\"\\s*[0-9][0-9.,]*\\s*%\\s*\"", RegexOptions.Compiled);

    private static readonly Regex PureMoneyLiteral =
        new("Text=\"\\s*[0-9][0-9.,]*\\s*(ج\\.م|جنيه)\\s*\"", RegexOptions.Compiled);

    [Fact]
    public void Pure_number_and_percent_labels_are_left_to_right()
    {
        var root = SourceRoot();
        var problems = new List<string>();

        foreach (var file in Directory.GetFiles(Path.Combine(root, "src", "AllamErp.Wpf"), "*.xaml", SearchOption.AllDirectories))
        {
            var relative = Relative(root, file);
            var text = Regex.Replace(File.ReadAllText(file), "<!--.*?-->", string.Empty, RegexOptions.Singleline);
            foreach (Match tag in OpeningTag.Matches(text))
            {
                var value = tag.Value;
                if (!PurePercentLiteral.IsMatch(value) && !PureMoneyLiteral.IsMatch(value)) continue;
                if (value.Contains("FlowDirection=\"LeftToRight\"", StringComparison.Ordinal)) continue;
                var line = text.Take(tag.Index).Count(ch => ch == '\n') + 1;
                problems.Add($"{relative}:{line} {value.Replace('\n', ' ').Trim()}");
            }
        }

        problems.Should().BeEmpty("عنصر نصه رقم + علامة نسبة لازم يبقى FlowDirection=\"LeftToRight\":\n"
            + string.Join("\n", problems));
    }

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
