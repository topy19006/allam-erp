using System.IO;
using System.Text.RegularExpressions;
using AllamErp.Wpf.Views.Screens;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// موارد XAML: التطبيق بيحمّل App.xaml، لكن نسختين تانيين بيحمّلوا نفس الموارد بإيدهم —
/// مساعد الاختبارات (WpfThemeResources) وأداة اللقطات (tools/AllamErp.UiSnapshot).
/// القايمة اليدوية دي اتنسّى فيها «Percent»، فشاشتين (SilkJobFormView و MarginLadderView)
/// بقوا بيفشلوا بـXamlParseException «Cannot find resource named 'Percent'» في الجرد
/// وفي أي اختبار بيفتحهم، والتطبيق نفسه سليم — يعني عيب مش بيتشاف غير في أدواتنا.
/// الاختبارات دي بتمنع النسختين إنهم يتخلّفوا عن App.xaml تاني.
/// </summary>
public sealed class AppResourceCoverageTests
{
    private static readonly Regex ConverterInAppXaml = new(
        @"<conv:(\w+)\s+x:Key=""(\w+)""", RegexOptions.Compiled);

    private static readonly Regex StaticResourceUse = new(
        @"\{StaticResource\s+([^}]+?)\s*\}", RegexOptions.Compiled);

    private static readonly Regex KeyDefinition = new(
        @"x:Key=""([^""]+)""", RegexOptions.Compiled);

    [Fact]
    public void Test_resource_helper_registers_every_converter_from_app_xaml()
    {
        var expected = AppConverterKeys();
        expected.Should().NotBeEmpty("App.xaml لازم يعرّف الكونفرترات");

        var missing = new List<string>();
        UiTestThread.Run(() =>
        {
            var app = WpfThemeResources.Ensure();
            foreach (var key in expected)
                if (!app.Resources.Contains(key)) missing.Add(key);
        });

        missing.Should().BeEmpty(
            "كل كونفرتر في App.xaml لازم يتسجل في WpfThemeResources وإلا أي اختبار بيفتح شاشة بتستخدمه بيقع");
    }

    [Fact]
    public void Snapshot_tool_registers_every_converter_from_app_xaml()
    {
        var source = File.ReadAllText(Path.Combine(
            SourceRoot(), "tools", "AllamErp.UiSnapshot", "Program.cs"));

        var missing = AppConverterKeys()
            .Where(key => !source.Contains($"app.Resources[\"{key}\"]", StringComparison.Ordinal))
            .ToList();

        missing.Should().BeEmpty(
            "أداة اللقطات بتحمّل الموارد بنفسها؛ كونفرتر ناقص فيها بيخلي الشاشة تفشل في الجرد بس");
    }

    [Fact]
    public void Every_static_resource_used_in_a_view_is_defined_somewhere()
    {
        var root = Path.Combine(SourceRoot(), "src", "AllamErp.Wpf");
        var files = Directory.GetFiles(root, "*.xaml", SearchOption.AllDirectories);
        files.Should().NotBeEmpty("مفيش XAML في " + root);

        var defined = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in files)
            foreach (Match match in KeyDefinition.Matches(File.ReadAllText(file)))
                defined.Add(match.Groups[1].Value);

        var problems = new List<string>();
        foreach (var file in files)
        {
            var text = File.ReadAllText(file);
            foreach (Match match in StaticResourceUse.Matches(text))
            {
                var key = match.Groups[1].Value.Trim();
                // {StaticResource {x:Type DataGridRow}} مش اسم مورد — بنسيبها.
                if (key.StartsWith("{", StringComparison.Ordinal) || key.Contains(":", StringComparison.Ordinal)) continue;
                if (defined.Contains(key)) continue;
                problems.Add($"{Path.GetFileName(file)}: {key}");
            }
        }

        problems.Should().BeEmpty("مورد مش معرّف في أي مكان = الشاشة مش بتفتح خالص");
    }

    [Fact]
    public void The_two_screens_that_were_broken_load_their_xaml()
    {
        using var host = new ScreenHost();
        var failures = new List<string>();

        UiTestThread.Run(() =>
        {
            using var scope = host.CreateScope();
            foreach (var type in new[] { typeof(SilkJobFormView), typeof(MarginLadderView) })
            {
                try
                {
                    var view = scope.ServiceProvider.GetRequiredService(type);
                    view.Should().NotBeNull();
                }
                catch (Exception ex)
                {
                    failures.Add($"{type.Name}: {ex.GetType().Name}: {ex.Message}");
                }
            }
        });

        failures.Should().BeEmpty("الشاشتين دول كانوا بيفشلوا في الفتح في الجرد");
    }

    private static List<string> AppConverterKeys()
    {
        var appXaml = File.ReadAllText(Path.Combine(SourceRoot(), "src", "AllamErp.Wpf", "App.xaml"));
        return ConverterInAppXaml.Matches(appXaml).Select(m => m.Groups[2].Value).Distinct().ToList();
    }

    /// <summary>جذر الريبو من مجلد تشغيل الاختبار (bin/Release/net10.0-windows).</summary>
    private static string SourceRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "AllamErp.sln"))) return directory.FullName;
            directory = directory.Parent;
        }

        throw new InvalidOperationException("مش لاقي جذر الريبو من " + AppContext.BaseDirectory);
    }
}

