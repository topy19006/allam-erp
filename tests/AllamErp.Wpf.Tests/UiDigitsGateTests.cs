using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// بوابة الأرقام: كل رقم في الواجهة لاتيني (0-9). الأرقام العربي-هندية (٠-٩) كانت بتتسرّب
/// في نصوص زي شرائح أعمار الديون «٣١-٦٠» و«هامش ٢٠٪»، والمستخدم بيشوف شكلين للأرقام
/// في نفس الشاشة.
///
/// الفحص مقصود يكون **على الملف كله** مش على سمات بعينها: أول نسخة من البوابة كانت بتقرا
/// Text/Content/Header/ToolTip بس، فـ«Hint» و«Title» و«Caption» و«ReportTitle» و
/// «AutomationProperties.Name» فاتوا (١٧ سطر في ١٠ ملفات)، وكمان رقم جوه جملة عربية
/// وسط سمة متعددة السطور. أي رقم عربي-هندي في أي مكان في XAML (بره التعليقات) = فشل.
/// </summary>
public sealed class UiDigitsGateTests
{
    private static readonly Regex XamlText = new("(Text|Content|Header|ToolTip)=\"([^\"]*)\"", RegexOptions.Compiled);
    private static readonly Regex CsLiteral = new("\"([^\"\n]*)\"", RegexOptions.Compiled);

    /// <summary>تعليقات XAML ممكن تشرح بأرقام عربي-هندية — دي مش نص بيظهر للمستخدم.</summary>
    private static string StripXamlComments(string text) =>
        Regex.Replace(text, "<!--.*?-->", string.Empty, RegexOptions.Singleline);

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
            var text = StripXamlComments(File.ReadAllText(file));
            var lines = text.Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                if (!HasArabicIndic(lines[i])) continue;
                problems.Add($"{relative}:{i + 1} {lines[i].Trim()}");
            }
        }

        problems.Should().BeEmpty("نصوص الواجهة بأرقام لاتينية بس:\n" + string.Join("\n", problems));
    }

    [Fact]
    public void Ui_text_uses_the_ascii_percent_sign()
    {
        var root = SourceRoot();
        var problems = new List<string>();

        foreach (var file in Directory.GetFiles(Path.Combine(root, "src", "AllamErp.Wpf"), "*.xaml", SearchOption.AllDirectories))
        {
            var relative = Relative(root, file);
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                if (lines[i].TrimStart().StartsWith("<!--", StringComparison.Ordinal)) continue;
                foreach (Match match in XamlText.Matches(lines[i]))
                {
                    if (!match.Groups[2].Value.Contains('٪')) continue;
                    problems.Add($"{relative}:{i + 1} {match.Groups[2].Value}");
                    break;
                }
            }
        }

        problems.Should().BeEmpty("علامة النسبة في الشاشات % زي اللي بيطلع من ArFormat.Percent:\n" + string.Join("\n", problems));
    }

    [Fact]
    public void No_code_string_uses_arabic_indic_digits()
    {
        // كل كود الواجهة، مش الـViewModels بس: نص في code-behind لنافذة (زي «علامة ١» في
        // تفصيلات التصميمات) كان بيفلت من البوابة ويفضل عربي-هندي على الشاشة.
        var root = SourceRoot();
        var problems = new List<string>();
        var folder = Path.Combine(root, "src", "AllamErp.Wpf");

        foreach (var file in Directory.GetFiles(folder, "*.cs", SearchOption.AllDirectories))
        {
            var relative = Relative(root, file);
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                if (lines[i].TrimStart().StartsWith("//", StringComparison.Ordinal)) continue;
                foreach (Match match in CsLiteral.Matches(lines[i]))
                {
                    var text = match.Groups[1].Value;
                    if (!HasArabicIndic(text)) continue;
                    // أنماط التحقق اللي بتقبل الأرقام العربية في الإدخال (0-9٠-٩) مش نص واجهة.
                    if (text.Contains("0-9", StringComparison.Ordinal)) continue;
                    problems.Add($"{relative}:{i + 1} {text}");
                    break;
                }
            }
        }

        problems.Should().BeEmpty("نصوص الكود بأرقام لاتينية بس:\n" + string.Join("\n", problems));
    }

    // مفيش استثناءات ولا قايمة Pending: البوابة بتمسح الشجرة كلها، وأي رقم عربي-هندي
    // في نص واجهة (XAML أو كود) بيفشل الاختبار على طول. القايمة القديمة كانت ٧٤ ملف.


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
