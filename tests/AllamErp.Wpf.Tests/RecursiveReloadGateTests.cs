using System.IO;
using System.Text.RegularExpressions;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// بوابة «تحميل جوه تحميل»: أي شاشة بتحط قيمة افتراضية لخاصية ليها <c>OnXChanged</c> بيشغّل
/// تحميل، **من جوه LoadAsync أو من الكونستراكتور**، بتشغّل تحميل تاني على نفس الـDbContext
/// قبل ما الأول يخلص — والنتيجة «A second operation was started on this context instance»
/// أو تحميل مكرر بيخلي الشاشة تفضل معلّقة على «بيحمّل».
///
/// عشن كده: التعيين يا إما يكون للحقل (selectedAccount = …) مع إشعار يدوي، يا إما يكون
/// جوه حارس (_suppressReload / _loading / _applying / IsLoading) والمعالج يسأل عليه.
/// </summary>
public sealed class RecursiveReloadGateTests
{
    /// <summary>معالج بيبعت تحميل.</summary>
    private static readonly Regex TriggersLoad = new(
        @"UiTask\.Fire|ScreenLoadGate\.EnqueueAsync|_ = ReloadAsync\(|_ = LoadAsync\(",
        RegexOptions.Compiled);

    /// <summary>علامات إن المعالج محروس — أي واحد فيهم بيمنع التحميل وقت التحميل.</summary>
    private static readonly string[] GuardTokens =
    {
        "_loading", "_suppress", "_applying", "IsLoading", "_selectingOrder", "_roleAdmin", "_searchCts"
    };

    /// <summary>
    /// استثناء موثّق واحد: محرر الموظف بيحمّل الموظف من المعالج **عن قصد** (LoadAsync مابيحمّلوش)،
    /// والتعيين آخر سطر في التحميل فمفيش عملية تانية بتشتغل معاه.
    /// </summary>
    private static readonly string[] Documented =
    {
        "EmployeeEditorViewModel.cs:SelectedEmployee"
    };

    [Fact]
    public void A_load_never_starts_another_load_on_the_same_view_model()
    {
        var offenders = new List<string>();

        foreach (var file in ViewModelFiles())
        {
            var source = File.ReadAllText(file);
            var classes = Regex.Matches(source, @"class\s+(\w+)")
                .Select(match => match.Groups[1].Value)
                .ToHashSet(StringComparer.Ordinal);

            var handlers = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (Match match in Regex.Matches(source, @"partial\s+void\s+On(\w+)Changed\s*\([^)]*\)"))
                handlers[match.Groups[1].Value] = MemberBody(source, match.Index + match.Length);

            var bodies = new List<(string Where, string Body)>();
            foreach (Match match in Regex.Matches(source, @"\bTask\s+LoadAsync\s*\([^)]*\)"))
                bodies.Add(("LoadAsync", MemberBody(source, match.Index + match.Length)));

            foreach (Match match in Regex.Matches(source, @"public\s+(\w+)\s*\(([^)]*)\)\s*(:\s*[^{]+)?\{"))
            {
                if (classes.Contains(match.Groups[1].Value))
                    bodies.Add(($"الإنشاء {match.Groups[1].Value}", MemberBody(source, match.Index + match.Length - 1)));
            }

            foreach (var (property, handlerBody) in handlers)
            {
                if (!TriggersLoad.IsMatch(handlerBody)) continue;
                if (GuardTokens.Any(token => handlerBody.Contains(token, StringComparison.Ordinal))) continue;

                var assignment = new Regex(@"(?m)^\s*" + property + @"\s*(\?\?=|=)(?!=)");
                foreach (var (where, body) in bodies)
                {
                    if (body.Length == 0 || !assignment.IsMatch(body)) continue;

                    var key = Path.GetFileName(file) + ":" + property;
                    if (Documented.Contains(key, StringComparer.Ordinal)) continue;
                    offenders.Add($"{key} — تعيين {property} جوه {where} بيشغّل تحميل تاني");
                }
            }
        }

        offenders.Should().BeEmpty(
            "تحميل جوه تحميل على نفس الـDbContext بيوقع الشاشة بـ«A second operation was started on this context instance»؛ "
            + "الحل: تعيين الحقل + إشعار، أو حارس يمنع المعالج من إرسال تحميل");
    }

    /// <summary>
    /// نفس العيلة من زاوية تانية: أي معالج بيعمل تحميل **لازم** يمر على البوابة. اللي كان بيفلت
    /// هو <c>UiTask.Fire(LoadAsync, …)</c> من فلتر/اختيار — بيبدأ تحميل تاني موازي للأول على نفس
    /// الـDbContext، فبيتصادموا، والشاشة تسيب نص بياناتها (أو تختفي لوحة فيها أوامر).
    /// </summary>
    [Fact]
    public void No_view_model_starts_a_load_from_a_handler_outside_the_gate()
    {
        var offenders = new List<string>();
        var outsideGate = new Regex(@"UiTask\.Fire\(\s*(Load|Refresh|Reload)\w*", RegexOptions.Compiled);

        foreach (var file in ViewModelFiles())
        {
            var source = File.ReadAllText(file);
            foreach (Match match in outsideGate.Matches(source))
            {
                var line = source.Take(match.Index).Count(c => c == '\n') + 1;
                offenders.Add($"{Path.GetFileName(file)}:{line}");
            }
        }

        offenders.Should().BeEmpty(
            "تحميل من معالج بره البوابة بيشتغل موازي للتحميل الشغّال على نفس الـDbContext — "
            + "الحل: _ = ScreenLoadGate.EnqueueAsync(this, LoadAsync) بدل UiTask.Fire");
    }

    [Fact]
    public void The_gate_reads_the_real_view_models()
    {
        ViewModelFiles().Should().NotBeEmpty("البوابة لازم تلاقي مجلد الـViewModels وإلا بتبقى بتفحص لا شيء");
    }

    private static IEnumerable<string> ViewModelFiles() =>
        Directory.EnumerateFiles(Path.Combine(SourceRoot(), "src", "AllamErp.Wpf", "ViewModels"),
            "*.cs", SearchOption.AllDirectories);

    /// <summary>نص العضو اللي بيبدأ بعد التوقيع: جسم بين قوسين، أو تعبير بينتهي بفاصلة منقوطة.</summary>
    private static string MemberBody(string source, int index)
    {
        var position = index;
        while (position < source.Length && char.IsWhiteSpace(source[position])) position++;
        if (position >= source.Length) return string.Empty;

        if (source[position] == '>' || (source[position] == '=' && position + 1 < source.Length && source[position + 1] == '>'))
        {
            var semicolon = source.IndexOf(';', position);
            return semicolon < 0 ? string.Empty : source[position..(semicolon + 1)];
        }

        if (source[position] == ':')
        {
            var brace = source.IndexOf('{', position);
            if (brace < 0) return string.Empty;
            position = brace;
        }

        if (source[position] != '{') return string.Empty;

        var depth = 0;
        for (var cursor = position; cursor < source.Length; cursor++)
        {
            if (source[cursor] == '{') depth++;
            else if (source[cursor] == '}')
            {
                depth--;
                if (depth == 0) return source[position..(cursor + 1)];
            }
        }

        return string.Empty;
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