/// <summary>
/// حارس ضد رجوع النمط اللي دفن «no such table: AppSettings» وقتل مراقبة الخمول في صمت:
/// catch فاضي بيمسك استثناء وما بيعملش بيه حاجة.
/// بيقيس السلوك مش النص — بيشيل التعليقات قبل الفحص، فـ`// catch { }` في تعليق مش هيفشّله.
/// الموجود مسجَّل في الـbaseline (مش بنصلحه كله في يوم)، وأي واحد جديد بيفشّل البناء.
/// </summary>
public sealed class EmptyCatchGuardTests
{
    private static readonly Regex CatchBlock = new(@"catch\s*(\([^)]*\))?\s*(when\s*\([^)]*\))?\s*\{", RegexOptions.Compiled);

    [Fact]
    public void مفيش_catch_فاضي_جديد_في_الشيفرة()
    {
        var root = RepoRoot();
        var baseline = ReadBaseline(root);
        var added = new List<string>();

        foreach (var file in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories))
        {
            var normalized = file.Replace('\\', '/');
            if (normalized.Contains("/obj/") || normalized.Contains("/bin/") || normalized.Contains("/Migrations/")) continue;

            var count = CountEmptyCatches(File.ReadAllText(file));
            if (count == 0) continue;

            var path = Path.GetRelativePath(root, file).Replace('\\', '/');
            var allowed = baseline.TryGetValue(path, out var known) ? known : 0;
            if (count > allowed) added.Add($"{path}: {count} (المسموح {allowed})");
        }

        added.Should().BeEmpty(
            "catch فاضي بيدفن العيب — استخدم Swallow.Note(ex, \"السياق\")، أو زوّد العدد في " +
            "docs/empty-catch-baseline.txt مع سبب مكتوب");
    }

    /// <summary>
    /// الـbaseline في ملف مش رقم في الكود: أي حد بيشيل catch بيقلّل الرقم، وأي حد بيضيف واحد
    /// بقصد بيزوّده في الملف **مع سبب** — من غير تصادم على رقم مشترك في كل PR.
    /// </summary>
    private static Dictionary<string, int> ReadBaseline(string root)
    {
        var path = Path.Combine(root, "docs", "empty-catch-baseline.txt");
        File.Exists(path).Should().BeTrue($"ملف الـbaseline لازم يكون موجود: {path}");

        var baseline = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var line in File.ReadAllLines(path))
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#')) continue;

            var comment = trimmed.IndexOf('#');
            if (comment >= 0) trimmed = trimmed[..comment].Trim();

            var parts = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || !int.TryParse(parts[^1], out var count)) continue;
            baseline[string.Join(' ', parts[..^1])] = count;
        }

        return baseline;
    }

    /// <summary>بيشيل التعليقات الأول: `// catch { }` في تعليق مش كود.</summary>
    private static int CountEmptyCatches(string text)
    {
        var code = Regex.Replace(text, @"/\*.*?\*/", string.Empty, RegexOptions.Singleline);
        code = Regex.Replace(code, @"//[^\n]*", string.Empty);

        var count = 0;
        foreach (Match match in CatchBlock.Matches(code))
        {
            var open = match.Index + match.Length - 1;
            var depth = 0;
            for (var i = open; i < code.Length; i++)
            {
                if (code[i] == '{') depth++;
                else if (code[i] == '}')
                {
                    depth--;
                    if (depth == 0)
                    {
                        if (code.Substring(open + 1, i - open - 1).Trim().Length == 0) count++;
                        break;
                    }
                }
            }
        }

        return count;
    }

    private static string RepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "AllamErp.sln"))) return directory.FullName;
            directory = directory.Parent;
        }

        throw new InvalidOperationException("مش لاقي جذر الريبو من " + AppContext.BaseDirectory);
    }
}
