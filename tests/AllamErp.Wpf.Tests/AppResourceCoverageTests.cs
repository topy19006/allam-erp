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
    /// <summary>عدد الـcatch الفاضي المعروف في كل ملف وقت كتابة الحارس. الرقم بينزل، مايزيدش.</summary>
    private static readonly Dictionary<string, int> Baseline = new(StringComparer.Ordinal)
    {
        ["src/Allam.Separation/Separation/SeparationRecovery.cs"] = 3,
        ["src/AllamErp.Domain/Common/CairoTime.cs"] = 2,
        ["src/AllamErp.Infrastructure/Backup/BackupKeyStore.cs"] = 2,
        ["src/AllamErp.Infrastructure/Backup/BackupService.cs"] = 3,
        ["src/AllamErp.Infrastructure/Backup/RestoreService.cs"] = 7,
        ["src/AllamErp.Infrastructure/Drafts/FileDraftStore.cs"] = 2,
        ["src/AllamErp.Infrastructure/Eta/EtaSigner.cs"] = 1,
        ["src/AllamErp.Infrastructure/Integrations/LocalApiHostedService.cs"] = 2,
        ["src/AllamErp.Infrastructure/Licensing/LicenseCode.cs"] = 1,
        ["src/AllamErp.Infrastructure/Licensing/LicenseKeys.cs"] = 2,
        ["src/AllamErp.Infrastructure/Licensing/LicenseRecordStore.cs"] = 4,
        ["src/AllamErp.Infrastructure/Licensing/LicenseService.cs"] = 4,
        ["src/AllamErp.Infrastructure/Licensing/MachineFingerprint.cs"] = 3,
        ["src/AllamErp.Infrastructure/Persistence/DatabaseIndexService.cs"] = 2,
        ["src/AllamErp.Infrastructure/Persistence/DatabaseUpgradeService.cs"] = 1,
        ["src/AllamErp.Infrastructure/Persistence/SqlitePragmas.cs"] = 1,
        ["src/AllamErp.Infrastructure/Reporting/ArabicFonts.cs"] = 1,
        ["src/AllamErp.Infrastructure/Reporting/ReportExporter.cs"] = 1,
        ["src/AllamErp.Infrastructure/Security/DatabaseEncryption.cs"] = 3,
        ["src/AllamErp.Infrastructure/Security/SingleInstanceLock.cs"] = 1,
        ["src/AllamErp.Infrastructure/Security/SqlCipherBootstrapper.cs"] = 1,
        ["src/AllamErp.Infrastructure/Services/AttachmentMaintenanceService.cs"] = 3,
        ["src/AllamErp.Infrastructure/Services/DataExportService.cs"] = 1,
        ["src/AllamErp.Infrastructure/Services/DataSafetyMonitor.cs"] = 1,
        ["src/AllamErp.Infrastructure/Services/DatabaseHealthService.cs"] = 2,
        ["src/AllamErp.Infrastructure/Services/DocumentSequenceService.cs"] = 1,
        ["src/AllamErp.Infrastructure/Services/StartupHealthService.cs"] = 1,
        ["src/AllamErp.Wpf/App.xaml.cs"] = 4,
        ["src/AllamErp.Wpf/Controls/GridLayout.cs"] = 1,
        ["src/AllamErp.Wpf/Controls/NumericColumns.cs"] = 1,
        ["src/AllamErp.Wpf/Controls/ProdHr/AvatarTile.cs"] = 1,
        ["src/AllamErp.Wpf/Navigation/NavigationService.cs"] = 3,
        ["src/AllamErp.Wpf/Services/Debouncer.cs"] = 2,
        ["src/AllamErp.Wpf/Services/DocumentShareService.cs"] = 1,
        ["src/AllamErp.Wpf/Services/FirstRunSeed.cs"] = 1,
        ["src/AllamErp.Wpf/Services/IdleSessionService.cs"] = 7,
        ["src/AllamErp.Wpf/Services/PrintPreferences.cs"] = 1,
        ["src/AllamErp.Wpf/Services/PrinterGateway.cs"] = 1,
        ["src/AllamErp.Wpf/Services/ScreenExporter.cs"] = 2,
        ["src/AllamErp.Wpf/Services/ScreenLoadGate.cs"] = 1,
        ["src/AllamErp.Wpf/Services/StartupTrace.cs"] = 1,
        ["src/AllamErp.Wpf/Services/TrainingMode.cs"] = 1,
        ["src/AllamErp.Wpf/Services/UiState.cs"] = 1,
        ["src/AllamErp.Wpf/Services/UiTask.cs"] = 2,
        ["src/AllamErp.Wpf/Services/WindowBounds.cs"] = 2,
        ["src/AllamErp.Wpf/Theme/MotionEngine.cs"] = 1,
        ["src/AllamErp.Wpf/Theme/PerformanceGuard.cs"] = 3,
        ["src/AllamErp.Wpf/Theme/ThemeManager.cs"] = 1,
        ["src/AllamErp.Wpf/UiRegistration.cs"] = 1,
        ["src/AllamErp.Wpf/ViewModels/AboutSeparationViewModel.cs"] = 1,
        ["src/AllamErp.Wpf/ViewModels/DashboardViewModel.cs"] = 2,
        ["src/AllamErp.Wpf/ViewModels/DataExchangeViewModel.cs"] = 1,
        ["src/AllamErp.Wpf/ViewModels/InventoryViewModel.cs"] = 1,
        ["src/AllamErp.Wpf/ViewModels/ItemCardViewModel.cs"] = 1,
        ["src/AllamErp.Wpf/ViewModels/PricingViewModel.cs"] = 1,
        ["src/AllamErp.Wpf/ViewModels/ReportPageViewModel.cs"] = 3,
        ["src/AllamErp.Wpf/ViewModels/ReportsViewModel.cs"] = 1,
        ["src/AllamErp.Wpf/ViewModels/SeparationWorkspaceViewModel.cs"] = 5,
        ["src/AllamErp.Wpf/ViewModels/ShellViewModel.cs"] = 4,
        ["src/AllamErp.Wpf/ViewModels/StockCountViewModel.cs"] = 1,
        ["src/AllamErp.Wpf/ViewModels/SupportViewModel.cs"] = 1,
        ["src/AllamErp.Wpf/Views/ChangeSummaryCard.xaml.cs"] = 1,
        ["src/AllamErp.Wpf/Views/SearchPalette.cs"] = 1,
    };

    private static readonly Regex CatchBlock = new(@"catch\s*(\([^)]*\))?\s*(when\s*\([^)]*\))?\s*\{", RegexOptions.Compiled);

    [Fact]
    public void مفيش_catch_فاضي_جديد_في_الشيفرة()
    {
        var root = RepoRoot();
        var added = new List<string>();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories))
        {
            var normalized = file.Replace('\\', '/');
            if (normalized.Contains("/obj/") || normalized.Contains("/bin/") || normalized.Contains("/Migrations/")) continue;

            var count = CountEmptyCatches(File.ReadAllText(file));
            if (count == 0) continue;

            var path = Path.GetRelativePath(root, file).Replace('\\', '/');
            var allowed = Baseline.TryGetValue(path, out var known) ? known : 0;
            if (count > allowed) added.Add($"{path}: {count} (المسموح {allowed})");
        }

        added.Should().BeEmpty("catch فاضي بيدفن العيب — استخدم Swallow.Note(ex, \"السياق\") أو سجّل الاستثناء");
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
