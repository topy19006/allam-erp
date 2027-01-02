using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// بوابة «مفتاح واحد = أمر واحد»: مفيش اختصار كيبورد متكرر في أكتر من <c>KeyBinding</c> متاح
/// في نفس الوقت.
/// <para>
/// ليه: <c>Ctrl+E</c> كان مربوط في الشل بـ«مصروف سريع» (بند ١٣٧ — من أي مكان) ومربوط في
/// ورشة الفصل بـ«تصدير للطباعة». الضغطة الواحدة كانت بتعمل حاجتين مختلفين حسب مكان الفوكس،
/// والمنيو العام بيفضل يقول «مصروف سريع (Ctrl+E)» وهو مش صحيح جوه الشاشة. مفيش مترجم ولا
/// تست كان هيلقط ده — الشاشتين كل واحدة في ملفها وسليمة لوحدها.
/// </para>
/// <para>
/// القاعدة: الشل بيحتضن كل الشاشات، فأي إيماءة في <c>ShellWindow</c> بتتقابل مع نفس الإيماءة
/// في أي شاشة = تعارض. وجوه الملف الواحد كمان ممنوع يتكرر نفس الاختصار.
/// </para>
/// <para>
/// الاستثناءات المكتوبة: شاشة بتمسك مفتاح الشل **لأن مسار الشل مش شغال عليها** (الشل بيدوّر
/// على <c>RefreshCommand</c>/<c>LoadCommand</c> أو <c>PrintCommand</c>/<c>ExportPdfCommand</c>
/// والـViewModel مش عنده أي واحد منهم). في الحالة دي الشاشة هي اللي بتخلي المفتاح يشتغل،
/// مش بتسرقه — والاستثناء لازم يذكر السبب ده بالاسم.
/// </para>
/// </summary>
public sealed class KeyboardGestureGateTests
{
    private static readonly Regex KeyBinding = new(
        "<KeyBinding\\b[^>]*?/>", RegexOptions.Compiled | RegexOptions.Singleline);

    private static readonly Regex KeyAttr = new("\\bKey=\"([^\"]+)\"", RegexOptions.Compiled);
    private static readonly Regex ModifiersAttr = new("\\bModifiers=\"([^\"]+)\"", RegexOptions.Compiled);
    private static readonly Regex CommandAttr = new(
        "\\bCommand=\"\\{Binding ([A-Za-z0-9_]+)", RegexOptions.Compiled);

    /// <summary>
    /// إيماءات مسموح تتكرر بين الشل والشاشة — بسبب مكتوب، مش تسامح.
    /// المفتاح: (المفتاح، الـModifiers المرتّبة، اسم ملف الشاشة).
    /// </summary>
    private static readonly Dictionary<(string Key, string Modifiers, string Screen), string> AllowedOverlaps = new()
    {
        [("F5", "", "SalesView.xaml")] =
            "الشل بيدوّر على RefreshCommand/LoadCommand على SalesViewModel ومالاقيهومش (LoadAsync مش أمر)، "
            + "فلو الشاشة مسابتش F5 المفتاح مايعملش حاجة. الاتنين معناهم «حدّث القائمة».",
        [("N", "Control", "SalesView.xaml")] =
            "الشل بيدوّر على AddCommand/NewCommand على SalesViewModel ومالاقيهومش، "
            + "فـCtrl+N هنا لازم يمسكها أمر الشاشة (فاتورة جديدة) وإلا الضغطة تبقى ميتة.",
        [("P", "Control", "SeparationWorkspaceView.xaml")] =
            "الشل بيدوّر على PrintCommand/ExportPdfCommand وورشة الفصل ماعندهاش ولا واحد منهم، "
            + "فـCtrl+P هنا لازم يمسكها الأمر بتاع الشاشة (طباعة الأفلام) وإلا الضغطة تبقى ميتة.",
    };

