using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using FluentAssertions;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// بوابة الكيبورد: بتمسك عيبين مش بيبانوا في البناء ولا في التيستات العادية، لأنهم شكل
/// مش منطق — الشاشة بتفتح عادي، بس اللي بيشتغل بالكيبورد بيتوه فيها.
/// <para>
/// ١) <b>ديالوج مفيش فيه Esc</b>: زر «إلغاء» بيبان على الشاشة، والمستخدم بيدوس Esc زي أي
/// برنامج تاني فمفيش حاجة بتحصل. لازم يكون فيه <c>IsCancel="True"</c> على زر إلغاء، أو
/// <c>CloseOnEscape()</c> في الكود اللي وراه.
/// </para>
/// <para>
/// ٢) <b>ستايل ليه قالب مخصص على كنترول بيتاخد عليه التركيز ومفيهوش أي إشارة تركيز</b>:
/// الستايل المفتاحي (x:Key) مابيورثش FocusVisualStyle من الستايل الضمني، فالقالب المخصص
/// بيسيب التركيز بلا علامة. لازم حلقة تركيز (IsKeyboardFocus) أو FocusVisualStyle،
/// وبنقبل كمان IsSelected/IsHighlighted للقوايم والقوايم المنسدلة لأن التبريز نفسه هو العلامة.
/// </para>
/// <para>
/// الحد الأمين: ده فحص ساكن على XAML والكود. مايمسكش ستايل جاي من BasedOn (بيتفلتر) ولا
/// بيقيس شدة وضوح الحلقة على الشاشة — دي محتاجة تشغيل.
/// </para>
/// </summary>
public sealed class KeyboardGateTests
{
    /// <summary>الأنواع اللي المستخدم بيوصلها بالكيبورد وبيتوه لو التركيز مالوش علامة.</summary>
    private static readonly HashSet<string> FocusableTypes = new(StringComparer.Ordinal)
    {
        "Button", "ToggleButton", "RepeatButton", "TextBox", "PasswordBox", "ComboBox", "ComboBoxItem",
        "CheckBox", "RadioButton", "TabItem", "ListBoxItem", "TreeViewItem", "DataGridCell", "DataGridRow",
        "MenuItem", "DatePicker", "Slider", "Thumb"
    };

    /// <summary>
    /// نوافذ مقصود إنها مالهاش إلغاء: شاشة إجبارية أول دخول، والمستخدم لازم يغيّر كلمة المرور
    /// قبل أي حاجة. لو حد ضاف نافذة هنا لازم يكتب السبب.
    /// </summary>
    private static readonly Dictionary<string, string> NoEscapeByDesign = new(StringComparer.Ordinal)
    {
        ["ChangePasswordWindow.xaml"] = "شاشة إجبارية أول دخول — مالهاش إلغاء بقصد",
        ["LoginWindow.xaml"] = "شاشة الدخول — Esc فيها معناه «مفيش دخول»، مش إلغاء حاجة",
        ["LockWindow.xaml"] = "شاشة القفل — Esc فيها بيسيب البرنامج مقفول زي ما هو",
        ["DatabasePasswordWindow.xaml"] = "كلمة مرور قاعدة البيانات قبل الفتح — مفيش دخول من غيرها",
        ["RecoveryCodeWindow.xaml"] = "بتتعرض مرة واحدة بكود الاسترجاع — Esc بيقفلها قبل ما المستخدم يحفظه"
    };

    [Fact]
    public void Every_dialog_can_be_closed_with_the_keyboard()
    {
        var offenders = new List<string>();

        foreach (var file in XamlFiles())
        {
            var xaml = File.ReadAllText(file);
            if (!Regex.IsMatch(xaml, @"<Window\b")) continue;

            var name = Path.GetFileName(file);
            if (NoEscapeByDesign.ContainsKey(name)) continue;

            if (Regex.IsMatch(xaml, "IsCancel\\s*=\\s*\"True\"")) continue;

            var codeBehind = Path.ChangeExtension(file, ".xaml.cs");
            var code = File.Exists(codeBehind) ? File.ReadAllText(codeBehind) : string.Empty;
            if (code.Contains("CloseOnEscape(", StringComparison.Ordinal) ||
                code.Contains("Key.Escape", StringComparison.Ordinal)) continue;

            offenders.Add($"{name} (في {Relative(file)})");
        }

        offenders.Should().BeEmpty(
            "كل ديالوج لازم يتقفل بـEsc: حط IsCancel=\"True\" على زر الإلغاء، أو this.CloseOnEscape() في الباني. " +
            "النوافذ دي مالهاش مخرج بالكيبورد: " + string.Join(" · ", offenders));
    }

