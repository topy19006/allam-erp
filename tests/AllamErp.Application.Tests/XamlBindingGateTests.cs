using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using FluentAssertions;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// بوابة ربط الواجهة: كل <c>Binding</c> في أي XAML لازم يكون ليه خاصية أو أمر موجود فعلًا.
/// عيب زي <c>Binding="EstimatedCost"</c> على صف مش فيه الخاصية دي مابيكسرش البناء (XAML بيتحل
/// وقت التشغيل)، فبيطلع **عمود فاضي** على الشاشة ومحدش يعرف ليه غير لما المستخدم يفتحها.
/// الاختبار ده بيمسك الصنف كله قبل ما يوصل.
/// <para>
/// القواعد اللي بيحسبها: خصائص <c>public</c>، و<c>[ObservableProperty]</c> (بتتولد PascalCase)،
/// و<c>[RelayCommand]</c> (بيتولد <c>XxxCommand</c>، ولاحقة <c>Async</c> بتتشال)، ومعاملات
/// الـ<c>record</c> — في **كل** مشاريع <c>src/</c> مش WPF بس، لأن الصفوف بتيجي من Application
/// وDomain كتير.
/// </para>
/// <para>
/// الحد الأمين: ده فحص ساكن (اسم مقابل خاصية)، مش تشغيل WPF. مايمسكش ربط لخاصية موجودة بس
/// الـDataContext وقت التشغيل نوع تاني (صف جوه صف مثلًا). الحالة دي محتاجة تشغيل البرنامج.
/// </para>
/// </summary>
public sealed class XamlBindingGateTests
{
    /// <summary>خصائص WPF/FrameworkElement الأصلية — مش من كودنا فمش بنحاسبها.</summary>
    private static readonly HashSet<string> FrameworkNames = new(StringComparer.Ordinal)
    {
        "DataContext", "RelativeSource", "ElementName", "ActualWidth", "ActualHeight",
        "Background", "Foreground", "BorderBrush", "Converter", "ConverterParameter",
        "StringFormat", "PlacementTarget", "IsDropDownOpen", "Tag", "Text", "Content",
        "IsChecked", "IsEnabled", "Visibility", "Width", "Height", "ItemsSource",
        "SelectedItem", "SelectedValue", "Command", "CommandParameter", "Path", "Source"
    };

    private static readonly Regex BindingPattern =
        new("\\{Binding\\s+(?:Path\\s*=\\s*)?([A-Za-z_][\\w.]*)", RegexOptions.Compiled);

    // بيغطي: public / public override / public static / public async، وأنواع فيها مسافات
    // جوه الـgenerics زي ObservableCollection<KeyValuePair<string, string>>.
    private static readonly Regex PublicProperty = new(
        "public\\s+(?:(?:override|virtual|static|sealed|new|async|readonly|required)\\s+)*" +
        "(?:[\\w<>?,\\[\\]\\.]+\\s+)+(\\w+)\\s*(?:\\{|=>)", RegexOptions.Compiled);

    private static readonly Regex ObservableField =
        new("\\[ObservableProperty[^\\]]*\\][\\s\\S]{0,200}?\\b_?(\\w+)\\s*[;=]", RegexOptions.Compiled);

    private static readonly Regex RelayMethod =
        new("\\[RelayCommand[^\\]]*\\][\\s\\S]{0,200}?(?:Task|void)\\s+(\\w+)\\s*\\(", RegexOptions.Compiled);

    private static readonly Regex RecordParams =
        new("record\\s+\\w+\\s*\\(([^)]*)\\)", RegexOptions.Compiled);

    private const string GateFileName = "XamlBindingGateTests.cs";
    private const string ExceptionsFileName = "xaml-binding-exceptions.txt";

    [Fact]
    public void Every_xaml_binding_points_at_a_property_or_command_that_exists()
    {
        var known = KnownNames();
        known.Should().NotBeEmpty("لازم نلاقي خصائص في الكود — مسار الريبو صح؟");

        var bindings = XamlBindings();
        bindings.Should().NotBeEmpty("لازم نلاقي Bindings في XAML — مسار الريبو صح؟");

        var excepted = Exceptions().Keys.ToHashSet(StringComparer.Ordinal);

        var missing = bindings
            .Where(pair => !known.Contains(pair.Key) && !FrameworkNames.Contains(pair.Key)
                           && !excepted.Contains(pair.Key))
            .Select(pair => $"{pair.Key} (في {pair.Value})")
            .OrderBy(text => text, StringComparer.Ordinal)
            .ToList();

        missing.Should().BeEmpty(
            "كل Binding لازم يكون ليه خاصية أو أمر موجود، وإلا الشاشة بتطلع فاضية من غير ما حد يعرف. " +
            "الربطات دي مش موجودة ومش مستثناة: " + string.Join(" · ", missing));
    }