    [Fact]
    public void No_key_gesture_is_bound_twice_while_both_are_reachable()
    {
        var bindings = AllBindings();
        bindings.Should().NotBeEmpty("لازم نلاقي KeyBinding في XAML — مسار الريبو صح؟");

        var offenders = new List<string>();

        // (١) نفس الاختصار مرتين جوه نفس الملف.
        foreach (var group in bindings.GroupBy(b => (b.File, b.Key, b.Modifiers)))
        {
            if (group.Count() > 1)
            {
                offenders.Add($"{group.Key.File}: «{Describe(group.Key.Key, group.Key.Modifiers)}» مربوط "
                              + $"{group.Count()} مرات ({string.Join(" · ", group.Select(b => b.Command))})");
            }
        }

        // (٢) اختصار في الشل وبنفسه في شاشة — إلا لو الاستثناء مكتوب بسببه.
        var shell = bindings.Where(b => b.File == "ShellWindow.xaml").ToList();
        foreach (var screenBinding in bindings.Where(b => b.File != "ShellWindow.xaml"))
        {
            var clash = shell.FirstOrDefault(s => s.Key == screenBinding.Key && s.Modifiers == screenBinding.Modifiers);
            if (clash is null) continue;
            if (AllowedOverlaps.ContainsKey((clash.Key, clash.Modifiers, screenBinding.File))) continue;

            offenders.Add($"«{Describe(clash.Key, clash.Modifiers)}» في الشل = {clash.Command}، "
                          + $"وفي {screenBinding.File} = {screenBinding.Command}");
        }

        offenders.Should().BeEmpty(
            "نفس الاختصار لازم يعمل نفس الحاجة في كل شاشة، وإلا المستخدم بيدوس زرار وبيحصل حاجة "
            + "مختلفة حسب مكان الفوكس: " + string.Join(" · ", offenders));
    }

    [Fact]
    public void Every_allowed_overlap_still_exists_and_still_has_its_reason()
    {
        var bindings = AllBindings();
        var stale = AllowedOverlaps
            .Where(pair => !bindings.Any(b =>
                b.File == pair.Key.Screen && b.Key == pair.Key.Key && b.Modifiers == pair.Key.Modifiers))
            .Select(pair => $"{pair.Key.Screen} · {Describe(pair.Key.Key, pair.Key.Modifiers)}")
            .ToList();

        stale.Should().BeEmpty(
            "الاستثناءات دي بتوسّع القاعدة، فلازم تتشال أول ما سببها يختفي — "
            + "استثناء بلا KeyBinding معناه إن حد نساها: " + string.Join(" · ", stale));

        AllowedOverlaps.Values.Should().OnlyContain(reason => reason.Length > 30,
            "كل استثناء لازم يشرح ليه مسموح، مش كلمة «مقصود»");
    }

    private static string Describe(string key, string modifiers) =>
        modifiers.Length == 0 ? key : $"{modifiers.Replace(",", "+")}+{key}";

    private sealed record Binding(string File, string Key, string Modifiers, string Command);

    private static List<Binding> AllBindings()
    {
        var views = Path.Combine(SourceRoot(), "src", "AllamErp.Wpf", "Views");
        var result = new List<Binding>();

        foreach (var file in Directory.EnumerateFiles(views, "*.xaml", SearchOption.AllDirectories)
                     .OrderBy(f => f, StringComparer.Ordinal))
        {
            var xaml = File.ReadAllText(file);
            foreach (Match match in KeyBinding.Matches(xaml))
            {
                var element = match.Value;
                var key = KeyAttr.Match(element);
                if (!key.Success) continue;

                var modifiers = ModifiersAttr.Match(element);
                var normalized = modifiers.Success
                    ? string.Join(",", modifiers.Groups[1].Value
                        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .Select(m => m == "Ctrl" ? "Control" : m)
                        .OrderBy(m => m, StringComparer.Ordinal))
                    : "";

                var command = CommandAttr.Match(element);

                result.Add(new Binding(
                    Path.GetFileName(file),
                    key.Groups[1].Value,
                    normalized,
                    command.Success ? command.Groups[1].Value : "(بلا أمر)"));
            }
        }

        return result;
    }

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