    [Fact]
    public void Every_focusable_style_shows_where_the_keyboard_focus_is()
    {
        var offenders = new List<string>();

        foreach (var file in XamlFiles())
        {
            var xaml = File.ReadAllText(file);
            foreach (var style in StyleBlocks(xaml))
            {
                var target = Regex.Match(style, "TargetType=\"(?:\\{x:Type\\s+)?([\\w:.]+)\\}?\"");
                if (!target.Success) continue;

                var type = target.Groups[1].Value.Split(':').Last();
                if (!FocusableTypes.Contains(type)) continue;

                // BasedOn بيورث القالب والحلقة من الستايل الأساسي — بنحاسب الأساسي نفسه.
                if (style.Contains("BasedOn=", StringComparison.Ordinal)) continue;

                // كنترول متشال من الكيبورد بقصد مش محتاج حلقة.
                if (style.Contains("Focusable\" Value=\"False\"", StringComparison.Ordinal) ||
                    style.Contains("IsTabStop\" Value=\"False\"", StringComparison.Ordinal)) continue;

                if (style.Contains("IsKeyboardFocus", StringComparison.Ordinal)) continue;
                if (style.Contains("IsHighlighted", StringComparison.Ordinal)) continue;
                if (style.Contains("IsSelected", StringComparison.Ordinal)) continue;

                var ring = Regex.Match(style, "Property=\"FocusVisualStyle\" Value=\"([^\"]+)\"");
                if (ring.Success && !ring.Groups[1].Value.Contains("x:Null", StringComparison.Ordinal)) continue;

                var key = Regex.Match(style, "x:Key=\"([^\"]+)\"");
                var label = key.Success ? $"{key.Groups[1].Value} ({type})" : $"ستايل ضمني ({type})";
                offenders.Add($"{Path.GetFileName(file)} → {label}");
            }
        }

        offenders.Should().BeEmpty(
            "أي ستايل على كنترول بيتاخد عليه التركيز لازم يعرض علامة تركيز: حلقة IsKeyboardFocused في القالب، " +
            "أو FocusVisualStyle مش {x:Null}. الستايلات دي التركيز فيها مش باين: " + string.Join(" · ", offenders));
    }

    /// <summary>الحقول اللي مسموح لها تحمل <c>TabIndex</c>. الأزرار والحاويات لأ.</summary>
    private static readonly HashSet<string> TabIndexAllowed = new(StringComparer.Ordinal)
    {
        "TextBox", "ComboBox", "DatePicker", "PasswordBox", "CheckBox", "RadioButton"
    };

    [Fact]
    public void Tab_index_is_only_on_inputs_never_on_a_container_or_a_button()
    {
        // ده **lint على شكل الـXAML**، مش اختبار ترتيب: بيمنع الحالتين اللي بنعرف إنهم غلط
        // من غير ما يشغّل WPF. الافتراضي في WPF هو Int32.MaxValue:
        //  • على حاوية (Grid/StackPanel) مابيعملش حاجة — الحاوية مش عنصر بيتاخد عليه تركيز.
        //  • على زرار برقم صغير (٩٩ مثلًا) بيرجّعه **الأول** مش الآخر، لأن ٩٩ أصغر من الافتراضي.
        // الترتيب نفسه (٠،١،٢…) محتاج الشاشة تتبني وتمشي على KeyboardNavigation — ده في issue #925.
        var offenders = new List<string>();

        foreach (var file in XamlFiles())
        {
            var xaml = File.ReadAllText(file);
            foreach (Match tag in Regex.Matches(xaml, "<([A-Za-z][\\w:.]*)\\b[^>]*?\\bTabIndex\\s*="))
            {
                var type = tag.Groups[1].Value.Split(':').Last();
                if (TabIndexAllowed.Contains(type)) continue;

                var line = xaml.Take(tag.Index).Count(c => c == '\n') + 1;
                offenders.Add($"{Path.GetFileName(file)}:{line} على <{type}>");
            }
        }

        offenders.Should().BeEmpty(
            "TabIndex على حاوية مابيعملش حاجة، وعلى زرار بيرجّعه الأول. سيب الأزرار على الافتراضي " +
            "ورقّم الحقول بس: " + string.Join(" · ", offenders));
    }

    /// <summary>كل بلوك &lt;Style&gt; في الملف، مع احتساب الستايلات المتداخلة (زي DataGridCell.Resources).</summary>
    private static IEnumerable<string> StyleBlocks(string xaml)
    {
        var starts = new List<int>();
        foreach (Match match in Regex.Matches(xaml, "<Style\\b")) starts.Add(match.Index);

        foreach (var start in starts)
        {
            var depth = 0;
            var end = xaml.Length;
            foreach (Match token in Regex.Matches(xaml[start..], "</?Style\\b"))
            {
                if (token.Value.StartsWith("</", StringComparison.Ordinal)) depth--;
                else depth++;

                if (depth == 0)
                {
                    end = start + token.Index + token.Length;
                    break;
                }
            }

            yield return xaml[start..Math.Min(end, xaml.Length)];
        }
    }

    private static IEnumerable<string> XamlFiles()
    {
        var root = Path.Combine(FindRepositoryRoot(), "src", "AllamErp.Wpf");
        if (!Directory.Exists(root)) yield break;

        foreach (var file in Directory.EnumerateFiles(root, "*.xaml", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") ||
                file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")) continue;
            yield return file;
        }
    }

    private static string Relative(string file) =>
        Path.GetRelativePath(FindRepositoryRoot(), file).Replace('\\', '/');

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "src", "AllamErp.Application")))
                return directory.FullName;
            directory = directory.Parent;
        }

        throw new InvalidOperationException("مش لاقي جذر الريبو من " + AppContext.BaseDirectory);
    }
}