    [Fact]
    public void Every_exception_has_a_reason_and_points_at_a_real_binding()
    {
        var exceptions = Exceptions();
        var bindings = XamlBindings().Keys.ToHashSet(StringComparer.Ordinal);

        var withoutReason = exceptions.Where(pair => pair.Value.Trim().Length < 8)
            .Select(pair => pair.Key).OrderBy(key => key, StringComparer.Ordinal).ToList();
        withoutReason.Should().BeEmpty("كل استثناء لازم يكون مكتوب له سبب مفهوم: "
            + string.Join(", ", withoutReason));

        var unknown = exceptions.Keys.Where(key => !bindings.Contains(key))
            .OrderBy(key => key, StringComparer.Ordinal).ToList();
        unknown.Should().BeEmpty("استثناء لربط مش موجود في أي XAML = سطر قديم لازم يتشال: "
            + string.Join(", ", unknown));
    }

    /// <summary>كل الأسماء المتاحة للربط: خصائص + أوامر مولّدة + معاملات records، من كل src/.</summary>
    private static HashSet<string> KnownNames()
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        var srcRoot = Path.Combine(FindRepositoryRoot(), "src");
        foreach (var file in Directory.EnumerateFiles(srcRoot, "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") ||
                file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")) continue;

            var text = File.ReadAllText(file);
            foreach (Match match in PublicProperty.Matches(text)) names.Add(match.Groups[1].Value);

            foreach (Match match in ObservableField.Matches(text))
            {
                var field = match.Groups[1].Value;
                names.Add(field);
                names.Add(char.ToUpperInvariant(field[0]) + field[1..]);
            }

            foreach (Match match in RelayMethod.Matches(text))
            {
                var method = match.Groups[1].Value;
                names.Add(method + "Command");
                // مولّد CommunityToolkit بيشيل لاحقة Async: CalculateAsync → CalculateCommand.
                if (method.EndsWith("Async", StringComparison.Ordinal))
                    names.Add(method[..^"Async".Length] + "Command");
            }

            foreach (Match match in RecordParams.Matches(text))
            {
                foreach (var part in match.Groups[1].Value.Split(','))
                {
                    var nameMatch = Regex.Match(part.Trim(), "^(?:[\\w<>?,\\[\\]\\.]+\\s+)?(\\w+)\\s*(?:=|$)");
                    if (nameMatch.Success) names.Add(nameMatch.Groups[1].Value);
                }
            }
        }
        return names;
    }

    /// <summary>كل ربط في كل XAML تحت src/AllamErp.Wpf، واسم الملف اللي فيه.</summary>
    private static Dictionary<string, string> XamlBindings()
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        var viewsRoot = Path.Combine(FindRepositoryRoot(), "src", "AllamErp.Wpf");
        if (!Directory.Exists(viewsRoot)) return result;

        foreach (var file in Directory.EnumerateFiles(viewsRoot, "*.xaml", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") ||
                file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")) continue;

            var name = Path.GetFileName(file);
            foreach (Match match in BindingPattern.Matches(File.ReadAllText(file)))
            {
                var binding = match.Groups[1].Value.Split('.')[0];
                if (!result.ContainsKey(binding)) result[binding] = name;
            }
        }
        return result;
    }

    private static Dictionary<string, string> Exceptions()
    {
        var path = Path.Combine(FindRepositoryRoot(), "tests", "AllamErp.Application.Tests", ExceptionsFileName);
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!File.Exists(path)) return result;

        foreach (var raw in File.ReadLines(path))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal)) continue;
            var parts = line.Split('|', 2);
            var key = parts[0].Trim();
            if (key.Length == 0) continue;
            result[key] = parts.Length > 1 ? parts[1].Trim() : string.Empty;
        }
        return result;
    }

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
