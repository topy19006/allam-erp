using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// بوابة <c>ErrorFieldName</c>: أي ViewModel بيعلن اسم الحقل اللي سبب الخطأ، الاسم ده لازم
/// يكون موجود فعلًا على حقل في الواجهة.
/// <para>
/// ليه: <c>ErrorFocus</c> بيدوّر على الحقل بـ<see cref="System.Windows.Automation.AutomationProperties.Name"/>
/// وبـ<c>x:Name</c> وبالـ<c>Tag</c>. لو الاسم مكتوب غلط (حرف زيادة، أو الحقل اتغيّر اسمه)،
/// السلوك بيرجع للأساس بهدوء — «أول حقل» — والتركيز الدقيق يبقى مكتوب في الكود وغير شغال
/// على الشاشة، ومحدش يعرف. ده نفس نوع العيب اللي البوابة دي موجودة عشانه.
/// </para>
/// الحد الأمين: فحص ساكن (اسم مقابل اسم). مايتأكدش إن الاسم مربوط بالحقل الصح في الحوار الصح —
/// دي محتاجة تشغيل.
/// </summary>
public sealed class ErrorFieldNameGateTests
{
    /// <summary>اسم الحقل بيتكتب في C# كنص على سطر فيه <c>ErrorFieldName</c>.</summary>
    private static readonly Regex Declaration = new(
        "ErrorFieldName[^\"\\n]*\"([^\"]+)\"", RegexOptions.Compiled);

    [Fact]
    public void Every_declared_error_field_name_exists_on_a_field()
    {
        var names = FieldNames();
        names.Should().NotBeEmpty("لازم نلاقي أسماء حقول في XAML — مسار الريبو صح؟");

        var offenders = new List<string>();

        foreach (var file in ViewModelFiles())
        {
            foreach (var line in File.ReadAllLines(file))
            {
                var match = Declaration.Match(line);
                if (!match.Success) continue;

                var field = match.Groups[1].Value;
                if (names.Contains(field)) continue;

                offenders.Add($"{Path.GetFileName(file)} → «{field}»");
            }
        }

        offenders.Should().BeEmpty(
            "ErrorFieldName بيشاور على حقل مش موجود في الواجهة (بالـAutomationProperties.Name أو x:Name أو Tag)، "
            + "فالتركيز هيرجع لأول حقل بهدوء والاسم الدقيق يبقى كلام في الكود: "
            + string.Join(" · ", offenders));
    }

    [Fact]
    public void The_focus_targets_a_named_field_before_falling_back_to_the_first_one()
    {
        var source = File.ReadAllText(Path.Combine(SourceRoot(), "src", "AllamErp.Wpf", "Controls", "ErrorFocus.cs"));

        source.Should().Contain("ErrorFieldName", "التحسين بيقرا ErrorFieldName من الـDataContext");
        source.Should().Contain("AutomationProperties.GetName", "المقارنة بتبقى على اسم الحقل اللي في XAML");

        // الترتيب: الحقل المسمّى الأول، وبعده أول حقل — لو اتعكسوا، الاسم مالهوش قيمة.
        var named = source.IndexOf("inputs.FirstOrDefault(input => Matches(input, field))", StringComparison.Ordinal);
        var first = source.IndexOf("target ??= inputs.FirstOrDefault();", StringComparison.Ordinal);

        named.Should().BeGreaterThanOrEqualTo(0, "لازم يكون فيه اختيار للحقل المسمّى");
        first.Should().BeGreaterThan(named, "الرجوع لأول حقل لازم يكون **بعد** محاولة الحقل المسمّى، مش قبله");
    }


    /// <summary>
    /// كل حقل إدخال في أي نافذة لازم يكون له <c>AutomationProperties.Name</c>.
    /// من غيره: قارئ الشاشة بيقول «تعديل» بلا اسم، و<see cref="AllamErp.Wpf.Controls.ErrorFocus"/>
    /// مايقدرش يرجّع التركيز على الحقل اللي سبب الخطأ، واختبار الواجهة الآلي مايلاقيش الحقل.
    /// </summary>
    [Fact]
    public void Every_input_in_a_dialog_has_an_automation_name()
    {
        var offenders = new List<string>();

        foreach (var file in WindowFiles())
        {
            var name = Path.GetFileName(file);
            if (NoNameByDesign.ContainsKey(name)) continue;

            var xaml = File.ReadAllText(file);
            foreach (Match input in Regex.Matches(xaml,
                "<(?:TextBox|PasswordBox|ComboBox|DatePicker|CheckBox)(?=[\\s/>])[^>]*?/?>", RegexOptions.Singleline))
            {
                if (input.Value.Contains("AutomationProperties.Name", StringComparison.Ordinal)) continue;
                offenders.Add($"{name} (سطر {xaml.Take(input.Index).Count(c => c == '\n') + 1})");
            }
        }

        offenders.Should().BeEmpty(
            "كل حقل إدخال في نافذة لازم AutomationProperties.Name: قارئ الشاشة، والتركيز بعد الخطأ، "
            + "واختبار الواجهة كلهم بيدوّروا عليه. الحقول دي من غير اسم: " + string.Join(" · ", offenders));
    }

    /// <summary>نوافذ مستثناة بسبب مكتوب — مش شغل متبقّي.</summary>
    private static readonly Dictionary<string, string> NoNameByDesign = new(StringComparer.Ordinal)
    {
        ["ShellWindow.xaml"] = "الشل مش حوار: خانة البحث فيه ليها x:Name ومسار لوحة Ctrl+K — تتعالج مع شغل الشل"
    };

    private static IEnumerable<string> WindowFiles() =>
        Directory.EnumerateFiles(Path.Combine(SourceRoot(), "src", "AllamErp.Wpf", "Views"), "*.xaml")
            .Where(file => File.ReadAllText(file).Contains("<Window", StringComparison.Ordinal))
            .OrderBy(file => file, StringComparer.Ordinal);

    private static HashSet<string> FieldNames()
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(Path.Combine(SourceRoot(), "src", "AllamErp.Wpf"), "*.xaml", SearchOption.AllDirectories))
        {
            var xaml = File.ReadAllText(file);
            foreach (Match m in Regex.Matches(xaml, "AutomationProperties\\.Name=\"([^\"]+)\"")) names.Add(m.Groups[1].Value);
            foreach (Match m in Regex.Matches(xaml, "\\bx:Name=\"([^\"]+)\"")) names.Add(m.Groups[1].Value);
            foreach (Match m in Regex.Matches(xaml, "\\bTag=\"([^\"]+)\"")) names.Add(m.Groups[1].Value);
        }

        return names;
    }

    private static IEnumerable<string> ViewModelFiles() =>
        Directory.EnumerateFiles(Path.Combine(SourceRoot(), "src", "AllamErp.Wpf", "ViewModels"), "*.cs")
            .OrderBy(f => f, StringComparer.Ordinal);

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
