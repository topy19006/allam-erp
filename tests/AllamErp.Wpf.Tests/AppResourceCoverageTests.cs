using System.IO;
using System.Text;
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
    public void Snapshot_tool_reads_app_xaml_instead_of_rebuilding_its_resources()
    {
        var source = File.ReadAllText(Path.Combine(
            SourceRoot(), "tools", "AllamErp.UiSnapshot", "Program.cs"));

        source.Should().Contain("AppXamlDocument()",
            "أداة اللقطات لازم تقرا App.xaml نفسه — القايمة اليدوية بتتخلّف عنه وبتوقع الشاشات في الجرد بس");
        source.Should().Contain("RegisterAppXamlResources(",
            "الموارد بتتسجل من App.xaml بالانعكاس، مش من قايمة مكتوبة بإيد");
        source.Should().NotContain("new AllamErp.Wpf.App()",
            "بناء Application تاني جوه أداة القياس علّق الجرد — بنقرا الموارد من غير دورة حياة التطبيق");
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

    /// <summary>
    /// حاجز: كل مفتاح في App.xaml لازم يكون في القايمة الاحتياطية بتاعة أداة اللقطات.
    /// أي كونفرتر جديد يتضاف في App.xaml وميتضافش هنا، الشاشة اللي بتستخدمه بتقع في الجرد
    /// وهي سليمة في التطبيق — وده بيتبلّغ كعيب منتج وهو مش موجود.
    /// </summary>
    [Fact]
    public void Snapshot_tool_fallback_list_covers_every_key_in_app_xaml()
    {
        var expected = AppConverterKeys();
        expected.Should().NotBeEmpty("App.xaml لازم يعرّف الكونفرترات");

        var fallback = AllamErp.UiSnapshot.Program.FallbackKeys();
        var missing = expected.Where(key => !fallback.Contains(key)).ToList();

        missing.Should().BeEmpty(
            "كل مفتاح في App.xaml لازم يكون في القايمة الاحتياطية للأداة، وإلا الشاشة بتقع في الجرد بس");
    }

    /// <summary>
    /// القاري بيقرا الملف المصدر من الديسك وينضّف محارف التحكم قبل الـparse.
    /// محرف تحت 0x20 جوه XML بيمنع التحليل كله، ومش بيبان في محرر نصوص.
    /// </summary>
    [Fact]
    public void Snapshot_tool_reads_app_xaml_that_contains_a_control_character()
    {
        var appXamlPath = Path.Combine(SourceRoot(), "src", "AllamErp.Wpf", "App.xaml");
        var original = File.ReadAllText(appXamlPath);
        var expectedKeys = KeyDefinition.Matches(original).Select(m => m.Groups[1].Value).Distinct().ToList();
        expectedKeys.Should().NotBeEmpty("App.xaml لازم يعرّف مفاتيح");

        var rootEnd = original.IndexOf('>');
        rootEnd.Should().BeGreaterThan(0, "App.xaml لازم يبدأ بوسم");
        var injected = original[..(rootEnd + 1)] + "\f" + original[(rootEnd + 1)..];
        injected.Should().Contain("\f", "التست لازم يحقن محرف تحكم فعلي");

        var temp = Path.Combine(Path.GetTempPath(), "app-xaml-0c-" + Guid.NewGuid().ToString("N") + ".xaml");
        try
        {
            File.WriteAllText(temp, injected, new UTF8Encoding(false));

            var cleaned = AllamErp.UiSnapshot.Program.ReadAppXamlSource(temp);
            cleaned.Should().NotContain("\f", "محارف التحكم لازم تتنضّف قبل الـparse");

            var doc = System.Xml.Linq.XDocument.Parse(cleaned);
            var keys = doc.Descendants()
                .Select(e => (string?)e.Attribute(
                    System.Xml.Linq.XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml")))
                .Where(key => !string.IsNullOrWhiteSpace(key))
                .ToList();

            keys.Should().BeEquivalentTo(expectedKeys, "الملف اللي فيه محرف تحكم لازم يدّي نفس المفاتيح");
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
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
