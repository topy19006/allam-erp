using System.Linq;
using System.IO;
using System.Security.Cryptography;
using AllamErp.Infrastructure.Licensing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using AllamErp.Wpf;
using AllamErp.Wpf.ViewModels;
using AllamErp.Wpf.Views;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using QuestPDF.Fluent;
using Microsoft.Extensions.Hosting;
using System.Diagnostics;
using AllamErp.Wpf.Services;

namespace AllamErp.UiSnapshot;

/// <summary>
/// Renders a real application screen to a PNG for review. It is a separate tool and is never shipped
/// with the desktop app, so the product keeps no auto-login path. It uses a throw-away demo database.
/// </summary>
public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // التكبير (DPI) لازم يتعرف قبل أي نافذة: WPF بيشتغل بالـDIP وSetWindowPos بالبكسل
        // الفيزيائي، وعلى runner بتكبير ١٢٠٪ كان الطلب ١٩٢٠ بينفّذ ١٩٢٠ بكسل = ١٦٠٠ DIP،
        // فاللقطة بتطلع أصغر من اللي مكتوب عليها وكل حكم بصري بيتبني على مقاس غلط.
        TryEnablePerMonitorDpiAwareness();

        // السجل بيتقرأ في CI وفي المراجعة، والعربي لازم يطلع عربي مش علامات استفهام.
        try { Console.OutputEncoding = System.Text.Encoding.UTF8; } catch { }
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Log($"UNHANDLED: {e.ExceptionObject}");
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Log("process exit");

        try
        {
            Log("start");
            // الأداة بتولّد PDF في أكتر من مسار (الورق، كارت السلك، اختبار نسخ الرسمات)،
            // فالترخيص بيتظبط مرة واحدة قبل أي حاجة — زي ما التطبيق بيعمل عند البدء.
            QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
            var code = Run(args);
            Log($"done {code}");
            return code;
        }
        catch (Exception ex)
        {
            Log($"FAILED: {ex}");
            return 1;
        }
    }

    /// <summary>بيكتب ترتيب كروت الرئيسية المحفوظ جنب اللقطة — دليل إن الحفظ اشتغل فعلًا.</summary>
    private static void DumpWidgetLayout(string outFile, string stage)
    {
        try
        {
            var json = AllamErp.Wpf.Shell.WidgetLayouts.Store
                .LoadAsync("dashboard.kpis").GetAwaiter().GetResult().ToJson();
            var folder = Path.GetDirectoryName(Path.GetFullPath(outFile)) ?? ".";
            Directory.CreateDirectory(folder);
            File.AppendAllText(Path.Combine(folder, "layout-diag.txt"),
                $"{Path.GetFileName(outFile)} [{stage}] {json}{Environment.NewLine}");
        }
        catch (Exception error)
        {
            Console.WriteLine($"widget layout diag failed: {error.Message}");
        }
    }

    /// <summary>
    /// القاعدة فيها جدول الإعدادات؟ «الملف موجود» مش دليل على وجود المخطط — الملف الفاضي
    /// أو قاعدة قديمة ناقصة بيدّوا نفس الانطباع، والخدمات الخلفية بتقع عليهم بـno such table.
    /// </summary>
    private static bool HasSettingsTable(AllamErp.Infrastructure.Persistence.AppDbContext db)
    {
        try
        {
            if (!db.Database.IsSqlite()) return true;
            return db.Database
                .SqlQueryRaw<int>("SELECT count(*) AS Value FROM sqlite_master WHERE type='table' AND name='AppSettings'")
                .AsEnumerable()
                .FirstOrDefault() > 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"settings table probe failed: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// أول نص ظاهر جوه الشاشة فيه رقم مرجعي للدعم (REF-yyyyMMdd-HHmmss-XXXX).
    /// ده علامة إن خطأ اتعرض للمستخدم — سواء بانر الشل أو سطر خطأ جوه الشاشة نفسها.
    /// </summary>
    private static string? FindSupportReference(DependencyObject root)
    {
        if (root is System.Windows.Controls.TextBlock text && text.IsVisible
            && !string.IsNullOrEmpty(text.Text) && HasSupportReference(text.Text))
            return text.Text;

        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var found = FindSupportReference(VisualTreeHelper.GetChild(root, i));
            if (found is not null) return found;
        }

        return null;
    }

    /// <summary>REF- + ٨ أرقام + شرطة + ٦ أرقام (شكل الرقم اللي FriendlyErrors بتولّده).</summary>
    private static bool HasSupportReference(string text)
    {
        const string prefix = "REF-";
        for (var at = text.IndexOf(prefix, StringComparison.Ordinal); at >= 0;
             at = text.IndexOf(prefix, at + 1, StringComparison.Ordinal))
        {
            var stamp = at + prefix.Length;
            if (text.Length < stamp + 15) continue;
            var digits = true;
            for (var i = 0; i < 8 && digits; i++) digits = char.IsAsciiDigit(text[stamp + i]);
            if (!digits || text[stamp + 8] != '-') continue;
            for (var i = 0; i < 6 && digits; i++) digits = char.IsAsciiDigit(text[stamp + 9 + i]);
            if (digits) return true;
        }

        return false;
    }

    private static void Log(string message)
    {
        var line = $"{DateTime.Now:HH:mm:ss.fff} {message}{Environment.NewLine}";
        try { File.AppendAllText("snapshot.log", line); } catch { }
        // على stdout مش stderr: PowerShell في الـrunner بيوقف السكربت على أي كتابة على stderr،
        // والسجل هنا معلوماتي مش خطأ.
        Console.Out.Write(line);
        Console.Out.Flush();
    }

    /// <summary>بيلاقي عنصر بالاسم في شجرة الشل (ScreenHost / ScreenGhost).</summary>
    static T? FindByName<T>(DependencyObject root, string name) where T : FrameworkElement
    {
        if (root is T element && element.Name == name) return element;

        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var found = FindByName<T>(VisualTreeHelper.GetChild(root, i), name);
            if (found is not null) return found;
        }

        return null;
    }

    /// <summary>بيلاقي عنصر القسم في شجرة القائمة الجانبية (أول عنصر الـDataContext بتاعه هو البند).</summary>
    /// <summary>
    /// بيلاقي صف القائمة بـAutomationId بتاعه (NavSectionButton_&lt;key&gt;) بدل ما يقارن الـDataContext بالمرجع.
    /// المقارنة بالمرجع بتفشل لو الشل عمل wrapper أو instance تانية، وساعتها الأداة كانت بترجع no-row.
    /// </summary>
    static FrameworkElement? FindByAutomationId(DependencyObject root, string automationId)
    {
        if (root is FrameworkElement element
            && System.Windows.Automation.AutomationProperties.GetAutomationId(element) == automationId)
            return element;

        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var found = FindByAutomationId(VisualTreeHelper.GetChild(root, i), automationId);
            if (found is not null) return found;
        }

        return null;
    }

    static FrameworkElement? FindNavItem(DependencyObject root, object item)
    {
        if (root is FrameworkElement element && ReferenceEquals(element.DataContext, item)) return element;

        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var found = FindNavItem(VisualTreeHelper.GetChild(root, i), item);
            if (found is not null) return found;
        }

        return null;
    }

    private static int Run(string[] args)
    {
        // تقرير الفصل النهائي — مسار خالص من غير واجهة، فبيشتغل على الـrunner من غير شاشة.

        // بيان بكل الشاشات ونسخها — الـworkflow بيلف عليه بدل ما كل شاشة تتكتب بإيدها.
        if (args.Contains("--manifest"))
        {
            var lines = new List<string>();
            foreach (var registration in AllamErp.Wpf.Navigation.NavigationService.Registrations)
            {
                lines.Add($"{registration.Key}|ui-{registration.Key.ToLowerInvariant()}-sqlite.png|");
                foreach (var variant in registration.SnapshotVariants)
                {
                    var extra = variant.Args.Length == 0 ? string.Empty : " " + string.Join(" ", variant.Args);
                    lines.Add($"{registration.Key}|ui-{registration.Key.ToLowerInvariant()}-{variant.Suffix}-sqlite.png|{extra}");
                }
            }

            // بحث Ctrl+K بيتصوّر لوحده على شاشة الداشبورد.
            lines.Add("Dashboard|ui-searchpalette-sqlite.png|--palette");
            lines.Add("Expenses|ui-expenses-quick-sqlite.png|--quick-expense");
            lines.Add("Permissions|ui-permissions-savestate-sqlite.png|--save-state");
            lines.Add("Items|ui-items-skeleton-sqlite.png|--loading");
            lines.Add("StockTransfer|ui-stocktransfer-undo-sqlite.png|--toast-undo");

            Log($"manifest: {lines.Count} entries");
            foreach (var line in lines) Console.WriteLine(line);

            // التطبيق ده WinExe، فبنكتب الملف كمان عشان الـworkflow يقراه من غير ما يعتمد على stdout.
            var manifestPath = ValueOf(args, "--manifest-file") ?? "screens.manifest";
            File.WriteAllLines(manifestPath, lines);
            return 0;
        }

        // الضابط الحقيقي لتوفير الحبر: مفيش بلوك أسود كبير متصل (تعبئة أو خلفية سودة).
        // القياس على الورق النصي بيوصل ٣٠–٧٠مم² (حرف ٢٥pt عريض + تقاطع خطوط)،
        // وأي تعبئة أو خلفية سودة بتوصل مئات أو آلاف المم² — فالحد ٢٥٠مم².
        const double MaxSolidBlockMm2 = 250.0;

        /// <summary>أكبر بلوك أسود متصل على الصفحة بالمليمتر المربع (قياس على شبكة مصغّرة).</summary>
        static double LargestSolidBlockMm2(System.Windows.Media.Imaging.BitmapSource image, byte[] pixels, int stride)
        {
            const int step = 2;
            var w = image.PixelWidth / step;
            var h = image.PixelHeight / step;
            if (w <= 0 || h <= 0) return 0;

            var dark = new bool[w * h];
            for (var y = 0; y < h; y++)
            {
                for (var x = 0; x < w; x++)
                {
                    var i = (y * step * stride) + (x * step * 4);
                    dark[(y * w) + x] = pixels[i] < 96 && pixels[i + 1] < 96 && pixels[i + 2] < 96;
                }
            }

            var seen = new bool[w * h];
            var stack = new Stack<int>();
            var largest = 0;

            for (var start = 0; start < dark.Length; start++)
            {
                if (!dark[start] || seen[start]) continue;

                var size = 0;
                stack.Push(start);
                seen[start] = true;

                while (stack.Count > 0)
                {
                    var index = stack.Pop();
                    size++;
                    var cx = index % w;
                    var cy = index / w;
                    if (cx > 0 && dark[index - 1] && !seen[index - 1]) { seen[index - 1] = true; stack.Push(index - 1); }
                    if (cx < w - 1 && dark[index + 1] && !seen[index + 1]) { seen[index + 1] = true; stack.Push(index + 1); }
                    if (cy > 0 && dark[index - w] && !seen[index - w]) { seen[index - w] = true; stack.Push(index - w); }
                    if (cy < h - 1 && dark[index + w] && !seen[index + w]) { seen[index + w] = true; stack.Push(index + w); }
                }

                if (size > largest) largest = size;
            }

            // كل بكسل في الشبكة المصغّرة = ٤ بكسلات حقيقية، والصفحة A4 (٢١٠مم) للتحويل لمليمتر.
            var pxPerMm = image.PixelWidth / 210.0;
            return largest * 4.0 / (pxPerMm * pxPerMm);
        }

        // مستندات الورق المطبوع: بنطبع كل واحد ونتأكد إنه صفحة A4 واحدة والحبر تحت ٧٪ وأسود بس.
        if (args.Contains("--print-docs"))
        {
            var folder = ValueOf(args, "--print-docs") ?? "print-docs";
            Directory.CreateDirectory(folder);
            QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
            QuestPDF.Settings.UseEnvironmentFonts = true;
            var report = new List<string>();
            var failures = 0;

            foreach (var sample in AllamErp.Infrastructure.Reporting.Paper.PaperSamples.All())
            {
                var name = sample.Name;
                var title = sample.Title;
                var document = sample.Document;
                var expectedPages = sample.Pages;
                var pdfPath = Path.Combine(folder, name + ".pdf");
                try
                {
                    document.GeneratePdf(pdfPath);
                }
                catch (Exception ex)
                {
                    failures++;
                    report.Add($"{name}|{title}|pages=0/{expectedPages}|ink=0|film=0|color=0|FAIL");
                    Console.WriteLine($"FAILED {name}: {ex.GetType().Name}: {ex.Message}");
                    continue;
                }

                var images = new List<string>();
                document.GenerateImages(pageIndex =>
                {
                    var target = Path.Combine(folder, $"{name}-p{pageIndex}.png");
                    images.Add(target);
                    return target;
                });

                // الحبر بيتقاس لكل صفحة لوحدها. صفحات الفيلم مستثناة من سقف حبر المستند
                // (الفيلم هو التصميم نفسه) لكنها بتتقاس وبتتطبع في التقرير عشان تفضل مرئية.
                var pageInk = new List<double>();
                long colored = 0;
                var pageSolid = new List<double>();
                foreach (var image in images)
                {
                    using var stream = File.OpenRead(image);
                    var decoder = System.Windows.Media.Imaging.BitmapDecoder.Create(stream,
                        System.Windows.Media.Imaging.BitmapCreateOptions.PreservePixelFormat,
                        System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
                    var frame = decoder.Frames[0];
                    var converted = new System.Windows.Media.Imaging.FormatConvertedBitmap(
                        frame, System.Windows.Media.PixelFormats.Bgra32, null, 0);
                    var stride = converted.PixelWidth * 4;
                    var pixels = new byte[stride * converted.PixelHeight];
                    converted.CopyPixels(pixels, stride, 0);

                    long nonWhite = 0, total = 0;
                    for (var i = 0; i < pixels.Length; i += 8)
                    {
                        var b = pixels[i];
                        var g = pixels[i + 1];
                        var r = pixels[i + 2];
                        total++;
                        if (r != g || g != b) colored++;
                        if (r < 250 || g < 250 || b < 250) nonWhite++;
                    }

                    pageInk.Add(total == 0 ? 0 : nonWhite * 100.0 / total);

                    // الضابط الحقيقي لتوفير الحبر: مفيش بلوك أسود كبير متصل (تعبئة/خلفية).
                    // بنقيس على شبكة مصغّرة (كل بكسل تاني) عشان يبقى سريع، وبنحوّل لمليمتر مربع.
                    pageSolid.Add(LargestSolidBlockMm2(converted, pixels, stride));
                }

                var pages = images.Count;
                var filmPages = Math.Min(sample.FilmPages, pages);
                var documentPages = pages - filmPages;
                var ink = documentPages > 0 ? pageInk.Take(documentPages).Average() : 0;
                var largestBlockMm2 = pageSolid.Take(documentPages).DefaultIfEmpty(0).Max();
                var filmInk = filmPages > 0 ? pageInk.Skip(documentPages).Average() : 0;
                var ok = pages == expectedPages && ink <= sample.InkCeiling && colored == 0 && largestBlockMm2 <= MaxSolidBlockMm2;
                if (!ok) failures++;
                report.Add($"{name}|{title}|pages={pages}/{expectedPages}|ink={ink:0.00}/{sample.InkCeiling:0.0}|film={filmInk:0.00}|solid={largestBlockMm2:0.0}|color={colored}|{(ok ? "PASS" : "FAIL")}");
            }

            File.WriteAllLines(Path.Combine(folder, "report.txt"), report);
            foreach (var line in report) Console.WriteLine(line);
            Console.WriteLine(failures == 0 ? "ALL PASS" : $"FAILURES: {failures}");
            return failures == 0 ? 0 : 2;
        }

        // رقم الجهاز اللي اللوحة بتحتاجه وقت إصدار المفتاح.
        if (args.Contains("--machine-id"))
        {
            // الـworkflow بيقرا السطر بالشكل ده بالظبط: MACHINE-ID: <بصمة>
            Console.WriteLine($"MACHINE-ID: {AllamErp.Infrastructure.Licensing.MachineFingerprint.Compute()}");
            return 0;
        }

        var screen = ValueOf(args, "--screen") ?? "Dashboard";
        var outFile = ValueOf(args, "--out") ?? $"{screen.ToLowerInvariant()}.png";
        var framesDir = ValueOf(args, "--frames");
        var stripDir = ValueOf(args, "--strip");
        var width = int.TryParse(ValueOf(args, "--width"), out var w) ? w : 1024;
        var height = int.TryParse(ValueOf(args, "--height"), out var h) ? h : 768;

        var connectionString = Environment.GetEnvironmentVariable("ALLAM_ERP_CONNECTION")
            ?? DefaultSnapshotConnection();

        // ===== أدوات فحص الترقية (بند ٦٣ + بند ٩) — مش جزء من التطبيق المشحون =====
        // كلمة سر القاعدة بتتضاف لنص الاتصال زي ما التطبيق بيعمل بالظبط.
        var dbPassword = ValueOf(args, "--db-password");
        if (!string.IsNullOrWhiteSpace(dbPassword))
        {
            AllamErp.Infrastructure.Security.DatabaseEncryption.EnsureSqlCipher();
            // النسخ الاحتياطية بتتشفّر بنفس سر القاعدة (زي App.OnStartup) — من غير ده الاستعادة بتفشل.
            AllamErp.Infrastructure.Backup.BackupCrypto.ExtraSecret = dbPassword;
            connectionString = AllamErp.Infrastructure.Security.DatabaseEncryption
                .WithPassword(connectionString, dbPassword);
        }

        // تقرير بيانات خام من القاعدة نفسها (من غير EF) — بيتشغّل قبل الترقية وبعدها وبعد التشفير.
        if (args.Contains("--db-report"))
        {
            return RawDatabaseReport(connectionString, ValueOf(args, "--db-password"));
        }

        // تحويل القاعدة الموجودة للتشفير — نفس اللي زرار «شفّر القاعدة» بيندبه.
        var encryptPassword = ValueOf(args, "--encrypt-db");
        if (!string.IsNullOrWhiteSpace(encryptPassword))
        {
            var target = SqlitePathOf(connectionString);
            var converted = AllamErp.Infrastructure.Security.DatabaseEncryption
                .ConvertToEncrypted(target, encryptPassword);
            if (converted.IsFailure)
            {
                Console.WriteLine($"encrypt=failed {converted.Error.Code}: {converted.Error.Message}");
                return 3;
            }

            var recovery = AllamErp.Infrastructure.Security.DatabaseEncryption
                .CreateRecoveryCode(target, encryptPassword);
            Console.WriteLine($"encrypt=ok recovery={(recovery.IsSuccess ? recovery.Value : "failed")}");
            return 0;
        }

        // سجل ملف حقيقي: من غير كده Serilog في الوضع الافتراضي بيرمي الاستثناء،
        // والشاشة بتعرض رسالة عربية بس — يعني الباج بيضيع وأحنا مش عارفين سببه.
        var logDir = Path.Combine(Directory.GetCurrentDirectory(), "app-logs");
        Directory.CreateDirectory(logDir);
        var logConfig = new Serilog.LoggerConfiguration().MinimumLevel.Debug();
        // استدعاء صريح للامتداد: Program فيها دالة Log محلية، فاستيراد Serilog بالكامل بيعمل تعارض.
        Serilog.FileLoggerConfigurationExtensions.File(logConfig.WriteTo,
            Path.Combine(logDir, "ui-errors-.log"), rollingInterval: Serilog.RollingInterval.Day, shared: true);
        Serilog.Log.Logger = logConfig.CreateLogger();
        Console.WriteLine($"app log: {logDir}");

        var builder = Host.CreateApplicationBuilder();
        builder.Services.AddAllamErpInfrastructure(connectionString);
        builder.Services.AddAllamErpUi();
        // الفحص ده هو بوابة الـCI: أي Singleton بياخد Scoped بيفشل التشغيل هنا.
        var captives = AllamErp.Wpf.Services.LifetimeGuard.FindCaptiveDependencies(builder.Services);
        if (captives.Count > 0)
        {
            foreach (var captive in captives) Console.WriteLine($"captive dependency: {captive}");
            Console.WriteLine($"di-check=failed count={captives.Count}");
            return 4;
        }
        Console.WriteLine("di-check=ok");

        using var host = builder.Build();

        // الأداة بتبني الـhost بتاعها بدل App.OnStartup، فبنقول للتطبيق يقرا منه
        // (عناصر الواجهة اللي بتقرا App.Services — زي كارت «اللي اتغير من آخر مرة»).
        AllamErp.Wpf.App.UseExternalHost(host.Services);

        // ترتيب كروت الرئيسية: المخزن الافتراضي بيقرا من App.Services (البرنامج الحقيقي)،
        // والأداة بتبني مضيفها بنفسها — فبنوصّلها بمضيف الأداة عشان الحفظ والقراءة يشتغلوا في اللقطات.
        AllamErp.Wpf.Shell.WidgetLayouts.Store =
            new AllamErp.Wpf.Shell.SettingsWidgetLayoutStore(host.Services);
        // ملف تشخيص التخطيط بيتكتب بس في جولات السحب: هناك بس فيه [start] و[after-commit]
        // والفرق بينهم هو الدليل إن حفظ الترتيب اشتغل. في جولة لقطات عادية كان بيطلع ١١٦ سطر
        // متطابقين عن الرئيسية ومش بيقول حاجة عن الشاشة المصوّرة — أرتيفاكت فاضي بيوهم بفحص.
        if (args.Contains("--drag-commit"))
            DumpWidgetLayout(outFile, "start");

        // قاعدة جديدة على SQLite: لازم الجداول تتوجد قبل ما أي hosted service يقرأ منها
        // (من غير كده الأداة بتفشل بـno such table: AppSettings على أول تشغيل).
        try
        {
            var cs = connectionString ?? string.Empty;
            if (cs.Contains("Data Source=", StringComparison.OrdinalIgnoreCase) && !cs.Contains("Server=", StringComparison.OrdinalIgnoreCase))
            {
                var path = cs.Split("Data Source=", StringSplitOptions.None)[1].Split(';')[0].Trim().Trim('"');
                path = Environment.ExpandEnvironmentVariables(path);
                if (!string.IsNullOrWhiteSpace(path))
                {
                    using var scope = host.Services.CreateScope();
                    var db = scope.ServiceProvider.GetRequiredService<AllamErp.Infrastructure.Persistence.AppDbContext>();
                    // «الملف موجود» مش دليل إن المخطط موجود: الملف الفاضي أو قاعدة قديمة ناقصة
                    // بيدّوا نفس الانطباع، والخدمات الخلفية بتقع عليهم بـ«no such table: AppSettings».
                    if (!HasSettingsTable(db))
                    {
                        db.Database.EnsureCreated();
                        Console.WriteLine($"schema created at {path}");
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"schema bootstrap skipped: {ex.Message}");
        }

        // بوابة القاعدة: لازم القاعدة تفتح فعلاً قبل ما الشل يبدأ.
        // السبب: الخدمات الخلفية بتقرا من القاعدة في StartAsync، وعلى رنر نضيف القاعدة لسه مش موجودة،
        // فأول استعلام بيرجع 4060 (Cannot open database) والران بيكمّل بلقطات على قاعدة مش موجودة.
        var dbGate = EnsureDatabaseWithGate(host.Services);
        if (!dbGate.Ok)
        {
            Console.Error.WriteLine($"DB-GATE FAILED: {dbGate.Message}");
            Console.Out.Flush();
            return 3;
        }

        host.Start();

        // ترقية قاعدة موجودة — نفس مسار App.OnStartup بالظبط.
        if (args.Contains("--upgrade-db"))
        {
            using var upgradeScope = host.Services.CreateScope();
            var upgradeDb = upgradeScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var upgrader = new DatabaseUpgradeService(
                upgradeDb, upgradeScope.ServiceProvider.GetRequiredService<IClock>());
            var report = upgrader.UpgradeAsync(ValueOf(args, "--backup-folder")).GetAwaiter().GetResult();
            if (report.IsFailure)
            {
                Console.WriteLine($"upgrade=failed {report.Error.Code}: {report.Error.Message}");
                return 4;
            }

            Console.WriteLine($"upgrade=ok upgraded={report.Value.Upgraded} from={report.Value.FromVersion} " +
                              $"to={report.Value.ToVersion} steps={report.Value.Steps.Count}");
            foreach (var step in report.Value.Steps) Console.WriteLine("  step: " + step);
            return 0;
        }

        // نسخة احتياطية فورية (بتستخدمها نسخة الترقية للتأكد إن النسخ والاستعادة شغالين).
        var backupFolder = ValueOf(args, "--backup-now");
        if (!string.IsNullOrWhiteSpace(backupFolder))
        {
            using var backupScope = host.Services.CreateScope();
            var backups = backupScope.ServiceProvider.GetRequiredService<AllamErp.Infrastructure.Backup.BackupService>();
            var made = backups.BackupAsync(backupFolder, "manual").GetAwaiter().GetResult();
            if (made.IsFailure)
            {
                Console.WriteLine($"backup=failed {made.Error.Code}: {made.Error.Message}");
                return 5;
            }

            Console.WriteLine($"backup=ok path={made.Value} size={new FileInfo(made.Value).Length}");
            return 0;
        }

        // اختبار استعادة على نسخة مؤقتة (بند ٦٤) — بيفك تشفير النسخة ويفتحها ويعد الجداول.
        var restoreTest = ValueOf(args, "--restore-test");
        if (!string.IsNullOrWhiteSpace(restoreTest))
        {
            using var restoreScope = host.Services.CreateScope();
            var health = restoreScope.ServiceProvider
                .GetRequiredService<AllamErp.Infrastructure.Services.DatabaseHealthService>();
            var result = health.TestRestoreAsync(restoreTest).GetAwaiter().GetResult();
            if (result.IsFailure)
            {
                Console.WriteLine($"restore=failed {result.Error.Code}: {result.Error.Message}");
                return 6;
            }

            Console.WriteLine($"restore=ok tables={result.Value.TableCount} rows={result.Value.RowCount} " +
                              $"message={result.Value.Message}");
            return result.Value.Ok ? 0 : 7;
        }

        // فحص تجميع أرصدة الأطراف: «رصيد المورد = مشتريات − مدفوعات» و«رصيد العميل = فواتير − محصل».
        // بيطبع الفروق بس (قراءة، من غير أي تعديل) — عشان نتأكد إن اللي على الشاشة بيتجمع صح.
        if (args.Contains("--party-balances"))
        {
            using var balanceScope = host.Services.CreateScope();
            var reconciliation = balanceScope.ServiceProvider
                .GetRequiredService<AllamErp.Application.Services.AccountingReconciliationService>();
            var rows = reconciliation.PartyBalancesAsync().GetAwaiter().GetResult();
            var mismatched = rows.Where(r => !r.IsMatched).ToList();
            foreach (var row in rows)
            {
                Console.WriteLine($"PARTY {row.Kind} {row.Code} {row.Name}: opening={row.OpeningBalance} documents={row.Documents} computed={row.ComputedBalance} stored={row.BookBalance} diff={row.Difference}{(row.IsMatched ? "" : " MISMATCH")}");
            }
            Console.WriteLine($"party-balances rows={rows.Count} mismatched={mismatched.Count}");
            return mismatched.Count == 0 ? 0 : 8;
        }

        // فحص الداتا المحفوظة بعد إعادة التشغيل: قراءة بس، من غير أي بذر أو تحضير.
        if (args.Contains("--counts"))
        {
            return PrintCountsAsync(host.Services).GetAwaiter().GetResult();
        }

        PrepareAsync(host.Services).GetAwaiter().GetResult();

        // قاعدة فاضية زي أول تشغيل حقيقي: من غير أي داتا تجريبية.
        // البذر بيخبّي بالظبط المشاكل اللي المستخدم بيشوفها أول مرة (شاشة على صفر، جدول فاضي،
        // رسالة فاضية غلط)، فالتشغيل البارد لازم يقدر يشوف الشاشات على قاعدة فاضية.
        if (args.Contains("--no-seed"))
        {
            Log("demo seed skipped (--no-seed)");
        }
        else
        {
            try
            {
                SeedDemoAsync(host.Services).GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                // بيانات العرض لازم تكون سليمة: تخطّي البذر بصمت كان بيخلّي الشاشات تتصور من بيانات
                // ناقصة (فواتير بـPaidAmount من غير سند قبض) وإحنا مش واخدين بالنا.
                Log($"demo seed FAILED: {ex}");
                Environment.ExitCode = 1;
                throw;
            }
        }

        // ورق الفاتورة المطبوعة من نفس بيانات العرض: بنطلّع PDF حقيقي عشان المراجعة تشوف
        // الكلمة المطبوعة نفسها (إجمالي الفاتورة، مفيش «مسودة»، والمتبقي) مش الشاشة بس.
        if (args.Contains("--invoice-pdf"))
        {
            var pdfPath = ValueOf(args, "--invoice-pdf") ?? "invoice.pdf";
            var wantedNumber = ValueOf(args, "--invoice-number");
            using var paperScope = host.Services.CreateScope();
            var paperDb = paperScope.ServiceProvider
                .GetRequiredService<AllamErp.Application.Abstractions.IAppDbContext>();
            var paperSettings = new AllamErp.Infrastructure.Reporting.Paper.PaperSettings(
                paperScope.ServiceProvider.GetRequiredService<SettingsService>());
            var paper = new AllamErp.Infrastructure.Reporting.Paper.PaperDataService(paperDb, paperSettings);

            // الافتراضي: الفاتورة المسددة بالكامل الأكبر — هي اللي بتعمل موقف محرج لو الكلمة غلط.
            // المقارنة في الذاكرة مش في SQL: SQLite بيخزّن decimal كنص، فمقارنة العمودين هناك غلط.
            var demoInvoices = paperDb.Invoices.AsNoTracking().Where(i => !i.IsDeleted).ToList();
            var invoice = wantedNumber is null
                ? demoInvoices.Where(i => i.PaidAmount >= i.Total)
                    .OrderByDescending(i => i.Total).ThenByDescending(i => i.Id).FirstOrDefault()
                  ?? demoInvoices.OrderByDescending(i => i.Id).FirstOrDefault()
                : demoInvoices.FirstOrDefault(i => i.InvoiceNumber == wantedNumber);
            if (invoice is null)
            {
                Log($"invoice-pdf: مفيش فاتورة ({wantedNumber ?? "مسددة"} )");
                return 3;
            }

            var paperModel = paper.InvoiceAsync(invoice.Id).GetAwaiter().GetResult();
            if (paperModel is null)
            {
                Log("invoice-pdf: موديل الورق رجع فاضي");
                return 3;
            }

            var pdfFolder = Path.GetDirectoryName(Path.GetFullPath(pdfPath));
            if (!string.IsNullOrEmpty(pdfFolder)) Directory.CreateDirectory(pdfFolder);
            AllamErp.Infrastructure.Reporting.Paper.PaperDocuments.Invoice(paperModel).GeneratePdf(pdfPath);
            Console.WriteLine(
                $"INVOICE-PDF: {pdfPath} number={paperModel.Number} total={paperModel.Total:0.00} " +
                $"paid={paperModel.Paid:0.00} credited={paperModel.Credited:0.00} " +
                $"remaining={paperModel.Total - paperModel.Paid - paperModel.Credited:0.00} " +
                $"note={paperModel.Note}");
            return 0;
        }

        var licenseCode = ValueOf(args, "--license-code");
        if (!string.IsNullOrWhiteSpace(licenseCode))
        {
            var licenseService = host.Services.GetRequiredService<ILicenseService>();
            var activation = licenseService.ActivateAsync(licenseCode).GetAwaiter().GetResult();
            if (activation.IsFailure)
            {
                Log($"code rejected: {activation.Error.Code} — {activation.Error.Message}");
                return 2;
            }

            Log($"code accepted for machine {licenseService.MachineId}, expires {activation.Value.ExpiresAt:yyyy-MM-dd}");
        }

        // لقطات التسويق لازم تبان على نظام مرخّص. ده مسار تجريبي صريح (--demo-license) بيشتغل
        // في أداة اللقطات بس: بيولّد زوج مفاتيح محلي، بيثق فيه بالوضع التجريبي (ALLAM_LICENSE_DEV=1)،
        // وبيوقّع ترخيص سنة للجهاز الحالي. التطبيق اللي بيتباع ما بيعرفش الحكاية دي خالص.
        if (args.Contains("--demo-license", StringComparer.OrdinalIgnoreCase))
        {
            var demoLicense = host.Services.GetRequiredService<ILicenseService>();
            var pubPath = Path.Combine(AppContext.BaseDirectory, LicenseKeys.PublicFileName);
            var privPath = Path.Combine(AppContext.BaseDirectory, LicenseKeys.PrivateFileName);
            if (!File.Exists(pubPath) || !File.Exists(privPath))
            {
                using var fresh = RSA.Create(2048);
                File.WriteAllText(pubPath, fresh.ExportSubjectPublicKeyInfoPem());
                File.WriteAllText(privPath, fresh.ExportPkcs8PrivateKeyPem());
            }

            Environment.SetEnvironmentVariable("ALLAM_LICENSE_DEV", "1");
            Environment.SetEnvironmentVariable("ALLAM_LICENSE_PUBLIC_KEY", pubPath);

            var issuedAt = DateTime.UtcNow;
            var payload = new LicensePayload
            {
                LicenseKey = "ALLAMDEMO0000001",
                CustomerName = "علام تكستايل",
                MachineId = demoLicense.MachineId.Trim().ToUpperInvariant(),
                IssuedAt = issuedAt,
                ExpiresAt = issuedAt.AddMonths(12),
                Features = "core",
                Edition = "standard",
            };

            using var signer = RSA.Create();
            signer.ImportFromPem(File.ReadAllText(privPath));
            var demoPath = Path.Combine(Path.GetTempPath(), "allam-demo.lic");
            File.WriteAllText(demoPath, LicenseService.SignPayload(payload, signer));
            var demoImport = demoLicense.ImportAsync(demoPath).GetAwaiter().GetResult();
            Log(demoImport.IsFailure
                ? $"demo license failed: {demoImport.Error.Code} — {demoImport.Error.Message}"
                : $"demo license active for machine {payload.MachineId}, expires {payload.ExpiresAt:yyyy-MM-dd}");
        }

        var licenseFile = ValueOf(args, "--license-file");
        if (!string.IsNullOrWhiteSpace(licenseFile))
        {
            var license = host.Services.GetRequiredService<ILicenseService>();
            var import = license.ImportAsync(licenseFile).GetAwaiter().GetResult();
            if (import.IsFailure)
            {
                Log($"license rejected: {import.Error.Code} — {import.Error.Message}");
                return 2;
            }

            var stored = license.GetStoredLicenseAsync().GetAwaiter().GetResult();
            Log($"license imported for machine {license.MachineId}, expires {stored?.ExpiresAt:yyyy-MM-dd}");
        }

        var darkTheme = string.Equals(ValueOf(args, "--theme"), "dark", StringComparison.OrdinalIgnoreCase);

        // --reduce-motion: بيقفل الحركة من المحرك نفسه (نفس مسار «تقليل الحركة» في ويندوز)
        // قبل ما أي نافذة تتعمل، عشان اللقطة تبقى للحالة النهائية الساكنة بالظبط.
        // أداة قياس بس — مش بتلمس ThemeService ولا أي كود تطبيق.
        if (args.Contains("--reduce-motion"))
        {
            AllamErp.Wpf.Theme.ThemeService.AnimationOverride = false;
            AllamErp.Wpf.Theme.ThemeService.ApplyMotion();
            // البوابة لازم تثبت إنها شغالة: السطر ده بيتقرأ في اللوج وبيتأكد إن المحرك فعلاً قافل.
            Console.WriteLine($"REDUCE-MOTION|override=false|animationsEnabled={AllamErp.Wpf.Theme.ThemeService.AnimationsEnabled}");
        }
        // أداة اللقطات كانت بتعيد بناء موارد App.xaml بإيدها (ديكشنري ورا ديكشنري وكونفرتر ورا كونفرتر)،
        // وكل مرة يتضاف مفتاح جديد في App.xaml بينسى هنا — فالشاشة بتقع في الجرد بس وتبان سليمة في التطبيق.
        // بنقرا App.xaml بدل التكرار اليدوي: نفس الموارد، من غير بناء Application تاني جوه أداة قياس
        // (البناء كان بيعلّق الجرد — smoke قعد ٨٧ دقيقة).
        var app = new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };

        foreach (var themeFile in AppXamlThemeDictionaries())
        {
            var source = darkTheme && themeFile.EndsWith("Tokens.xaml", StringComparison.Ordinal)
                ? "Theme/TokensDark.xaml"
                : themeFile;
            app.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri($"pack://application:,,,/AllamErp;component/{source}")
            });
        }

        RegisterAppXamlResources(app);
        Console.WriteLine($"APPXAML|dictionaries={app.Resources.MergedDictionaries.Count}|resources={app.Resources.Count}|dark={darkTheme}");

        // حوار علامات التسجيل نافذة مستقلة.
        if (string.Equals(screen, "RegistrationMarkers", StringComparison.OrdinalIgnoreCase))
        {
            var markers = new AllamErp.Wpf.Views.RegistrationMarkersWindow("marker-1", 0.25, 0.25)
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = 0,
                Top = 0,
            };
            markers.Show();
            markers.Activate();
            Pump(1200);
            var markersShot = ScreenCapture.Capture(markers, 0, out var markersPercent);
            ScreenCapture.Save(markersShot, outFile);
            Log($"rendered RegistrationMarkers {markersShot.PixelWidth}x{markersShot.PixelHeight} ({markersPercent}%)");
            markers.Close();
            app.Shutdown(0);
            return 0;
        }

        // تفضيلات قسم الفصل نافذة مستقلة.
        if (string.Equals(screen, "SeparationPreferences", StringComparison.OrdinalIgnoreCase))
        {
            var prefs = new AllamErp.Wpf.Views.SeparationPreferencesWindow();
            prefs.WindowStartupLocation = WindowStartupLocation.Manual;
            prefs.Left = 0;
            prefs.Top = 0;
            prefs.Show();
            prefs.Activate();
            Pump(1500);
            var prefsShot = ScreenCapture.Capture(prefs, 0, out var prefsPercent);
            if (prefsPercent < 5)
            {
                throw new InvalidOperationException($"blank preferences render: {prefsPercent}%");
            }

            ScreenCapture.Save(prefsShot, outFile);
            Log($"rendered SeparationPreferences {prefsShot.PixelWidth}x{prefsShot.PixelHeight}");
            prefs.Close();
            app.Shutdown(0);
            return 0;
        }

        // صفحة الدخول نافذة مستقلة كمان — بنلقطها عشان مراجعة v6.
        if (string.Equals(screen, "Login", StringComparison.OrdinalIgnoreCase))
        {
            var loginWindow = host.Services.GetRequiredService<LoginWindow>();
            loginWindow.WindowStartupLocation = WindowStartupLocation.Manual;
            loginWindow.Left = 0;
            loginWindow.Top = 0;
            loginWindow.Show();
            loginWindow.Activate();
            Pump(2500);
            var loginShot = ScreenCapture.Capture(loginWindow, 0, out var loginPercent);
            if (loginPercent < 5)
            {
                throw new InvalidOperationException($"blank login render: {loginPercent}%");
            }

            ScreenCapture.Save(loginShot, outFile);
            Log($"rendered Login {loginShot.PixelWidth}x{loginShot.PixelHeight}");
            loginWindow.Close();
            app.Shutdown(0);
            return 0;
        }

        // شاشة القفل: مالهاش حالة عادية — بتظهر لما الاشتراك يخلص، فبناخد اللقطة بترخيص منتهي.
        if (string.Equals(screen, "LicenseLock", StringComparison.OrdinalIgnoreCase))
        {
            var lockWindow = new AllamErp.Wpf.Views.LicenseLockWindow(
                new ExpiredLicenseStub(), host.Services.GetRequiredService<Microsoft.Extensions.DependencyInjection.IServiceScopeFactory>())
            {
                WindowState = WindowState.Normal,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Width = 1440,
                Height = 900,
                Left = 0,
                Top = 0,
            };
            lockWindow.Show();
            lockWindow.Activate();
            Pump(1500);
            var lockShot = ScreenCapture.Capture(lockWindow, 0, out var lockPercent, mirrored: false);
            if (lockPercent < 5)
            {
                throw new InvalidOperationException($"blank license-lock render: {lockPercent}%");
            }

            ScreenCapture.Save(lockShot, outFile);
            Log($"rendered LicenseLock {lockShot.PixelWidth}x{lockShot.PixelHeight}");
            lockWindow.AllowCloseForCapture();
            lockWindow.Close();
            app.Shutdown(0);
            return 0;
        }

        // شاشة التفعيل نافذة مستقلة مش جوه الشل.
        if (string.Equals(screen, "Activation", StringComparison.OrdinalIgnoreCase))
        {
            var activation = host.Services.GetRequiredService<ActivationWindow>();
            // الكود بيفضل ظاهر في اللقطة زي ما المستخدم كتبه.
            if (!string.IsNullOrWhiteSpace(ValueOf(args, "--license-code"))
                && activation.DataContext is ActivationViewModel activationVm)
            {
                activationVm.Code = ValueOf(args, "--license-code")!;
            }
            activation.WindowStartupLocation = WindowStartupLocation.Manual;
            activation.Left = 0;
            activation.Top = 0;
            activation.Show();
            activation.Activate();
            Pump(2000);
            // نافذة التفعيل WindowStyle=None من غير WindowChrome: PrintWindow مابيعكسهاش،
            // فقلبها بيعكس الصورة. الدخول عندها WindowChrome فبتفضل معكوسة زي العادي.
            var activationShot = ScreenCapture.Capture(activation, 0, out var activationPercent, mirrored: false);
            if (activationPercent < 5)
            {
                throw new InvalidOperationException($"blank activation render: {activationPercent}%");
            }

            ScreenCapture.Save(activationShot, outFile);
            Log($"rendered Activation {activationShot.PixelWidth}x{activationShot.PixelHeight}");
            activation.Close();
            app.Shutdown(0);
            return 0;
        }

        Log("resolving shell window");
        // اختبار نسخ واسترجاع الرسمات: الرسمات ملفات على القرص مش جوه القاعدة،
        // فلازم النسخة تشمل الفولدر والاسترجاع يرجّع الملفات والربط بالأمر.
        if (args.Contains("--design-backup-test"))
        {
            // المسار بيتحوّل لمطلق دايمًا: لو جاي نسبي بيتحسب من مجلد العمل الحالي،
            // فمفيش دمج تاني مع مجلد temp ولا مسارات مكررة.
            var givenRoot = ValueOf(args, "--design-backup-test");
            var root = string.IsNullOrWhiteSpace(givenRoot)
                ? Path.Combine(Path.GetTempPath(), "design-backup-test")
                : Path.GetFullPath(givenRoot);
            Console.WriteLine($"design backup root: {root}");
            var zipPath = Path.Combine(root, "assets.zip");
            Directory.CreateDirectory(root);

            // الملفات بتتكتب في فولدر الرسمات الحقيقي اللي البرنامج بيشتغل عليه —
            // النسخة الاحتياطية بتضغط الفولدر ده بالظبط، فلو كتبناها في مكان تاني الاختبار بيبقى بلا معنى.
            var savedRoot = AllamErp.Infrastructure.Backup.WorkspaceAssets.Root;
            var designsRoot = Path.Combine(savedRoot, "designs");
            Directory.CreateDirectory(designsRoot);

            var stamp = Guid.NewGuid().ToString("N")[..8];
            var files = new List<string>();
            for (var i = 1; i <= 2; i++)
            {
                var file = Path.Combine(designsRoot, $"design-test-{stamp}-{i}.png");
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllBytes(file, SamplePng(i));
                files.Add(file);
            }

            var originalHashes = files.Select(AllamErp.Infrastructure.Backup.WorkspaceAssets.Sha256).ToList();

            using var scope = host.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AllamErp.Infrastructure.Persistence.AppDbContext>();

            var designs = new List<AllamErp.Domain.Entities.Design>();
            for (var i = 0; i < files.Count; i++)
            {
                var design = new AllamErp.Domain.Entities.Design
                {
                    Code = $"DS-T{i + 1}",
                    Name = $"رسمة اختبار {i + 1}",
                    Version = 1,
                    FilePath = files[i],
                    OriginalFileName = Path.GetFileName(files[i]),
                    ContentType = "image/png",
                    FileSizeBytes = new FileInfo(files[i]).Length,
                    ColorCount = 3,
                    WidthCm = 24,
                    HeightCm = 32,
                    Placement = "صدر",
                    CreatedAt = DateTime.UtcNow
                };
                designs.Add(design);
            }

            db.Designs.AddRange(designs);
            db.SaveChanges();

            foreach (var design in designs)
            {
                db.DesignUsages.Add(new AllamErp.Domain.Entities.DesignUsage
                {
                    DesignId = design.Id,
                    PrintingJobId = 1460,
                    Version = 1,
                    UsedAt = DateTime.UtcNow
                });
            }
            db.SaveChanges();

            // نضغط مجلدات الملفات، وبعدها نمسح الأصل ونرجّعه من النسخة — كأن الملفات ضاعت.
            AllamErp.Infrastructure.Backup.WorkspaceAssets.ZipTo(zipPath);
            foreach (var file in files)
            {
                if (File.Exists(file)) File.Delete(file);
            }

            var cleanProfile = Path.Combine(root, "profile-b");
            var restored = AllamErp.Infrastructure.Backup.WorkspaceAssets.Restore(zipPath, cleanProfile);

            var problems = new List<string>();
            if (restored < 2) problems.Add($"اترجّع {restored} ملف بس");

            foreach (var design in designs)
            {
                var relative = Path.GetRelativePath(savedRoot, design.FilePath).Replace('\\', '/');
                var restoredPath = Path.Combine(cleanProfile, relative);
                if (!File.Exists(restoredPath)) { problems.Add($"ملف الرسمة {design.Code} مش موجود بعد الاسترجاع"); continue; }

                var hash = AllamErp.Infrastructure.Backup.WorkspaceAssets.Sha256(restoredPath);
                if (!originalHashes.Contains(hash)) problems.Add($"بصمة ملف {design.Code} اتغيرت");
            }

            var usageCount = db.DesignUsages.Count(u => u.PrintingJobId == 1460);
            if (usageCount < 2) problems.Add($"الربط بالأمر ضاع — {usageCount} سجل بس");

            // كارت السلك لازم يطبع الرسمة: بنولّد الكارت بنفس صورة الرسمة ونتأكد إن الـPDF فيه صورة
            var cardPdf = Path.Combine(root, "silk-card.pdf");
            var designBytes = File.ReadAllBytes(Path.Combine(cleanProfile,
                Path.GetRelativePath(savedRoot, designs[0].FilePath).Replace('\\', '/')));
            AllamErp.Infrastructure.Reporting.Paper.PaperCards.DepartmentCard(
                new AllamErp.Infrastructure.Reporting.Paper.DepartmentCardPaperModel(
                    new AllamErp.Infrastructure.Reporting.Paper.PaperCompany("علام تكستايل", null, null, null, null,
                        Array.Empty<string>(), null, Array.Empty<AllamErp.Infrastructure.Reporting.Paper.PaperBankAccount>()),
                    "السلك سكرين", "SS", "0042", new DateOnly(2026, 12, 24),
                    new AllamErp.Infrastructure.Reporting.Paper.PaperStrip(new List<(string, string)> { ("المطلوب", "100") }),
                    new AllamErp.Infrastructure.Reporting.Paper.CardDesignPaper(designBytes, designs[0].Name,
                        designs[0].Code, designs[0].Version, null, "24 × 32", 3, "صدر", false),
                    Array.Empty<AllamErp.Infrastructure.Reporting.Paper.PaperTable>(),
                    new AllamErp.Infrastructure.Reporting.Paper.PaperTable(
                        Array.Empty<AllamErp.Infrastructure.Reporting.Paper.PaperColumn>(),
                        Array.Empty<IReadOnlyList<string>>()),
                    null, Array.Empty<AllamErp.Infrastructure.Reporting.Paper.PaperSignature>(), "اختبار"))
                .GeneratePdf(cardPdf);

            var pdfText = System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(cardPdf));
            if (!pdfText.Contains("/Image"))
                problems.Add("كارت السلك اتطبع من غير صورة الرسمة");

            // ننضّف ملفات الاختبار من فولدر الرسمات الحقيقي.
            foreach (var file in files)
            {
                if (File.Exists(file)) File.Delete(file);
            }

            Console.WriteLine($"design backup test: restored={restored} designs={designs.Count} usages={usageCount} card={new FileInfo(cardPdf).Length} bytes");
            if (problems.Count > 0)
            {
                foreach (var problem in problems) Console.WriteLine($"FAIL: {problem}");
                return 3;
            }

            Console.WriteLine("design backup test: PASS");
            return 0;
        }

        var window = host.Services.GetRequiredService<ShellWindow>();
        Log("shell resolved");
        // PrintWindow renders through the real window path, so RTL, layout and animations are correct.
        // The window is placed off the desktop but keeps its own size.
        window.MinWidth = 0;
        window.MinHeight = 0;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = 0;
        window.Top = 0;
        window.Width = width;
        window.Height = height;

        window.Show();
        window.Activate();
        Pump(400);

        // سطح المكتب بتاع الـrunner أصغر من المقاس المطلوب، وويندوز بيقص النافذة.
        // بنفرض المقاس بـSetWindowPos عشان اللقطة تبقى بالمقاس الحقيقي مش مصغّرة.
        var handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        var dpiScale = VisualTreeHelper.GetDpi(window).DpiScaleX;
        var chromeDip = MeasureChrome(window);
        // المقاس المطلوب هو مقاس **المحتوى** (زي ما المستخدم شايفه)، والنافذة بتحمل شريط عنوان
        // فوقه. من غير التعويض ده كانت اللقطة بتطلع أقل من المطلوب بـChromeHeight (١٠٤٩ بدل ١٠٨٠)
        // والباقي بيتقص من تحت. بنزوّد ارتفاع النافذة بقدر الشريط عشان المحتوى يبقى بالمقاس بالظبط.
        // SetWindowPos بياخد بيكسل فيزيائي، والمقاسات اللي فوق بالـDIP — بنحوّل صريح.
        var physicalWidth = (int)Math.Round(width * dpiScale);
        var physicalHeight = (int)Math.Round((height + chromeDip) * dpiScale);
        SetWindowPos(handle, IntPtr.Zero, 0, 0, physicalWidth, physicalHeight, 0x0004 | 0x0010);
        Pump(500);
        Log($"DPI|scale={dpiScale:0.###}|requested={width}x{height}|chrome={chromeDip}|"
            + $"actual_client={(int)Math.Round(window.ActualWidth)}x{(int)Math.Round(window.ActualHeight)}");
        Log($"window forced to {width}x{height + ChromeHeight} (client {width}x{height}), "
            + $"actual {window.ActualWidth}x{window.ActualHeight}");

        // سطح المكتب على الـrunner أصغر من المقاسات الكبيرة، فبنرندر الشل نفسه بالحجم المطلوب
        // بدل ما نصغّره — الليّوت بيتحسب بالمقاس الحقيقي زي ما المستخدم شايفه.
        var shellRoot = window.Content as FrameworkElement;
        // سطح المكتب على الـrunner ١٠٢٤×٧٦٨ وSet-DisplayResolution مش بتطبق، فالنافذة
        // عمرها ما بتكبر لـ١٩٢٠ واللقطات بتطلع ١٠٤٤×٧٥٧ والشاشات بتبان مضغوطة ومكسورة.
        // --exact-render بيرسم الشل offscreen بمقاسه المطلوب من غير ما يعتمد على الشاشة.
        var exactRender = args.Contains("--exact-render");

        // لو النافذة عمرها ما وصلت المقاس المطلوب (سطح مكتب الـrunner بيقصّها عند ١١٠٠px)،
        // بنرسم offscreen بالمقاس الصح بدل ما نطلع لقطة ناقصة. اللقطات العادية كانت
        // بتطلع ١٩٢٠×١٠٦٩ والمطلوب ١٩٢٠×١٠٨٠ فالفوتر المثبّت كان بيتقص ١١px.
        if (!exactRender && shellRoot is not null
            && (Math.Abs(window.ActualWidth - width) > 1
                || window.ActualHeight + 1 < height + ChromeHeight))
        {
            exactRender = true;
            RenderScale = 1.0;
            Log($"window stuck at {window.ActualWidth}x{window.ActualHeight} "
                + $"(requested client {width}x{height}) — falling back to the offscreen exact render");
        }

        if (exactRender) Log($"rendering the shell offscreen at the exact requested size {width}x{height}");

        var shell = (ShellViewModel)window.DataContext;

        // بنستنى التحميل الأول للشل يخلص، وإلا الشاشة الجديدة بتفتح تحميل تاني على نفس الـDbContext.
        var waited = 0;
        while (!shell.Initialized.IsCompleted && waited < 30000)
        {
            Pump(100);
            waited += 100;
        }

        Log($"shell initialized after {waited} ms (completed={shell.Initialized.IsCompleted})");

        // حالة القائمة الجانبية تتبع المقاس المطلوب، مش مقاس سطح المكتب المصغّر.
        shell.IsCompact = width < 1180;
        // --sidebar collapsed: لقطة القائمة المطوية (٧٦px) زي ما المستخدم بيطويها بنفسه
        if (string.Equals(ValueOf(args, "--sidebar"), "collapsed", StringComparison.OrdinalIgnoreCase))
            shell.SidebarCollapsed = true;

        // فحص الـDataContext: لازم الليسنر يتسلّح قبل فتح الشاشة، لأن أخطاء الـbinding
        // بتتكتب وقت التحميل الأول ومابترجعش تاني.
        var dataContextCheck = args.Contains("--datacontext-check");
        var bindingErrors = new List<string>();
        if (dataContextCheck)
        {
            PresentationTraceSources.Refresh();
            PresentationTraceSources.DataBindingSource.Listeners.Add(new BindingErrorListener(bindingErrors));
            PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;
        }

        // ===== شرايط فريمات دخول «ملموس» (--tangible-frames) =====
        // بتصوّر أول ثانية من دخول الشاشة فريم ورا فريم (شفافية/إزاحة/عدّاد). الكود في TangibleFrames.cs.
        // إضافي بحت: مابيشتغلش إلا بالفلاج ده، ومابيغيّرش أي مسار تاني في الأداة.
        if (args.Contains("--tangible-frames"))
        {
            return TangibleFrames.Run(window, shell, args);
        }

        // ===== قياس الدخول المتكرر (--perf-entries N) =====
        // نفس الشاشة N مرات في نفس التشغيل، وبين كل دخول واللي بعده شاشة تانية — زي المستخدم
        // اللي بيتنقّل ويرجع. لكل دخول بنسجّل: الزمن لحد ما الشاشة تبقى جاهزة، وهل فضلت
        // مشغولة لحد السقف، وحالة بوابة التحميل — عشان يتفرّق «بطء» عن «تعليق».
        if (int.TryParse(ValueOf(args, "--perf-entries"), out var perfEntries) && perfEntries > 0)
        {
            var perfCapMs = int.TryParse(ValueOf(args, "--perf-cap-ms"), out var perfCap) ? perfCap : 45000;
            // --perf-settle: يقيس لحد ما الصفوف توصل الشاشة وتستقر، مش لحد ما IsLoading يرجع false.
            var perfSettle = args.Contains("--perf-settle");

            // نفس سياق الواجهة اللي التطبيق بيشتغل جواه (زي مسار التقارير تحت): من غيره الـawait
            // جوه الـViewModel بيرجع على ثريد من الـpool، فتعديل Rows والقيم بيحصل برّه ثريد
            // الواجهة والتحميل بيقف في نصّه — والأداة كانت بتقيس العطل اللي هي سببته.
            var perfPreviousContext = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(
                new System.Windows.Threading.DispatcherSynchronizationContext(System.Windows.Threading.Dispatcher.CurrentDispatcher));
            var perfMonitor = host.Services.GetService(typeof(AllamErp.Application.Abstractions.IPerformanceMonitor))
                as AllamErp.Application.Abstractions.IPerformanceMonitor;
            try
            {
                Console.WriteLine($"PERF-BEGIN|{screen}|entries={perfEntries}|cap={perfCapMs}");
            for (var entry = 1; entry <= perfEntries; entry++)
            {
                var perfWatch = System.Diagnostics.Stopwatch.StartNew();
                shell.ShowScreen(screen);
                // الشاشة بتدخل التحميل بعد ما تتوصل بالشجرة، فأول لحظة ممكن تكون مشغولة=false.
                // بنستنى أول لحظة تشتغل فيها (بسقف قصير) وبعدين نقيس لحد ما تخلص.
                // الشاشة اللي مابتعلنش «مشغولة» (IsLoading/ShowSkeleton/ShowRefreshing كلهم false
                // من أول لحظة) عمرها ما هتعلنها. الانتظار ٣ ثواني كان بيحرقهم كلهم على أي شاشة
                // سريعة، والرقم اللي بيطلع (٣٠٠٠+ مللي) أرضية أداة مش قياس — ١١ من ١٢ شاشة
                // طلعوا كده. بنستنى ٣٠٠ مللي بس (الستارة البصرية بتتأخر ١٨٠)، وبعدها نسجّل
                // busy=unknown ونمشي: ready ساعتها مش زمن تحميل، والقياس الحقيقي هو PERF-SETTLE.
                const int perfBusyHuntMs = 300;
                var perfSawBusy = false;
                while (perfWatch.ElapsedMilliseconds < perfBusyHuntMs)
                {
                    if (IsScreenBusy(shell)) { perfSawBusy = true; break; }
                    Pump(25);
                }
                while (perfSawBusy && perfWatch.ElapsedMilliseconds < perfCapMs && IsScreenBusy(shell)) Pump(100);
                var perfBusy = !perfSawBusy ? "unknown" : IsScreenBusy(shell) ? "yes" : "no";
                var perfLine = $"PERF|{screen}|entry={entry}|ready={perfWatch.ElapsedMilliseconds}ms"
                    + $"|busy={perfBusy}|sawBusy={(perfSawBusy ? "yes" : "no")}"
                    + $"|gate={AllamErp.Wpf.Services.ScreenLoadGate.Snapshot()}|{DescribeScreen(shell)}";
                Console.WriteLine(perfLine);
                Log(perfLine);

                // ===== القياس اللي بيمنع «الشاشة سريعة» الكذّابة (--perf-settle) =====
                // ready بتقف لما IsLoading يرجع false، وده مش معناه إن الصفوف وصلت الشاشة.
                // هنا بنكمل لحد ما الشاشة تبقى مش مشغولة **و** فيها صفوف **و** عدد الصفوف
                // يفضل ثابت ٣٠٠ مللي — يعني اللي المستخدم هيشوفه موجود فعلًا.
                if (perfSettle)
                {
                    var stableFor = 0;
                    var lastRows = -1;
                    var rowsNow = 0;
                    while (perfWatch.ElapsedMilliseconds < perfCapMs)
                    {
                        rowsNow = CountBoundRows(shell);
                        if (!IsScreenBusy(shell) && rowsNow == lastRows) stableFor += 50;
                        else stableFor = 0;
                        lastRows = rowsNow;
                        // شاشة فيها صفوف: بنقف أول ما العدد يثبت. شاشة فاضية فعلًا: بنستنى
                        // ٣ ثواني قبل ما نقول «فاضية» — عشان ما نغلطش ونقول «خلصت» وهي لسه بتبدأ.
                        if (stableFor >= 300 && (rowsNow > 0 || perfWatch.ElapsedMilliseconds > 3000)) break;
                        Pump(50);
                    }
                    var settleLine = $"PERF-SETTLE|{screen}|entry={entry}|settled={perfWatch.ElapsedMilliseconds}ms"
                        + $"|rows={rowsNow}|busy={(IsScreenBusy(shell) ? "yes" : "no")}";
                    Console.WriteLine(settleLine);
                    Log(settleLine);
                }

                // التنقّل بين الدخولين لازم: ShowScreen بيرجع فورًا على نفس المفتاح،
                // فمن غير شاشة تانية الدخول التاني بيبقى الأول.
                shell.ShowScreen("Dashboard");
                WaitUntilScreenReady(shell, 30000);
                Pump(600);
            }

            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(perfPreviousContext);
            }

            if (perfMonitor is not null)
            {
                var perfSnapshot = perfMonitor.Snapshot(40);
                foreach (var slow in perfSnapshot.SlowestScreens)
                    Console.WriteLine($"PERF-SCREEN|{slow.Screen}|{slow.Milliseconds}ms|queries={slow.Queries}");
                Console.WriteLine($"PERF-TOTAL|loads={perfSnapshot.ScreenLoads}|queries={perfSnapshot.Queries}");
            }

            return 0;
        }

        shell.ShowScreen(screen);
        Pump(3500);
        // نفس سبب الانتظار في --motion-ab: ٣٫٥ ثانية مش مضمونة على الـrunner، واللقطة
        // اللي بتاخد شاشة وسط التحميل بتبقى دليل غلط.
        WaitUntilScreenReady(shell, 20000);

        // --wait-notifications: إشعارات الجلسة بتتحمّل async بعد فتح الشل، فاللقطة الثابتة
        // بعد ٣٫٥ ثانية ممكن تسبقها وتطلع من غير كروت. بنستنى ظهورها (أو مهلة) عشان
        // اللقطة تبقى دليل إن الإشعارات بتيجي من البيانات، مش من سيدر.
        if (args.Contains("--wait-notifications"))
        {
            var notifications = FindByName<AllamErp.Wpf.Controls.NotificationCenter>(window, "Notifications");
            var notificationWait = 0;
            while (notifications is not null && notifications.Count == 0 && notificationWait < 12000)
            {
                Pump(200);
                notificationWait += 200;
            }

            Log($"notifications visible: {notifications?.Count ?? -1} after {notificationWait} ms");
            Console.WriteLine($"NOTIFICATIONS count={notifications?.Count ?? -1} waited={notificationWait}");
        }

        // --motion-ab <مجلد>: نفس الشاشة مرتين في **نفس التشغيل** — مرة بحركة ومرة والحركة مقفولة.
        // المقارنة بين تشغيلين مختلفين مالهاش قيمة: كل تشغيل بيبني قاعدة جديدة، والأرقام المرجعية
        // والتواريخ بتتولّد وقت التصوير، فالفرق بيبان حتى لو الكود ما اتغيّرش.
        // هنا القاعدة والبيانات واحدة، فأي فرق بين اللقطتين هو أثر الحركة بس.
        if (ValueOf(args, "--motion-ab") is { Length: > 0 } motionAbFolder)
        {
            Directory.CreateDirectory(motionAbFolder);

            // لقطة نسبة للنافذة نفسها، مش منطقة من الشاشة: إعادة فتح الشاشة بتعيد تمركز
            // النافذة، فمنطقة ثابتة على الشاشة بتصوّر النافذة في مكان مختلف والمقارنة تبقى
            // بتقيس موضع النافذة بدل أثر الحركة.
            // مدة ثابتة مش كفاية: تحميل بيانات الديمو بياخد وقت متغيّر على الـrunner،
            // فالثانية اللي بنصوّر فيها بتقع في لحظة مختلفة من التحميل في كل تمريرة.
            // ده خلّى المقارنة تقيس **البيانات** مش الحركة (PeriodClose طلع ٢٤ فترة
            // مقابل «مفيش فترات»، وVatReturn العكس). بنستنى لحد ما الشاشة تستقر فعلاً:
            // بنصوّر، نستنى، نصوّر تاني، ونكمّل لحد ما لقطتين يتطابقوا.
            var motionOn = CaptureWhenStable(shell, window, "on");
            var readyOn = _lastReadyNote;
            ScreenCapture.Save(motionOn, Path.Combine(motionAbFolder, $"{screen}-motion-on.png"));

            AllamErp.Wpf.Theme.ThemeService.AnimationOverride = false;
            AllamErp.Wpf.Theme.ThemeService.ApplyMotion();
            shell.ShowScreen("Dashboard");
            Pump(900);
            shell.ShowScreen(screen);

            var motionOff = CaptureWhenStable(shell, window, "off");
            var readyOff = _lastReadyNote;
            ScreenCapture.Save(motionOff, Path.Combine(motionAbFolder, $"{screen}-motion-off.png"));

            // حالة الشاشة وقت كل لقطة — بتتحفظ مع الصور عشان أي حد يقرا اللقطات يعرف
            // إذا كانت الشاشة كانت لسه بتحمّل، من غير ما يحتاج لوج التشغيل.
            try
            {
                File.WriteAllText(
                    Path.Combine(motionAbFolder, $"{screen}-ready.txt"),
                    $"on:  {readyOn}{Environment.NewLine}off: {readyOff}{Environment.NewLine}");
            }
            catch (IOException) { }

            AllamErp.Wpf.Theme.ThemeService.AnimationOverride = null;
            AllamErp.Wpf.Theme.ThemeService.ApplyMotion();

            Console.WriteLine($"MOTION-AB|{screen}|{motionAbFolder}");
            return 0;
        }

        // --nav <مفتاح القسم>: يفتح القسم في القائمة (ويقفل الباقي) ويمرّر القائمة عليه،
        // عشان اللقطة تبيّن **كل** أبناء القسم مش أول شاشة بس. بيشتغل مع أي قسم، مش الإعدادات بس.
        if (ValueOf(args, "--nav") is { Length: > 0 } navKey)
        {
            var section = shell.SidebarItems.FirstOrDefault(item =>
                string.Equals(item.Key, navKey, StringComparison.Ordinal));
            if (section is null)
            {
                Log($"NAV_SECTION_MISSING {navKey}");
                Console.WriteLine($"NAV_SECTION_MISSING {navKey}");
            }
            else
            {
                foreach (var other in shell.SidebarItems) other.IsExpanded = ReferenceEquals(other, section);
                Pump(900);
                var navElement = FindNavItem(window, section);
                navElement?.BringIntoView();
                Pump(700);
                Log($"NAV_SECTION {navKey} children={section.Children.Count} shown={section.VisibleChildren.Count} "
                    + $"container={(navElement is null ? "null" : "ok")}");
                Console.WriteLine($"NAV_SECTION {navKey} children={section.Children.Count} shown={section.VisibleChildren.Count}");
            }
        }

        // --hover-nav <مفتاح أو "first">: يفتح القسم ويحط صفه في حالة التحويم قبل اللقطة.
        // التحويم أكتر حركة بيشوفها المستخدم في القائمة، فلازم تبقى قابلة للإثبات بلقطة مش بالكلام.
        if (ValueOf(args, "--hover-nav") is { Length: > 0 } hoverKey)
        {
            var hoverTarget = shell.SidebarItems.FirstOrDefault(item =>
                                  string.Equals(item.Key, hoverKey, StringComparison.Ordinal))
                              ?? shell.SidebarItems.FirstOrDefault(item => item.Children.Count > 0)
                              ?? shell.SidebarItems.FirstOrDefault();

            if (hoverTarget is null)
            {
                Log("HOVER_NAV_MISSING no-items");
                Console.WriteLine("HOVER_NAV_MISSING no-items");
            }
            else
            {
                foreach (var other in shell.SidebarItems) other.IsExpanded = ReferenceEquals(other, hoverTarget);
                Pump(900);
                // الأول بالـAutomationId (ثابت ومش معتمد على مرجع الـDataContext)، وبعدها بالمرجع.
                var hoverRow = FindByAutomationId(window, $"NavSectionButton_{hoverTarget.Key}")
                               ?? FindNavItem(window, hoverTarget);
                hoverRow?.BringIntoView();
                Pump(400);
                var hoverMode = SidebarHoverShot.Apply(hoverRow, Pump);
                Log($"HOVER_NAV {hoverTarget.Key} row={(hoverRow is null ? "null" : "ok")} mode={hoverMode} isMouseOver={hoverRow?.IsMouseOver}");
                Console.WriteLine($"HOVER_NAV {hoverTarget.Key} mode={hoverMode} isMouseOver={hoverRow?.IsMouseOver}");
                Pump(700);
            }
        }

        // ===== فحص الـDataContext (--datacontext-check) =====
        // شاشة بتترسم من غير DataContext = كل الـbindings ميتة، والنص الثابت بس اللي بيبان.
        // العيب ده مابيمسكوش build ولا لقطة، لأن الشاشة بتطلع «سليمة» وفاضية.
        if (dataContextCheck)
        {
            // CurrentView نوعه object (ممكن يكون ScrollViewer أو الشاشة نفسها)، فالـDataContext
            // بيتقري من FrameworkElement.
            var screenView = shell.CurrentView as FrameworkElement;
            var screenViewName = screenView?.GetType().Name ?? shell.CurrentView?.GetType().Name ?? "null";
            var screenContext = screenView?.DataContext;
            Console.WriteLine($"DATACONTEXT {screen} view={screenViewName} dc={(screenContext is null ? "null" : screenContext.GetType().Name)} "
                              + $"binding-errors={bindingErrors.Count}");
            Log($"DATACONTEXT {screen} view={screenViewName} dc={(screenContext is null ? "null" : screenContext.GetType().Name)} "
                + $"binding-errors={bindingErrors.Count}");
            foreach (var error in bindingErrors.Take(10)) Log($"BINDING-ERROR {screen}: {error}");
            if (screenContext is null)
            {
                Log($"NO_DATACONTEXT {screen} — الشاشة بتترسم من غير ViewModel، كل الـbindings ميتة");
                Console.WriteLine($"NO_DATACONTEXT {screen}");
                if (args.Contains("--fail-on-error")) return 5;
            }
            else if (bindingErrors.Count > 0 && args.Contains("--strict-bindings"))
            {
                Log($"BINDING_FAILURES {screen} {bindingErrors.Count}");
                if (args.Contains("--fail-on-error")) return 5;
            }
        }

        // --report <مفتاح>: يختار نوع التقرير في شاشة تقارير المشتريات قبل اللقطة (prices / delivery / statement).
        // كل نوع بيتصوّر بشكله هو: «مقارنة أسعار الموردين» مالهاش إجمالي قيمة ولا متأخر ولا مستحق، فكروت القيمة
        // بتتخفي فيه، وباقي الأنواع كروتها ظاهرة. من غير المفتاح الشاشة بتفتح على النوع الأول زي الأول.
        if (ValueOf(args, "--report") is { Length: > 0 } reportKey)
        {
            // الشاشة اللي الشل بيعرضها دلوقتي — نفس اللي فحص الـDataContext بيقرا منه.
            // (FindByName على "ScreenHost" مش مضمون مع --exact-render، فبنقرا من الشل مباشرة.)
            if (shell.CurrentView is not FrameworkElement reportView
                || reportView.DataContext is not AllamErp.Wpf.ViewModels.PurchaseReportsViewModel purchaseVm)
            {
                Log($"REPORT_UNSUPPORTED screen={screen} — --report بيشتغل على شاشة PurchaseReports بس");
                Console.WriteLine($"REPORT_UNSUPPORTED {screen}");
                return 4;
            }

            var reportKind = purchaseVm.Reports.FirstOrDefault(kind =>
                string.Equals(kind.Key, reportKey, StringComparison.OrdinalIgnoreCase));
            if (reportKind is null)
            {
                var available = string.Join(",", purchaseVm.Reports.Select(kind => kind.Key));
                Log($"REPORT_UNKNOWN {reportKey} — المتاح: {available}");
                Console.WriteLine($"REPORT_UNKNOWN {reportKey} {available}");
                return 4;
            }

            // نفس سياق الواجهة اللي التطبيق بيشتغل جواه: من غيره الـawait جوه الـViewModel بيرجع على ثريد
            // من الـpool، فتعديل Rows والقيم بيحصل برّه ثريد الواجهة والتحميل بيقف في نصّه (الجدول بيتعبّى
            // والكروت بتفضل على أرقام النوع اللي قبله).
            var previousContext = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(
                new System.Windows.Threading.DispatcherSynchronizationContext(System.Windows.Threading.Dispatcher.CurrentDispatcher));
            var reportWaited = 0;
            try
            {
                purchaseVm.SelectedReport = reportKind;
                // الأمر بينوب على نفس التحميل اللي اختيار النوع بيدبّه، وبيرجع لما يخلص — فبنعرف
                // بالظبط إمتى الأرقام وصلت بدل ما نخمّن بمدة.
                var refresh = purchaseVm.RefreshCommand.ExecuteAsync(null);
                while (!refresh.IsCompleted && reportWaited < 25000)
                {
                    Pump(100);
                    reportWaited += 100;
                }

                if (!refresh.IsCompleted) Log($"REPORT_TIMEOUT {reportKind.Key} after {reportWaited}ms");
                else if (refresh.IsFaulted) Log($"REPORT_LOAD_FAILED {reportKind.Key} {refresh.Exception?.GetBaseException().Message}");

                // عدادات الأرقام بتتحرك بعد ما القيمة توصل — بنسيبها تخلص قبل اللقطة.
                Pump(900);
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(previousContext);
            }

            var kpiState = purchaseVm.ShowValueKpis ? "visible" : "hidden";
            Log($"REPORT {reportKind.Key} rows={purchaseVm.Rows.Count} kpis={kpiState} total={purchaseVm.TotalLabel} "
                + $"late={purchaseVm.LateLabel} current={purchaseVm.CurrentLabel} rows-label={purchaseVm.RowsLabel} "
                + $"h1={purchaseVm.H1} subtitle={purchaseVm.Subtitle}");
            Console.WriteLine($"REPORT {reportKind.Key} rows={purchaseVm.Rows.Count} kpis={kpiState} "
                + $"total={purchaseVm.TotalLabel} late={purchaseVm.LateLabel} current={purchaseVm.CurrentLabel} waited={reportWaited}ms");
        }

        // --arg supplier: ملف الطرف يفتح على مورد بدل ما يفتح على أول طرف في القايمة،
        // عشان لقطة الموردين تبقى موجودة زي لقطة العملاء.
        if (string.Equals(ValueOf(args, "--arg"), "supplier", StringComparison.OrdinalIgnoreCase))
        {
            var argHost = FindByName<ContentControl>(window, "ScreenHost");
            if (argHost?.Content is FrameworkElement argView
                && argView.DataContext is AllamErp.Wpf.ViewModels.PartyProfileViewModel partyVm)
            {
                partyVm.SwitchKindCommand.Execute("supplier");
                Pump(3000);
                Log($"party profile switched to supplier (kind={partyVm.Kind})");
            }
        }

        // ===== إثبات الحركة والأداء (--motion-proof) =====
        // قياس على تشغيل حقيقي: زمن الانتقال وتجاوزه، العناصر المتحركة في اللحظة، الـFPS،
        // أول رسم، الذاكرة، وfallback «تقليل الحركة». الكود في MotionProof.cs.
        if (args.Contains("--motion-proof"))
            return MotionProof.Run(window, shell, args);

        // ===== فرامات الانتقال (--motion-frames) =====
        // سلّم 0/90/220ms من تشغيل حقيقي. كل لقطة من انتقال جديد (Dashboard → Stock) عشان
        // كل هدف يتقاس من أول الحركة، ومكتوب معاه الزمن الفعلي اللي اتلقطت عنده.
        if (ValueOf(args, "--motion-frames") is { Length: > 0 } framesFolder)
        {
            Directory.CreateDirectory(framesFolder);
            AllamErp.Wpf.Theme.ThemeService.AnimationOverride = true;
            AllamErp.Wpf.Theme.ThemeService.ApplyMotion();
            // تسخين: أول انتقال بيدفع تكلفة الـJIT فبيتأخر عن الهدف — بنعمله مرة بره السلّم.
            shell.ShowScreen("Stock");
            Pump(1200);
            shell.ShowScreen("Dashboard");
            Pump(1500);

            foreach (var target in new[] { 0, 90, 220 })
            {
                shell.ShowScreen("Dashboard");
                Pump(900);

                var clock = Stopwatch.StartNew();
                shell.ShowScreen("Stock");
                var wait = target - (int)clock.ElapsedMilliseconds;
                if (wait > 0) Pump(wait);

                var grab = (int)clock.ElapsedMilliseconds;
                var frame = ScreenCapture.Capture(window, 0, out _);
                var path = Path.Combine(framesFolder, $"transition-{target:000}ms.png");
                ScreenCapture.Save(frame, path);
                Console.WriteLine($"FRAME|target={target}|grab={grab}|afterSave={(int)clock.ElapsedMilliseconds}|file={path}");
                Pump(700);
            }

            AllamErp.Wpf.Theme.ThemeService.AnimationOverride = null;
            AllamErp.Wpf.Theme.ThemeService.ApplyMotion();
            Console.WriteLine("FRAMES: DONE");
            return 0;
        }

        // ===== فحص الحركة (--motion-check) =====
        // بيقيس الانتقال على تشغيل حقيقي، وبيضغط مرتين ورا بعض، وبيتأكد إن مفيش لقطة فاضية
        // ولا طبقات متراكمة، وإن الحركة المخفّضة بتدي تلاشي بس.
        if (args.Contains("--motion-check"))
        {
            var motionFolder = Path.GetDirectoryName(outFile);
            if (string.IsNullOrWhiteSpace(motionFolder)) motionFolder = ".";

            var problems = new List<string>();
            var screenHost = FindByName<ContentControl>(window, "ScreenHost");
            var screenGhost = FindByName<Image>(window, "ScreenGhost");
            if (screenHost is null) problems.Add("مفيش ScreenHost");
            if (screenHost is null) problems.Add("مفيش ScreenGhost");

            // قياس بالفرامات: بنسجّل وقت أول وآخر فريم اترسم أثناء الحركة (CompositionTarget.Rendering)،
            // فالرقم ده هو زمن الحركة الحقيقي من غير تأخير جدولة الـCompleted.
            var durations = new List<int>();
            var frameCounts = new List<int>();
            var frames = 0;
            var sampling = false;
            EventHandler onFrame = (_, e) =>
            {
                if (!sampling) return;
                frames++;
            };
            CompositionTarget.Rendering += onFrame;
            void Collect(int ms)
            {
                durations.Add(ms);
                if (sampling) frameCounts.Add(frames);
                sampling = false;
            }

            if (screenHost is not null && screenGhost is not null)
            {
                // الـrunner بيبقى فيه حركة ويندوز مقفولة، فبنفرضها مفتوحة عشان الفحص يجرّب الانتقال
                // الكامل (سبرينج ٢٦٠ms + لقطة ٩٠ms) بدل ما يعدّي على مسار الـfallback.
                Console.WriteLine($"MOTION|systemAnimations={AllamErp.Wpf.Theme.ThemeService.AnimationsEnabled}");
                AllamErp.Wpf.Theme.ThemeService.AnimationOverride = true;
                AllamErp.Wpf.Theme.ThemeService.ApplyMotion();

                // تسخين: أول فتح للشاشة الثقيلة بيبني الجداول، فأول إطار بيتأخر —
                // بنقيس على شاشة سخنة زي اللي المستخدم شايفها بعد ما اتنقل مرة.
                shell.ShowScreen("Stock");
                Pump(1600);
                shell.ShowScreen("Dashboard");
                Pump(900);

                AllamErp.Wpf.Navigation.ShellTransition.Completed += Collect;

                // (١) انتقال واحد: لقطة في نص الحركة + قياس المدة
                frames = 0;
                sampling = true;
                shell.ShowScreen("Stock");
                Pump(60);
                var ghostMidVisible = screenGhost.Visibility == Visibility.Visible && screenGhost.Source is not null;
                var midPixels = screenGhost.Source is BitmapSource midBitmap ? $"{midBitmap.PixelWidth}x{midBitmap.PixelHeight}" : "none";
                var hostMidOpacity = screenHost.Opacity;
                var midShot = ScreenCapture.Capture(window, 0, out _);
                ScreenCapture.Save(midShot, Path.Combine(motionFolder, "motion-01-mid.png"));
                Pump(900);

                var afterFirstGhost = screenGhost.Visibility;
                var afterFirstSource = screenGhost.Source is null ? "null" : "still-set";
                var afterFirstOpacity = screenHost.Opacity;

                if (!ghostMidVisible) problems.Add("اللقطة مش ظاهرة في نص الانتقال (وميض/فراغ)");
                if (midPixels == "none") problems.Add("لقطة الشاشة فاضية في نص الانتقال");
                if (hostMidOpacity > 0.95) problems.Add("الشاشة الجديدة ظهرت كاملة فورًا (مفيش انتقال)");
                if (afterFirstGhost != Visibility.Collapsed) problems.Add("اللقطة فضلت ظاهرة بعد الانتقال");
                if (afterFirstSource != "null") problems.Add("اللقطة مااتشالتش من الذاكرة بعد الانتقال");
                if (Math.Abs(afterFirstOpacity - 1) > 0.01) problems.Add("شفافية الشاشة مارجعتش ١ بعد الانتقال");

                // (٢) ضغط سريع ٣ مرات ورا بعض على شاشات مختلفة
                shell.ShowScreen("Dashboard");
                Pump(35);
                shell.ShowScreen("Stock");
                Pump(35);
                shell.ShowScreen("Dashboard");
                Pump(1200);

                if (screenGhost.Visibility != Visibility.Collapsed) problems.Add("الضغط السريع ساب لقطة ظاهرة");
                if (screenGhost.Source is not null) problems.Add("الضغط السريع ساب لقطة متراكمة");
                if (Math.Abs(screenHost.Opacity - 1) > 0.01) problems.Add("الضغط السريع ساب الشاشة شفافة");
                if (screenHost.RenderTransform is TransformGroup rapidGroup && rapidGroup.Children.Count > 2)
                    problems.Add("فيه ترانسفورم زيادة على الشاشة (طبقات)");

                // (٣) الـfallback (تقليل الحركة أو جهاز بطيء): نفس الشكل بمدد v6 — ١٤٠ خروج و٢٢٠ دخول
                AllamErp.Wpf.Theme.ThemeService.AnimationOverride = false;
                AllamErp.Wpf.Theme.ThemeService.ApplyMotion();
                shell.ShowScreen("Stock");
                Pump(60);
                var reducedGhost = screenGhost.Visibility;
                Pump(500);
                var reducedOpacity = screenHost.Opacity;
                AllamErp.Wpf.Theme.ThemeService.AnimationOverride = null;
                AllamErp.Wpf.Theme.ThemeService.ApplyMotion();

                if (reducedGhost != Visibility.Visible) problems.Add("الـfallback مش بيعرض لقطة الشاشة القديمة");
                if (Math.Abs(reducedOpacity - 1) > 0.01) problems.Add("الحركة المخفّضة سابت الشاشة مش ظاهرة");

                AllamErp.Wpf.Navigation.ShellTransition.Completed -= Collect;

                CompositionTarget.Rendering -= onFrame;

                // زمن الحركة = فرق أول وآخر فريم. الـCompleted بيتأخر بتأخير الـdispatcher فمش مقياس للحركة.
                // الساعة بتاعة الحركة: لازم تخلص عند ٣٢٠ms (٨٠ تداخل + ٢٤٠ دخول)
                // الانتقالات دي اتقاست على مسار السبرينج (AnimationOverride=true فوق)،
                // فالمتوقع ٢٦٠ms + تأخير الـdispatcher على رانر بطيء.
                var expectedEnter = AllamErp.Wpf.Navigation.ShellMotionSpec.EnterMsFor(spring: true);
                foreach (var ms in durations)
                {
                    if (ms > expectedEnter + 400)
                        problems.Add($"ساعة الحركة خلصت عند {ms}ms — أكتر من {expectedEnter}ms");
                    if (ms < expectedEnter - 20)
                        problems.Add($"ساعة الحركة خلصت عند {ms}ms — أقل من {expectedEnter}ms (الحركة بتتقص)");
                }
                // عدد الفريمات معلوماتي: الـrunner مالوش شاشة حقيقية فمش بيرسم ٦٠ هرتز،
                // فمش معيار فشل — زمن الحركة (ساعة الستوري بورد) هو المعيار.
                if (frameCounts.Count > 0 && frameCounts[0] == 0)
                    problems.Add("مفيش ولا فريم اترسم أثناء الانتقال");

                Console.WriteLine($"MOTION|transitions={durations.Count}|wall={string.Join(",", durations)}|frames={string.Join(",", frameCounts)}|midGhost={ghostMidVisible}|midPixels={midPixels}|afterGhost={afterFirstGhost}|afterSource={afterFirstSource}|afterOpacity={afterFirstOpacity:0.###}|reducedGhost={reducedGhost}|reducedOpacity={reducedOpacity:0.###}");
            }

            foreach (var problem in problems) Console.WriteLine($"MOTION-FAIL: {problem}");
            Console.WriteLine(problems.Count == 0 ? "MOTION-CHECK: PASS" : $"MOTION-CHECK: FAIL ({problems.Count})");
            return problems.Count == 0 ? 0 : 1;
        }

        // شاشة الاسترداد: بنكتب ٣ نسخ في مجلد الاسترداد الحقيقي، وبعدين بنفتح الشاشة
        // عشان اللقطة تعرض قائمة حقيقية زي اللي الفني بيشوفها بعد قفل غير طبيعي.
        if (string.Equals(screen, "SeparationRecovery", StringComparison.OrdinalIgnoreCase))
        {
            var store = new Allam.Separation.Separation.SeparationRecoveryStore();
            store.BeginSession("demo.jpg");
            var designs = new[]
            {
                ("silenced.jpg", "لون سادة", "A4", 240.0, 2, new[] { "أحمر", "أسود" }),
                ("demo-flat.svg", "فيكتور", "A3", 280.0, 3, new[] { "أزرق", "أبيض", "أسود" }),
                ("built-in-the-dark.jpg", "CMYK هافتون", "A3 Plus", 300.0, 4, new[] { "سماوي", "أرجواني", "أصفر", "أسود" }),
            };
            var stamp = DateTimeOffset.Now;
            for (var i = 0; i < designs.Length; i++)
            {
                var (name, process, paper, printWidth, lpi, inks) = designs[i];
                store.Save(new Allam.Separation.Separation.RecoverySnapshot(
                    $"demo{i + 1}",
                    stamp.AddMinutes(-12 * (i + 1)),
                    Path.Combine("tools", "AllamErp.UiSnapshot", "designs", name),
                    process,
                    paper,
                    printWidth,
                    lpi,
                    720,
                    0.3,
                    inks,
                    ""));
            }

            Log($"recovery snapshots seeded: {store.List().Count} in {store.Folder}");
        }

        // شاشة الفصل: في وضع اللقطات بس بنحمّل تصميمًا تجريبيًا ونولّد الأفلام،
        // عشان اللقطة تعرض كانفس وأفلام حقيقية بدل الحالة الفاضية. التطبيق نفسه مايتغيرش.
        if (string.Equals(screen, "SeparationWorkspace", StringComparison.OrdinalIgnoreCase))
        {
            var design = ValueOf(args, "--design");
            if (string.IsNullOrWhiteSpace(design))
            {
                var candidates = new[]
                {
                    Path.Combine(AppContext.BaseDirectory, "designs", "silenced.jpg"),
                    Path.Combine(Directory.GetCurrentDirectory(), "tools", "AllamErp.UiSnapshot", "designs", "silenced.jpg"),
                    Path.Combine(AppContext.BaseDirectory, "designs", "stay-weird.jpg"),
                };
                if (args.Contains("--psd-demo"))
                {
                    // ملف PSD بثلاث طبقات مسمّاة — إثبات إن اسم الطبقة بيبقى اسم الحبر.
                    var demoPath = Path.Combine(Path.GetTempPath(), "allam-layers-demo.psd");
                    Allam.Separation.Import.PsdWriter.WriteDemo(demoPath);
                    Log($"PSD demo written: {demoPath}");
                    candidates = candidates.Prepend(demoPath).ToArray();
                }

                if (args.Contains("--pdf-demo"))
                {
                    // ملف إليستريتور/PDF بطبقات: الشاشة لازم تقول إنه مش مقروء بطبقات.
                    var demoPdf = Path.Combine(Path.GetTempPath(), "allam-layers-demo.pdf");
                    Allam.Separation.Import.PdfLayerProbe.WriteDemo(demoPdf);
                    Log($"PDF demo written: {demoPdf}");
                    candidates = candidates.Prepend(demoPdf).ToArray();
                }

                var psdDesign = ValueOf(args, "--psd-design");
                if (!string.IsNullOrWhiteSpace(psdDesign) && File.Exists(psdDesign))
                {
                    design = psdDesign;
                    Log($"PSD design for the capture: {psdDesign}");
                }
                else
                {
                    design = candidates.FirstOrDefault(File.Exists) ?? "";
                }
            }

            var separation = (shell.CurrentView as System.Windows.FrameworkElement)?.DataContext
                as AllamErp.Wpf.ViewModels.SeparationWorkspaceViewModel;
            if (design.Length > 0 && File.Exists(design) && separation is not null)
            {
                separation.DesignPath = design;
                var demoProcess = ValueOf(args, "--process");
                if (!string.IsNullOrWhiteSpace(demoProcess)) separation.SelectedProcess = demoProcess;
                // ٣٠٠ DPI في اللقطة: نفس الفيلم بجزء من الوقت والذاكرة، والكانفس والشريط هما اللي بنشوفهم.
                separation.Dpi = 300;
                // التصميم التجريبي silenced.jpg طوله ١٣٠٨ وعرضه ٧٣٦ (نسبة ١٫٧٨)، فبعرض ٢٨٠ مم
                // ارتفاعه ٤٩٨ مم — أطول من A3 Plus (٤٨٣). العرض الافتراضي في اللقطة ٢٤٠ مم
                // عشان الفيلم يطلع فعلاً بمقاسه ١:١ بدل ما الحالة تترفض.
                var demoWidth = ValueOf(args, "--print-width");
                if (args.Contains("--trap"))
                {
                    separation.TrapEnabled = true;
                    separation.TrapMm = 0.2;
                    Log("trapping enabled at 0.2 mm for the capture");
                }

                if (args.Contains("--auto-underbase"))
                {
                    separation.AutoUnderbase = true;
                    separation.UnderbaseFloorPercent = 0;
                    // قماش غامق: الأرضية البيضا مش بتتحط على قماش فاتح، فبنجيب الحالة اللي بتتولد فيها.
                    separation.Garment = "أسود #000000";
                    Log($"auto underbase enabled (1 mm shrink, floor 0%) on garment {separation.Garment}");
                }

                if (args.Contains("--underbase-suggested"))
                {
                    // نفس اللقطة بس بالشوك المقترح (٠٫٥ مم) — عشان يبان شكل الأرضية بعد الاقتراح.
                    separation.AutoUnderbase = true;
                    separation.UnderbaseFloorPercent = 0;
                    separation.UnderbaseShrinkMm = 0.5;
                    separation.Garment = "أسود #000000";
                    Log($"auto underbase at the suggested {separation.UnderbaseShrinkMm:0.0#} mm on garment {separation.Garment}");
                }

                if (args.Contains("--halftone"))
                {
                    separation.AnglePresetLabel = "٤٥/٧٥";
                    separation.DotShapeLabel = "بيضاوية";
                    separation.Lpi = 65;
                    Log($"halftone preset for the capture: {separation.HalftoneLabel}");
                }

                separation.PrintWidthMm = double.TryParse(demoWidth, out var demoWidthMm) && demoWidthMm > 0
                    ? demoWidthMm
                    : 240;
                Log($"separation print width {separation.PrintWidthMm:0} mm");
                Console.WriteLine($"separation print width {separation.PrintWidthMm:0} mm");
                Log($"separation demo design {design}");
                Console.WriteLine($"separation demo design {design} dpi={separation.Dpi}");
                try
                {
                    // الأدوات دي مالهاش DispatcherSynchronizationContext، فالاستكمالات بترجع على
                    // خيط من الـpool، والـAsyncRelayCommand بيلمس الزرار من الخيط ده فيوقع البرنامج.
                    // في التطبيق العادي السياق موجود على خيط الواجهة — هنا بنركّبه بالظبط.
                    SynchronizationContext.SetSynchronizationContext(
                        new System.Windows.Threading.DispatcherSynchronizationContext(
                            System.Windows.Threading.Dispatcher.CurrentDispatcher));
                    var generation = separation.GenerateFilmsCommand.ExecuteAsync(null);
                    var waitedFilms = 0;
                    while (!generation.IsCompleted && waitedFilms < 240000)
                    {
                        Pump(250);
                        waitedFilms += 250;
                    }
                    if (generation.IsFaulted)
                    {
                        Log($"SEPARATION_FAILED {generation.Exception?.GetBaseException().Message}");
                        Console.WriteLine($"SEPARATION_FAILED {generation.Exception?.GetBaseException()}");
                    }
                    Pump(500);
                    Log($"separation films={separation.Channels.Count} in {waitedFilms} ms: "
                        + string.Join(", ", separation.Channels.Select(c => c.Name)));
                    Console.WriteLine($"separation films={separation.Channels.Count} in {waitedFilms} ms: "
                        + string.Join(", ", separation.Channels.Select(c => c.Name)));
                    // تشخيص الأرقام: المساحة (أي بكسل فيه حبر) مقابل كمية الحبر (المتوسط)، ولون الحبر.
                    foreach (var tile in separation.Channels)
                    {
                        Console.WriteLine($"SEP-TILE {tile.Name} shown={tile.Coverage}");
                        Console.WriteLine($"SEP-CHANNEL {tile.Name} ink={tile.Channel.InkColor.Hex} "
                            + $"area={tile.Channel.CoveragePercent:0.00}% mean={tile.Channel.InkPercent:0.00}% "
                            + $"flat={tile.Channel.IsFlat}");
                    }
                    if (separation.Channels.Count == 0)
                    {
                        Log("SEPARATION_EMPTY no films produced");
                    }

                    if (args.Contains("--print-dialog") && separation.Channels.Count > 0)
                    {
                        var dialog = new AllamErp.Wpf.Views.FilmPrintWindow(
                            separation.Channels.Select(c => (c.Name, c.FilmPath)),
                            separation.PaperLabel,
                            separation.Settings.SelectedMarkerId != "none")
                        {
                            Owner = window,
                            WindowStartupLocation = WindowStartupLocation.Manual,
                            Left = 0,
                            Top = 0,
                        };
                        dialog.Show();
                        Pump(1500);
                        var dialogShot = ScreenCapture.Capture(dialog, 0, out var dialogPercent);
                        ScreenCapture.Save(dialogShot, outFile);
                        Log($"rendered FilmPrint {dialogShot.PixelWidth}x{dialogShot.PixelHeight} ({dialogPercent}%)");
                        dialog.Close();
                        app.Shutdown(0);
                        return 0;
                    }
                }
                catch (Exception ex)
                {
                    // اللقطة بتتحفظ حتى لو التوليد وقع — وإحنا عارفين السبب من اللوج.
                    Log($"SEPARATION_EXCEPTION {ex.GetBaseException().Message}");
                    Console.WriteLine($"SEPARATION_EXCEPTION {ex}");
                }
            }
            else
            {
                Log($"separation demo design missing ({design})");
            }
        }
        // التحكم المطلوب في آخر الرافعة، فبننزّل الشاشة عليه (في وسطها) قبل التصوير.
        // جولة QA: بتمشي على كل عنصر تفاعلي في الشاشة وتقول حالته — زر ميت، تحكم مقصوص،
        // عنصر مش ظاهر، أو استثناء لما يتغيّر. مفيش «مفيش مشاكل» من غير السطور دي.
        if (args.Contains("--qa-sweep") && shell.CurrentView is FrameworkElement qaSweepRoot)
        {
            RunQaSweep(qaSweepRoot);
        }

        var scrollTarget = ValueOf(args, "--scroll-to");
        if (!string.IsNullOrWhiteSpace(scrollTarget) && shell.CurrentView is FrameworkElement railView)
        {
            var control = FindBound(railView, scrollTarget);
            if (control is not null)
            {
                var scroller = AncestorScrollViewer(control);
                if (scroller is not null)
                {
                    var offset = control.TransformToAncestor(scroller).Transform(new System.Windows.Point(0, 0)).Y;
                    var centred = offset + scroller.VerticalOffset - scroller.ViewportHeight / 2
                        + control.ActualHeight / 2;
                    scroller.ScrollToVerticalOffset(Math.Max(0, centred));
                    Pump(400);
                    scroller.UpdateLayout();
                }
                else
                {
                    control.BringIntoView();
                }

                Pump(400);
                Log($"rail scrolled to {scrollTarget}");
                Console.WriteLine($"rail scrolled to {scrollTarget}");
            }
            else
            {
                Log($"SCROLL_TARGET_MISSING {scrollTarget} not found in the view");
                Console.WriteLine($"SCROLL_TARGET_MISSING {scrollTarget}");
                if (args.Contains("--fail-on-error")) return 4;
            }
        }

        // أرقام الرافعة في اللوج: اللقطة بتوري النص، واللوج بيثبت القيمة اللي وراه.
        if (shell.CurrentView is FrameworkElement sepView
            && sepView.DataContext is AllamErp.Wpf.ViewModels.SeparationWorkspaceViewModel sepVm)
        {
            Log($"RAIL-UI trapLabel={sepVm.TrapLabel} | trapSummary={sepVm.TrapSummary} "
                + $"| underbaseLabel={sepVm.UnderbaseLabel} | underbaseSummary={sepVm.UnderbaseSummary}");
            Console.WriteLine($"RAIL-UI trapLabel={sepVm.TrapLabel} | trapSummary={sepVm.TrapSummary} "
                + $"| underbaseLabel={sepVm.UnderbaseLabel} | underbaseSummary={sepVm.UnderbaseSummary}");
        }

        // رقم مرجعي ظاهر جوه الشاشة نفسها = خطأ اتعرض للمستخدم من الـViewModel، مش بانر الشل.
        // قبل كده البوابة كانت شايفة بانر الشل بس، فشاشة زي SublimationOrder كانت بتفتح وفيها
        // «حصل خطأ غير متوقع (رقم مرجعي REF-…)» والبوابة بتقول تمام.
        if (shell.CurrentView is FrameworkElement refView)
        {
            var errorText = FindSupportReference(refView);
            if (errorText is not null)
            {
                Log($"SCREEN_ERROR_TEXT {screen}: {errorText}");
                Console.WriteLine($"SCREEN_ERROR_TEXT {screen}");
                if (args.Contains("--fail-on-error")) return 5;
            }
        }

        var shown = shell.CurrentView?.GetType().Name ?? "null";
        Log($"window {window.ActualWidth}x{window.ActualHeight} view {shown}");
        // بانر الخطأ في الشل بيتكتب في اللوج — اللقطة لوحدها بتوريه مقصوص ومش مقروء.
        if (shell.HasError)
        {
            Log($"screen error banner: {shell.ErrorMessage} [{shell.ErrorReference}]");
            // فحص وقت التشغيل: أي شاشة بتفتح ببانر خطأ (خدمة مش مسجّلة في DI، ستايل غلط،
            // استعلام فاشل) بتفشّل التشغيل — بدل ما اللقطة تتحفظ وتبان سليمة.
            if (args.Contains("--fail-on-error"))
            {
                Log($"SCREEN_FAILED {screen}");
                return 3;
            }
        }
        // شاشة مطلوبة ما ظهرتش = اللقطة هتكون لشاشة تانية، فبنفشل بدل ما نحفظ صورة غلط
        // تاب التحليلات في سجل الإنتاج
        if (args.Contains("--analytics")
            && shell.CurrentView is FrameworkElement analyticsView
            && analyticsView.DataContext is AllamErp.Wpf.ViewModels.ProductionLogViewModel analyticsVm)
        {
            analyticsVm.SelectTabCommand.Execute("analytics");
            Pump(500);
            Log("production log switched to the analytics tab");
        }

        // تاب الدفعة في سجل الإنتاج
        if (args.Contains("--batch")
            && shell.CurrentView is FrameworkElement batchView
            && batchView.DataContext is AllamErp.Wpf.ViewModels.ProductionLogViewModel batchVm)
        {
            batchVm.SelectTabCommand.Execute("batch");
            batchVm.AddBatchRowCommand.Execute(null);
            Pump(400);
            Log("production log switched to the batch tab");
        }

        // بند ١٤٤: لقطة قيد اليومية بسطور ممتلئة — متوازن وغير متوازن.
        if ((args.Contains("--journal-balanced") || args.Contains("--journal-unbalanced"))
            && shell.CurrentView is FrameworkElement journalView
            && journalView.DataContext is AllamErp.Wpf.ViewModels.JournalEntryViewModel journalVm)
        {
            // الشاشة بتحمّل الحسابات في Loaded — بنستنى بدل ما نبلوك الـUI thread.
            for (var wait = 0; wait < 5000 && journalVm.Accounts.Count < 2; wait += 100) Pump(100);
            var picks = journalVm.Accounts.Take(2).ToList();
            if (picks.Count == 2 && journalVm.Lines.Count >= 2)
            {
                var balanced = args.Contains("--journal-balanced");
                journalVm.Lines[0].Account = picks[0];
                journalVm.Lines[0].DebitText = "12500.00";
                journalVm.Lines[0].Note = "تحصيل من العميل";
                journalVm.Lines[1].Account = picks[1];
                if (balanced) journalVm.Lines[1].CreditText = "12500.00";
                else journalVm.Lines[1].CreditText = "11000.00";
                journalVm.Lines[1].Note = "إيراد ورشة";
                journalVm.Description = "قيد يومية — تحصيل وإيراد";
                Pump(700);
                Log($"journal entry filled (balanced={balanced}): debit {journalVm.TotalDebit} credit {journalVm.TotalCredit} canSave={journalVm.CanSave}");
            }
            else
            {
                Log($"journal demo skipped: accounts={picks.Count} lines={journalVm.Lines.Count}");
            }
        }

        var priceArg = ValueOf(args, "--silk-price");
        if (shell.CurrentView is FrameworkElement demoView
            && demoView.DataContext is AllamErp.Wpf.ViewModels.SilkJobFormViewModel demoForm)
        {
            if (string.IsNullOrWhiteSpace(demoForm.JobTitle)) demoForm.JobTitle = "شعار أمامي — ٣ ألوان";
            if (string.IsNullOrWhiteSpace(demoForm.Notes))
            {
                demoForm.Notes = "Pantone 186 C — تشطيب مطفي، الطباعة على صدر التيشيرت فقط.";
            }
            Pump(200);
        }

        if (!string.IsNullOrWhiteSpace(priceArg)
            && shell.CurrentView is FrameworkElement view
            && view.DataContext is AllamErp.Wpf.ViewModels.SilkJobFormViewModel form)
        {
            form.SellingPrice = decimal.Parse(priceArg, System.Globalization.CultureInfo.InvariantCulture);
            Pump(600);
            Log($"silk price set to {form.SellingPrice}");
        }

        var expected = AllamErp.Wpf.Navigation.NavigationService.Screens.TryGetValue(screen, out var screenType)
            ? screenType.Name
            : screen + "View";
        if (!string.Equals(shown, expected, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"requested screen {screen} ({expected}) but the shell is showing {shown}");
        }

        // تحديد صف وفوكس على البحث عشان لقطة تبديل الوضع الليلي توري إن الحالة سليمة بعد التبديل.
        if (args.Contains("--select-row")) SelectFirstRow(shell.CurrentView as DependencyObject);
        // --click <اسم>: بيضغط زر على الشاشة الحالية قبل اللقطة، بالاسم اللي في
        // AutomationProperties.Name أو AutomationId أو نص الزر.
        // --click-modal: نفس الضغطة بس الزرار بيفتح نافذة (ShowDialog) — بنستنى النافذة
        // على الـdispatcher ونلقطها هي نفسها ونقفلها، وإلا الضغطة تعلّق الأداة.
        var clickName = ValueOf(args, "--click") ?? ValueOf(args, "--click-modal");
        if (!string.IsNullOrWhiteSpace(clickName))
        {
            var modalDone = false;
            if (args.Contains("--click-modal"))
            {
                // النافذة بتتفتح جوه ShowDialog (nested dispatcher loop)، فبنستناها من
                // callback على الـidle — بس بنلمّها كام مرة قبل ما نستسلم، لأنها ساعات
                // بتظهر بعد أول لفة. ولما نلقطها بنرجع من الأمر كله عشان اللقطة العادية
                // بعد كده ما تطمسش لقطة النافذة.
                window.Dispatcher.BeginInvoke(new Action(() =>
                {
                    Window? dialog = null;
                    for (var i = 0; i < 40 && dialog is null; i++)
                    {
                        dialog = System.Windows.Application.Current.Windows.OfType<Window>()
                            .LastOrDefault(w => !ReferenceEquals(w, window) && w.IsVisible);
                        if (dialog is null) Pump(100);
                    }

                    if (dialog is null)
                    {
                        Log("modal did not open");
                        modalDone = true;
                        return;
                    }

                    Pump(400);
                    var modalShot = ScreenCapture.Capture(dialog, 0, out var modalPercent);
                    ScreenCapture.Save(modalShot, outFile);
                    Log($"modal {dialog.Title} captured ({modalPercent}% content)");
                    dialog.Close();
                    modalDone = true;
                }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            }

            // بندوّر في الشاشة الحالية الأول، وبعدين في النافذة كلها — فيه أزرار
            // (زي «أمر قسم جديد» في الهيدر و«إضافة مرحلة إنتاج» جوه صف الجدول) مش
            // جوه شجرة الـview الحالي.
            if (!ClickButton(shell.CurrentView as DependencyObject, clickName)
                && !ClickButton(window, clickName))
                throw new InvalidOperationException($"زر «{clickName}» مش موجود على شاشة {screen}");

            Pump(900);
            Log($"clicked {clickName}");
            if (modalDone) return 0;
        }
        // سحب كروت الرئيسية برمجيًا (WidgetBoard) للقطات: --drag-cards 0,2 --drag-progress 0.45 --drag-commit
        if (ValueOf(args, "--drag-cards") is { Length: > 0 } dragSpec)
        {
            var dragParts = dragSpec.Split(',');
            if (dragParts.Length != 2) throw new InvalidOperationException("--drag-cards محتاج from,to");

            var dragFrom = int.Parse(dragParts[0], System.Globalization.CultureInfo.InvariantCulture);
            var dragTo = int.Parse(dragParts[1], System.Globalization.CultureInfo.InvariantCulture);
            var dragProgress = double.TryParse(ValueOf(args, "--drag-progress"),
                System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture,
                out var parsedProgress)
                ? parsedProgress
                : 0.45;

            var boardHost = (shell.CurrentView as FrameworkElement)?.FindName("KpiGrid") as ItemsControl
                ?? throw new InvalidOperationException("مش لاقي KpiGrid على الشاشة الحالية");

            if (!AllamErp.Wpf.Shell.WidgetBoard.PreviewDrag(boardHost, dragFrom, dragTo, dragProgress))
                throw new InvalidOperationException($"السحب البرمجي مش اشتغل ({dragFrom}->{dragTo})");

            Log($"drag preview {dragFrom}->{dragTo} @ {dragProgress:0.00}");

            if (args.Contains("--drag-commit"))
            {
                Pump(600);
                if (!AllamErp.Wpf.Shell.WidgetBoard.CommitPreviewDrag(boardHost))
                    throw new InvalidOperationException("تثبيت السحب البرمجي فشل");
                // الحفظ في الإعدادات غير متزامن — بنسيب وقت كافي قبل ما اللقطة تتاخد.
                Pump(3000);
                DumpWidgetLayout(outFile, "after-commit");
                Log("drag committed");
            }
        }

        // سحب أقسام الرئيسية برمجيًا (الأماكن الثابتة) للقطات:
        // --drag-sections 0,3 --drag-progress 0.45 --drag-commit
        if (ValueOf(args, "--drag-sections") is { Length: > 0 } sectionSpec)
        {
            var sectionParts = sectionSpec.Split(',');
            if (sectionParts.Length != 2) throw new InvalidOperationException("--drag-sections محتاج from,to");

            var sectionFrom = int.Parse(sectionParts[0], System.Globalization.CultureInfo.InvariantCulture);
            var sectionTo = int.Parse(sectionParts[1], System.Globalization.CultureInfo.InvariantCulture);
            var sectionProgress = double.TryParse(ValueOf(args, "--drag-progress"),
                System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture,
                out var parsedSectionProgress)
                ? parsedSectionProgress
                : 0.45;

            if (shell.CurrentView is not AllamErp.Wpf.Views.Screens.DashboardView dashboardView)
                throw new InvalidOperationException("الشاشة الحالية مش الرئيسية — السحب ده على أقسام الرئيسية بس");

            if (!dashboardView.PreviewCardDrag(sectionFrom, sectionTo, sectionProgress))
                throw new InvalidOperationException($"سحب الأقسام البرمجي مش اشتغل ({sectionFrom}->{sectionTo})");

            Log($"section drag preview {sectionFrom}->{sectionTo} @ {sectionProgress:0.00} | {dashboardView.DescribeCardSlots()}");

            if (args.Contains("--drag-commit"))
            {
                Pump(600);
                if (!dashboardView.CommitCardDrag()) throw new InvalidOperationException("تثبيت سحب الأقسام فشل");
                // الحفظ في القاعدة غير متزامن — بنسيب وقت كافي قبل ما اللقطة تتاخد.
                Pump(3000);
                Log($"sections after commit | {dashboardView.DescribeCardSlots()}");
                Log("sections drag committed");
            }
        }

        // دليل في السجل: مين قاعد فين في الأماكن التسعة بعد التحميل (وبعد إعادة الفتح كمان).
        if (shell.CurrentView is AllamErp.Wpf.Views.Screens.DashboardView dashboardSlots)
            Log($"sections | {dashboardSlots.DescribeCardSlots()}");

        if (args.Contains("--focus-search")) FocusSearch(window);
        Pump(300);

        // بند ٢٧: لقطة الهيكل الرمادي — بنخلي الشاشة في حالة تحميل قبل التصوير.
        if (args.Contains("--loading") && shell.CurrentView is FrameworkElement loadingView)
        {
            var property = loadingView.DataContext?.GetType().GetProperty("IsLoading");
            if (property?.CanWrite == true) property.SetValue(loadingView.DataContext, true);
            Pump(500);
            Log("loading state forced for the skeleton capture");
        }

        // بند ٢٩: لقطة «مفيش نتائج للفلتر ده» — بحث مش موجود في الداتا.
        if (args.Contains("--filter-empty") && shell.CurrentView is FrameworkElement filterView)
        {
            var data = filterView.DataContext;
            var property = data?.GetType().GetProperty("SearchText");
            if (property?.CanWrite == true) property.SetValue(data, "زززز-مش-موجود");

            // التشغيل المباشر لإعادة التحميل أضمن من انتظار الـdebounce جوه اللقطة.
            foreach (var name in new[] { "ReloadCommand", "RefreshCommand", "LoadCommand" })
            {
                if (data?.GetType().GetProperty(name)?.GetValue(data) is System.Windows.Input.ICommand command
                    && command.CanExecute(null))
                {
                    command.Execute(null);
                    break;
                }
            }

            // بنجبر إعادة الرسم وإلا ممكن تتاخد صورة قديمة قبل ما الصفوف تتشال.
            Pump(2500);
            window.UpdateLayout();
            window.InvalidateVisual();
            Pump(900);
            Log("filter with no matches forced for the empty-state capture");
        }

        // بند ٢٥: لقطة التوست وزر «تراجع».
        if (args.Contains("--toast-undo"))
        {
            AllamErp.Wpf.Navigation.ShellNavigation.Toast("اتشال «قطن أبيض ١٢٠» من التحويل", () => { });
            Pump(400);
            Log("undo toast shown for the capture");
        }

        // بند ٣٠: حالة الحفظ — بنضغط Ctrl+S وبنصوّر والزر بيقول «اتحفظ ✓».
        if (args.Contains("--save-state"))
        {
            // بنعرض شكل الشريحة بس — تنفيذ حفظ حقيقي جوه اللقطة بيكسر على الثريد.
            shell.PreviewSaveState();
            Pump(400);
            Log($"save state -> '{shell.SaveStateLabel}'");
        }

        // بند ١٣٧: زر «مصروف سريع» في الشل بيفتح المصروفات ويوري التلميح.
        if (args.Contains("--quick-expense"))
        {
            if (shell.CurrentView is FrameworkElement quickView
                && quickView.DataContext?.GetType().GetMethod("BeginQuickExpense") is { } beginQuick)
            {
                beginQuick.Invoke(quickView.DataContext, null);
            }

            Pump(400);
            Log($"quick expense hint -> {shell.CurrentView?.GetType().Name ?? "null"}");
        }

        // لوحة الأوامر الجديدة (Ctrl+K): بنفتحها من غير ShowDialog عشان تتصوّر.
        if (args.Contains("--command-palette"))
        {
            var shellVm = window.DataContext as ShellViewModel
                ?? throw new InvalidOperationException("shell view model missing");
            var commandPalette = new AllamErp.Wpf.Views.CommandPaletteWindow(shellVm.SidebarItems)
            {
                Owner = window,
                WindowStartupLocation = WindowStartupLocation.CenterOwner
            };
            commandPalette.Show();
            Pump(900);
            var cpShot = ScreenCapture.Capture(commandPalette, 0, out _);
            ScreenCapture.Save(cpShot, outFile);
            Log($"rendered CommandPalette {cpShot.PixelWidth}x{cpShot.PixelHeight}");
            commandPalette.Close();
            Pump(200);
            return 0;
        }

        // بحث Ctrl+K: بنفتحه من غير ShowDialog عشان يتصوّر، وبندوّر على كلمة موجودة في الداتا.
        if (args.Contains("--palette"))
        {
            shell.OpenSearch(modal: false);
            Pump(700);
            var palette = System.Windows.Application.Current?.Windows
                .OfType<AllamErp.Wpf.Views.SearchPalette>()
                .FirstOrDefault()
                ?? throw new InvalidOperationException("search palette did not open");
            palette.SearchText = ValueOf(args, "--palette") ?? "قطن";
            Pump(900);
            var paletteShot = ScreenCapture.Capture(palette, 0, out _);
            ScreenCapture.Save(paletteShot, outFile);
            Log($"rendered SearchPalette {paletteShot.PixelWidth}x{paletteShot.PixelHeight} " +
                $"({paletteShot.PixelWidth > 0} px)");
            palette.Close();
            Pump(200);
            return 0;
        }

        // «حول القسم» + التحديث الإجباري: بيان تحديث مؤقت بنسخة أعلى وإجباري.
        if (args.Contains("--about") || args.Contains("--about-live"))
        {
            // --about: بيان تجريبي بحالة «إجباري» عشان الشكل يتصوّر، ورابطه صفحة الإصدارات الحقيقية.
            // --about-live: فحص حقيقي على endpoint المشروع من غير أي بيان تجريبي.
            string? manifestPath = null;
            if (args.Contains("--about"))
            {
                manifestPath = Path.Combine(Path.GetTempPath(), "allam-update-demo.json");
                File.WriteAllText(manifestPath,
                    "{\"Version\":\"9.9.9\",\"Url\":\"https://github.com/topy19006/allam-erp/releases/latest\"," +
                    "\"Notes\":\"إصلاح مقاسات الفيلم + سرعة الفصل + تحديث إجباري لأمان التراخيص.\"," +
                    "\"Mandatory\":true}");
            }

            var about = new AllamErp.Wpf.Views.AboutSeparationWindow(manifestPath)
            {
                Owner = window,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = 0,
                Top = 0,
            };
            about.Show();
            about.ViewModel.CheckCommand.Execute(null);
            Pump(2500);
            var aboutShot = ScreenCapture.Capture(about, 0, out _);
            ScreenCapture.Save(aboutShot, outFile);
            Log($"rendered About {aboutShot.PixelWidth}x{aboutShot.PixelHeight} state={about.ViewModel.StateLabel}");
            about.Close();
            app.Shutdown(0);
            return 0;
        }

        // قائمة «ملف» مفتوحة: دليل بالصورة على «ملفات أخيرة» (بنود ٢ و٤٩).
        // القائمة المنسدلة بتترسم في Popup بنافذة منفصلة، فبنصوّر من الشاشة نفسها.
        // أسماء بديلة بالإنجليزي: سطر أوامر الـrunner بيكسر العربي (بيوصل '???')،
        // والقائمة نفسها عربي — فبنترجم الاسم هنا بدل ما نعتمد على الترميز.
        static string MenuHeader(string name) => name switch
        {
            "file" => "ملف",
            "recent" => "ملفات أخيرة",
            "view" => "عرض",
            "tools" => "أدوات",
            "help" => "مساعدة",
            _ => name,
        };

        var openMenu = MenuHeader(ValueOf(args, "--open-menu") ?? string.Empty);
        if (!string.IsNullOrWhiteSpace(openMenu))
        {
            Log($"opening menu '{openMenu}'");

            if (shell.CurrentView is FrameworkElement menuView
                && menuView.DataContext is AllamErp.Wpf.ViewModels.SeparationWorkspaceViewModel sepMenuVm)
            {
                foreach (var recent in (ValueOf(args, "--recent") ?? string.Empty)
                             .Split(';', StringSplitOptions.RemoveEmptyEntries))
                {
                    sepMenuVm.RecentFiles.Add(new AllamErp.Wpf.ViewModels.SeparationRecentItem(recent, null));
                }

                if (sepMenuVm.RecentFiles.Count == 0)
                {
                    sepMenuVm.RecentFiles.Add(new AllamErp.Wpf.ViewModels.SeparationRecentItem(@"D:\work\front-tooth.jpg", null));
                    sepMenuVm.RecentFiles.Add(new AllamErp.Wpf.ViewModels.SeparationRecentItem(@"D:\work\workshop-logo.png", null));
                    sepMenuVm.RecentFiles.Add(new AllamErp.Wpf.ViewModels.SeparationRecentItem(@"D:\work\shirt-back.svg", null));
                }

                Log($"recent files seeded: {sepMenuVm.RecentFiles.Count}");
            }

            var menuItem = FindMenuItem(shell.CurrentView as DependencyObject, openMenu)
                ?? throw new InvalidOperationException($"menu '{openMenu}' not found");
            menuItem.IsSubmenuOpen = true;
            Pump(1200);

            // قائمة فرعية (زي «ملفات أخيرة») بتترسم في Popup تاني — بنفتحها كمان عشان تتصوّر.
            var subMenu = MenuHeader(ValueOf(args, "--open-submenu") ?? string.Empty);
            if (!string.IsNullOrWhiteSpace(subMenu))
            {
                // عناصر القائمة الفرعية عايشة في Popup بشجرة بصرية منفصلة، فبناخدها من
                // Items نفسها بدل ما نلفّ على الشجرة البصرية.
                var subItem = menuItem.Items.OfType<System.Windows.Controls.MenuItem>()
                                  .FirstOrDefault(i => i.Header is string h
                                      && string.Equals(h, subMenu, StringComparison.Ordinal))
                              ?? FindMenuItem(menuItem, subMenu)
                              ?? throw new InvalidOperationException($"submenu '{subMenu}' not found under '{openMenu}'");
                subItem.IsSubmenuOpen = true;
                Pump(1200);
                Log($"submenu '{subMenu}' opened ({subItem.Items.Count} items)");
            }

            menuItem.UpdateLayout();
            Pump(600);
            var menuShot = ScreenCapture.CaptureScreenArea(0, 0, width, height);
            ScreenCapture.Save(menuShot, outFile);
            Log($"rendered open menu '{openMenu}' {menuShot.PixelWidth}x{menuShot.PixelHeight}");
            menuItem.IsSubmenuOpen = false;
            Pump(200);
            return 0;
        }

        // شريط العنوان مش ٣١px على كل ويندوز/DPI — بنقيسه من فرق ارتفاع النافذة عن ارتفاع
        // المحتوى بعد ما الليّوت يستقر، ونعيد ضبط ارتفاع النافذة على المقاس الصح.
        // من غير القياس ده اللقطة كانت بتطلع ١٠٦٩ بدل ١٠٨٠ والفوتر بيتقص ١١px.
        var chrome = ChromeHeight;
        if (!exactRender && window.Content is FrameworkElement measuredRoot && measuredRoot.ActualHeight > 0)
        {
            var measured = (int)Math.Round(window.ActualHeight - measuredRoot.ActualHeight);
            if (measured > 0 && measured <= 120)
            {
                chrome = measured;
                if (Math.Abs(window.ActualHeight - (height + chrome)) > 1)
                {
                    var forceHandle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
                    var forceScale = VisualTreeHelper.GetDpi(window).DpiScaleX;
                    SetWindowPos(forceHandle, IntPtr.Zero, 0, 0,
                        (int)Math.Round(width * forceScale), (int)Math.Round((height + chrome) * forceScale),
                        0x0004 | 0x0010);
                    Pump(300);
                }
            }
        }
        Log($"title bar {chrome}px — window {window.ActualWidth}x{window.ActualHeight}, "
            + $"content {height}px requested");
        Border? exactHost = null;

        BitmapSource Grab(out int contentPercent)
        {
            // حلقة التركيز (٣px بلون الأكسنت) حوالين أي زر واخد تركيز بتقرأ في اللقطة كعيب
            // في التصميم، وهي مش جزء من الشاشة. بنشيل تركيز الكيبورد قبل التصوير — اللقطة
            // بتبقى نفس اللي المستخدم شايفه وهو مش واقف على الزرار.
            System.Windows.Input.Keyboard.ClearFocus();
            Pump(80);

            // --scroll-top: الشاشات الطويلة بتفضل واقفة على موضع تمرير قديم، فاللقطة تطلع من نص
            // الصفحة. بنرجّع التمرير لأول الشاشة (التمرير الخارجي واللي جوه) قبل التصوير.
            if (args.Contains("--scroll-top") && shell.CurrentView is DependencyObject topRoot)
            {
                var scrollers = new List<System.Windows.Controls.ScrollViewer>();
                for (var node = topRoot; node is not null; node = VisualTreeHelper.GetParent(node))
                    if (node is System.Windows.Controls.ScrollViewer outer) scrollers.Add(outer);
                scrollers.AddRange(ScrollViewers(topRoot));

                foreach (var scroller in scrollers.Distinct())
                {
                    scroller.ScrollToVerticalOffset(0);
                    scroller.ScrollToHorizontalOffset(0);
                }

                (topRoot as FrameworkElement)?.UpdateLayout();
                Pump(250);
                Log($"scrolled to top ({scrollers.Count} scrollers)");
            }

            // قياس سلسلة الارتفاع اللي الشاشة بتاخدها فعليًا وقت اللقطة (٣ سطور في الـlog لكل شاشة).
            // الغرض: نفصل بين «الشاشة بتقص محتواها» و«الشل مدّي الشاشة ارتفاع أقل من النافذة» —
            // العَرَض واحد في الحالتين (محتوى بيقطع عند خط أفقي وفراغ بعده).
            // diag window= بيقيس النافذة الحية (اللي بتتقصّ على مقاس شاشة الرنر)، وdiag exact=
            // بيقيس حاوية الرسم نفسها اللي الصورة بتطلع منها — التاني هو اللي بيفسّر القص.
            DumpLayoutDiag(shell.CurrentView as DependencyObject, "window", window.ActualWidth, window.ActualHeight);

            if (exactRender && shellRoot is not null)
            {
                // بنلف الشل في حاوية بالمقاس المطلوب مرة واحدة بس (لقطات تبديل الوضع الليلي
                // بتستخدم نفس الحاوية)، فالـScrollViewer الداخلي بيتحسب على العرض الحقيقي.
                if (exactHost is null)
                {
                    var dataContext = shellRoot.DataContext;
                    // الاتجاه لازم يتحط صريح: الحاوية مفرّغة من النافذة، فمش بتورّث
                    // RightToLeft من الـWindow وبترسم LTR (شريط شمال + نص سليم).
                    // الخلفية مش جزء من الـvisual tree: لما المحتوى بيتفصل عن النافذة،
                    // الـWindow.Background مبيترسمش، فاللقطة بتطلع بشرايط سودا فوق وتحت
                    // وعنوان الصفحة بيبقى أسود على أسود. بننقل نفس الخلفية على الحاوية.
                    var background = window.Background
                                     ?? System.Windows.Application.Current?.TryFindResource("BackgroundBrush") as Brush;
                    exactHost = new Border
                    {
                        Width = width,
                        Height = height,
                        DataContext = dataContext,
                        FlowDirection = FlowDirection.RightToLeft,
                        Background = background
                    };
                    // الحاوية بتفضل مفرّغة من النافذة: لو حطّيناها جوه النافذة، الـlayout بتاعها
                    // بيرجّع ترتيبها لمقاس عميل النافذة الحقيقي (١٠٤٤×٧٨٨) بعد الـPump،
                    // فالرسم بيطلع صغير في ركن الإطار وفاضل سواد حواليه.
                    window.Content = null;
                    exactHost.Child = shellRoot;
                }

                var host = exactHost;
                host.Measure(new Size(width, height));
                host.Arrange(new Rect(0, 0, width, height));

                var actualW = (int)Math.Round(host.ActualWidth);
                var actualH = (int)Math.Round(host.ActualHeight);
                Log($"SIZE|exact|requested={width}x{height}|actual={actualW}x{actualH}|dpi={VisualTreeHelper.GetDpi(host).DpiScaleX:0.###}");
                if (Math.Abs(actualW - width) > 2 || Math.Abs(actualH - height) > 2)
                {
                    // الران يفشل بدل ما يطلع لقطة مضلّلة — الحكم على مقاس غلط أسوأ من مفيش لقطة.
                    throw new InvalidOperationException(
                        $"SIZE|mismatch|requested={width}x{height}|actual={actualW}x{actualH} — "
                        + "اللقطة مش بالمقاس المطلوب، فالحكم البصري عليها مش موثوق");
                }
                host.UpdateLayout();
                Pump(200);

                DumpLayoutDiag(shell.CurrentView as DependencyObject, "exact", width, height);

                var visual = new DrawingVisual();
                using (var context = visual.RenderOpen())
                {
                    var brush = new VisualBrush(host)
                    {
                        Stretch = Stretch.None,
                        AlignmentX = AlignmentX.Left,
                        AlignmentY = AlignmentY.Top,
                        ViewboxUnits = BrushMappingMode.Absolute,
                        Viewbox = new Rect(0, 0, width, height)
                    };
                    context.DrawRectangle(brush, null, new Rect(0, 0, width, height));
                }

                var bitmap = new RenderTargetBitmap((int)(width * RenderScale), (int)(height * RenderScale),
                    96 * RenderScale, 96 * RenderScale, PixelFormats.Pbgra32);
                bitmap.Render(visual);
                contentPercent = 100;

                // مفيش قلب خالص. لما الحاوية بتاخد RightToLeft صريح، الرسم بيطلع
                // بالاتجاه الصح من الأول؛ أي قلب بعد كده بيبقلب النص.
                return bitmap;
            }

            return ScreenCapture.Capture(window, chrome, out contentPercent);
        }

        var shot = Grab(out var contentPercent);
        Log($"captured {shot.PixelWidth}x{shot.PixelHeight} content {contentPercent}%");
        if (shot.PixelWidth != width || shot.PixelHeight != height)
        {
            // The desktop on the runner limits the window to the screen size. Keep the real capture and
            // report the size so the comparison is made against a reference scaled to the same size.
            Log($"WARNING capture is {shot.PixelWidth}x{shot.PixelHeight}, requested {width}x{height}");
        }

        if (contentPercent < 5)
        {
            throw new InvalidOperationException($"blank render: only {contentPercent}% of the capture is content");
        }

        ScreenCapture.Save(shot, outFile);
        Log($"rendered {screen}");

        if (args.Contains("--theme-switch"))
        {
            var folder = Path.GetDirectoryName(outFile);
            if (string.IsNullOrWhiteSpace(folder)) folder = ".";
            var baseName = Path.GetFileNameWithoutExtension(outFile);

            AllamErp.Wpf.Theme.ThemeService.Apply(true);
            Pump(700);
            var darkShot = Grab(out var darkPercent);
            ScreenCapture.Save(darkShot, Path.Combine(folder, baseName + "-dark.png"));
            Log($"theme switched to dark on the open screen ({darkPercent}% content)");

            AllamErp.Wpf.Theme.ThemeService.Apply(false);
            Pump(700);
            var backShot = Grab(out var backPercent);
            ScreenCapture.Save(backShot, Path.Combine(folder, baseName + "-light2.png"));
            Log($"theme switched back to light on the open screen ({backPercent}% content)");
        }

        if (!string.IsNullOrWhiteSpace(framesDir))
        {
            Directory.CreateDirectory(framesDir);
            for (var i = 0; i < 14; i++)
            {
                Pump(90);
                ScreenCapture.Save(ScreenCapture.Capture(window, ChromeHeight, out _), Path.Combine(framesDir, $"frame-{i:000}.png"));
            }

            shell.ShowScreen("Accounting");
            for (var i = 14; i < 22; i++)
            {
                Pump(90);
                ScreenCapture.Save(ScreenCapture.Capture(window, ChromeHeight, out _), Path.Combine(framesDir, $"frame-{i:000}.png"));
            }

            shell.ShowScreen("Dashboard");
            for (var i = 22; i < 40; i++)
            {
                Pump(90);
                ScreenCapture.Save(ScreenCapture.Capture(window, ChromeHeight, out _), Path.Combine(framesDir, $"frame-{i:000}.png"));
            }
        }

        // شريط فريمات للشاشة نفسها: بنخرج ونرجع للشاشة عشان حركة الدخول تتعاد،
        // وبعدين بنلتقط فريم كل ٤٠ms — الحركة ٢٦٠ms يعني ٦-٧ فريمات بتحكي القصة كلها.
        if (!string.IsNullOrWhiteSpace(stripDir))
        {
            Directory.CreateDirectory(stripDir);
            shell.ShowScreen("Accounting");
            Pump(500);
            shell.ShowScreen(screen);
            for (var i = 0; i < 12; i++)
            {
                Pump(40);
                ScreenCapture.Save(ScreenCapture.Capture(window, ChromeHeight, out _), Path.Combine(stripDir, $"strip-{i:00}.png"));
            }

            Log($"strip: {screen} -> {stripDir}");
        }

        window.Close();
        app.Shutdown(0);
        return 0;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

    // ٢.٠ للرسم الـoffscreen الافتراضي (لقطات v6 بتبقى ٣٨٤٠×٢١٦٠). بيتحول لـ١.٠ لما
    // بنرسم offscreen كبديل للنافذة اللي مقدرتش توصل المقاس، عشان اللقطة تفضل
    // ١٩٢٠×١٠٨٠ زي ما الـworkflows التانية متوقعة.
    private static double RenderScale = 2.0;

    private const int ChromeHeight = 31;

    /// <summary>بيحدد أول صف في أول جدول على الشاشة — عشان اللقطة توري التحديد شغال.</summary>
    private static System.Windows.Controls.MenuItem? FindMenuItem(DependencyObject? root, string header)
    {
        if (root is null) return null;
        if (root is System.Windows.Controls.MenuItem item
            && item.Header is string text
            && string.Equals(text, header, StringComparison.Ordinal))
        {
            return item;
        }

        var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var found = FindMenuItem(System.Windows.Media.VisualTreeHelper.GetChild(root, i), header);
            if (found is not null) return found;
        }

        return null;
    }

    /// <summary>بيضغط زر بالاسم الظاهر (AutomationProperties.Name / AutomationId / نص الزر).</summary>
    private static bool ClickButton(DependencyObject? root, string name)
    {
        if (root is null) return false;

        if (root is System.Windows.Controls.Primitives.ButtonBase button && MatchesButton(button, name))
        {
            if (button.Command is not null && button.Command.CanExecute(button.CommandParameter))
                button.Command.Execute(button.CommandParameter);
            else
                button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            return true;
        }

        var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
            if (ClickButton(System.Windows.Media.VisualTreeHelper.GetChild(root, i), name)) return true;

        return false;
    }

    private static bool MatchesButton(FrameworkElement element, string name)
    {
        var wanted = NormalizeLabel(name);
        if (wanted.Length == 0) return false;

        if (NormalizeLabel(System.Windows.Automation.AutomationProperties.GetName(element)) == wanted) return true;
        if (NormalizeLabel(System.Windows.Automation.AutomationProperties.GetAutomationId(element)) == wanted) return true;
        if (element.ToolTip is string tip && NormalizeLabel(tip) == wanted) return true;

        if (element is System.Windows.Controls.ContentControl content)
        {
            if (content.Content is string text && NormalizeLabel(text) == wanted) return true;
            // الزر اللي جواه أيقونة + نص: الـContent بيبقى StackPanel مش string.
            if (content.Content is DependencyObject visual && NormalizeLabel(TextOf(visual)) == wanted) return true;
        }

        return false;
    }

    /// <summary>مسافات ونصف-مسافة و«ال» الزايدة بتفرق في المقارنة، فبنوحّدها.</summary>
    private static string NormalizeLabel(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : new string(value.Where(c => !char.IsWhiteSpace(c) && c != '\u200f' && c != '\u200e').ToArray());

    /// <summary>كل النصوص اللي جوه عنصر (TextBlock) متجمّعة — للزراير المركّبة.</summary>
    private static string TextOf(DependencyObject root)
    {
        var text = new System.Text.StringBuilder();
        void Walk(DependencyObject node)
        {
            if (node is TextBlock block) text.Append(block.Text);
            var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(node);
            for (var i = 0; i < count; i++) Walk(System.Windows.Media.VisualTreeHelper.GetChild(node, i));
        }
        Walk(root);
        return text.ToString();
    }

    private static void SelectFirstRow(DependencyObject? root)
    {
        if (root is null) return;
        if (root is System.Windows.Controls.DataGrid grid)
        {
            if (grid.Items.Count == 0) return;
            grid.SelectedIndex = 0;
            grid.ScrollIntoView(grid.Items[0]);
            grid.Focus();
            return;
        }

        var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
            SelectFirstRow(System.Windows.Media.VisualTreeHelper.GetChild(root, i));
    }

    /// <summary>بيدّي الفوكس لمربع البحث في الهيدر.</summary>
    private static void FocusSearch(DependencyObject? root)
    {
        if (root is null) return;
        if (root is System.Windows.Controls.TextBox box && box.IsVisible && box.ActualWidth > 40)
        {
            box.Focus();
            System.Windows.Input.Keyboard.Focus(box);
            box.CaretIndex = box.Text?.Length ?? 0;
            return;
        }

        var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
            FocusSearch(System.Windows.Media.VisualTreeHelper.GetChild(root, i));
    }

    private static System.Windows.Controls.ContentControl? FindContentControl(DependencyObject root)
    {
        if (root is System.Windows.Controls.ContentControl control && control.Content is not null) return control;
        var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var found = FindContentControl(System.Windows.Media.VisualTreeHelper.GetChild(root, i));
            if (found is not null) return found;
        }

        return null;
    }

    private static void Pump(int milliseconds)
    {
        var frame = new System.Windows.Threading.DispatcherFrame();
        var timer = new System.Windows.Threading.DispatcherTimer(
            TimeSpan.FromMilliseconds(milliseconds),
            System.Windows.Threading.DispatcherPriority.Background,
            (_, _) => frame.Continue = false,
            System.Windows.Threading.Dispatcher.CurrentDispatcher);
        timer.Start();
        System.Windows.Threading.Dispatcher.PushFrame(frame);
        timer.Stop();
    }

    /// <summary>لقطة بعد ما الشاشة تستقر: مفيش تحميل شغّال، وبعدها لقطتين متتاليتين متطابقتين.</summary>
    private static BitmapSource CaptureWhenStable(ShellViewModel shell, Window window, string tag)
    {
        const int settleMs = 300;
        const int maxWaitMs = 20000;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        WaitUntilScreenReady(shell, maxWaitMs);
        var previous = ScreenCapture.Capture(window, ChromeHeight, out _);
        while (watch.ElapsedMilliseconds < maxWaitMs)
        {
            Pump(settleMs);
            var current = ScreenCapture.Capture(window, ChromeHeight, out _);
            if (SamePixels(previous, current))
            {
                Log($"stable[{tag}]: settled after {watch.ElapsedMilliseconds}ms");
                return current;
            }

            previous = current;
        }

        // شاشة فيها حركة مستمرة (نبض/لمعان) عمرها ما بتستقر؛ بناخد آخر لقطة وبنقولها في السجل
        // بدل ما نعلّق التشغيل كله.
        Log($"stable[{tag}]: لم تستقر خلال {maxWaitMs}ms — بناخد آخر لقطة");
        return previous;
    }

    /// <summary>
    /// بيستنى لحد ما الشاشة تخلص تحميل/تحديث. «الإطار الثابت» لوحده مش كفاية: ستارة التحديث
    /// (StaleVeilBrush على ShowRefreshing) وستارة أول تحميل (ShowSkeleton) ثابتة على الشاشة،
    /// فالأداة بتفتكر الشاشة استقرت وهي لسه بتحمّل — والمقارنة بعد كده بتقيس البيانات مش الحركة.
    /// بالانعكاس على DataContext الشاشة، من غير أي اعتماد على كود الشاشات.
    /// </summary>
    private static string _lastReadyNote = "not-called";

    private static void WaitUntilScreenReady(ShellViewModel shell, int maxWaitMs)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < maxWaitMs)
        {
            if (!IsScreenBusy(shell))
            {
                _lastReadyNote = $"waited={watch.ElapsedMilliseconds}ms {DescribeScreen(shell)}";
                return;
            }

            Pump(200);
        }

        _lastReadyNote = $"timeout={watch.ElapsedMilliseconds}ms {DescribeScreen(shell)}";
        Log($"ready: لسه بيحمّل بعد {maxWaitMs}ms — بنكمّل باللقطة اللي عندنا");
    }

    /// <summary>حالة الشاشة الحالية كنص — بيتكتب جنب اللقطات عشان التشغيل يشرح نفسه من غير لوج.</summary>
    private static string DescribeScreen(ShellViewModel shell)
    {
        var view = shell.CurrentView;
        var dataContext = view switch
        {
            FrameworkElement element => element.DataContext,
            null => null,
            var other => other
        };

        if (dataContext is null) return "dc=none";

        var values = new List<string>();
        foreach (var name in new[] { "ShowSkeleton", "ShowRefreshing", "IsLoading" })
        {
            var property = dataContext.GetType().GetProperty(
                name,
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
            if (property is null || property.PropertyType != typeof(bool)) continue;
            values.Add($"{name}={property.GetValue(dataContext)}");
        }

        return $"dc={dataContext.GetType().Name} view={view?.GetType().Name} {string.Join(' ', values)}";
    }

    /// <summary>
    /// عدد الصفوف المربوطة فعليًا في الشاشة الحالية: بيلف على خصائص الـDataContext اللي نوعها
    /// IEnumerable (غير string) ويجمع Count. ده اللي بيقول إن الجدول اتملى — مش IsLoading.
    /// </summary>
    private static int CountBoundRows(ShellViewModel shell)
    {
        var dataContext = shell.CurrentView switch
        {
            FrameworkElement element => element.DataContext,
            null => null,
            var view => view
        };
        if (dataContext is null) return 0;

        var total = 0;
        foreach (var property in dataContext.GetType().GetProperties(
                     System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
        {
            if (!property.CanRead || property.GetIndexParameters().Length > 0) continue;
            if (property.PropertyType == typeof(string)) continue;
            if (!typeof(System.Collections.IEnumerable).IsAssignableFrom(property.PropertyType)) continue;
            try
            {
                if (property.GetValue(dataContext) is System.Collections.ICollection collection) total += collection.Count;
            }
            catch
            {
                // خاصية بترمي أثناء التحميل مش سبب لوقف القياس
            }
        }
        return total;
    }

    private static bool IsScreenBusy(ShellViewModel shell)
    {
        // CurrentView هو الشاشة الحالية زي ما الشل شايفها — مش محتاجين ندوّر على ScreenHost
        // في الشجرة (وده مش مضمون في وضع --exact-render).
        var dataContext = shell.CurrentView switch
        {
            FrameworkElement element => element.DataContext,
            null => null,
            var view => view
        };
        if (dataContext is null) return false;

        // IsLoading لازم يكون معاهم: الستارة البصرية بتتأخر ١٨٠ مللي (VisualDelayMs) قبل ما
        // ShowSkeleton/ShowRefreshing يبقوا true، فالفحص في أول لحظة بيشوفهم false ويعدّي —
        // وبعد ٣٠٠ مللي الستارة تكون ظهرت واللقطة بتاخدها. IsLoading بيبقى true من أول لحظة.
        foreach (var name in new[] { "IsLoading", "ShowSkeleton", "ShowRefreshing" })
        {
            var property = dataContext.GetType().GetProperty(
                name,
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
            if (property is null || property.PropertyType != typeof(bool)) continue;
            if (property.GetValue(dataContext) is true) return true;
        }

        return false;
    }

    private static bool SamePixels(BitmapSource a, BitmapSource b)
    {
        if (a.PixelWidth != b.PixelWidth || a.PixelHeight != b.PixelHeight) return false;
        var stride = a.PixelWidth * ((a.Format.BitsPerPixel + 7) / 8);
        var left = new byte[stride * a.PixelHeight];
        var right = new byte[stride * b.PixelHeight];
        a.CopyPixels(left, stride, 0);
        b.CopyPixels(right, stride, 0);
        return left.AsSpan().SequenceEqual(right);
    }

    private static void Save(FrameworkElement element, string path)
    {
        element.UpdateLayout();
        var w = element.ActualWidth;
        var h = element.ActualHeight;

        // Offscreen rendering of an RTL tree comes out mirrored: the layout mirror is applied
        // but the compensating transform that the screen path uses is not. Flip it back.
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            context.PushTransform(new ScaleTransform(-1, 1, w / 2, 0));
            context.DrawRectangle(new VisualBrush(element) { Stretch = Stretch.Fill }, null, new Rect(0, 0, w, h));
            context.Pop();
        }

        var bitmap = new RenderTargetBitmap((int)Math.Round(w * RenderScale), (int)Math.Round(h * RenderScale),
            96 * RenderScale, 96 * RenderScale, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        if (bitmap.PixelWidth != (int)Math.Round(w * RenderScale) || bitmap.PixelHeight != (int)Math.Round(h * RenderScale))
        {
            throw new InvalidOperationException($"render size {bitmap.PixelWidth}x{bitmap.PixelHeight}");
        }

        Write(bitmap, path);
        DumpText(element, path);
    }

    private static void SaveThroughBrush(FrameworkElement element, string path)
    {
        element.UpdateLayout();
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            var brush = new VisualBrush(element) { Stretch = Stretch.Fill };
            context.DrawRectangle(brush, null, new Rect(0, 0, element.ActualWidth, element.ActualHeight));
        }

        var bitmap = new RenderTargetBitmap(
            (int)Math.Round(element.ActualWidth * RenderScale),
            (int)Math.Round(element.ActualHeight * RenderScale),
            96 * RenderScale, 96 * RenderScale, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        Write(bitmap, path);
        DumpText(element, path);
    }

    /// <summary>تصميم نموذجي بألوان مسطحة (مفيش تدرّج) عشان الفصل يطلع قنوات ومعاينات.</summary>    /// <summary>كل الـScrollViewer جوه الشجرة البصرية (عشان ننزل لترتيب البرس في اللقطة).</summary>
    /// <summary>أقرب ScrollViewer فوق العنصر — عشان ننزّل الرافعة عليه بالظبط.</summary>
    private static System.Windows.Controls.ScrollViewer? AncestorScrollViewer(DependencyObject element)
    {
        var current = System.Windows.Media.VisualTreeHelper.GetParent(element);
        while (current is not null)
        {
            if (current is System.Windows.Controls.ScrollViewer scroll) return scroll;
            current = System.Windows.Media.VisualTreeHelper.GetParent(current);
        }
        return null;
    }

    /// <summary>الخصائص اللي بنقدر ندوّر على عنصر مربوط بيها (تشيك بوكس/كومبو/خانة نص).</summary>
    private static readonly System.Windows.DependencyProperty[] BoundProperties =
    {
        System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty,
        System.Windows.Controls.ComboBox.SelectedItemProperty,
        System.Windows.Controls.TextBox.TextProperty,
        System.Windows.Controls.TextBlock.TextProperty,
    };

    /// <summary>أول عنصر مربوط بخاصية معيّنة — عشان ننزل لعنصر في الشاشة قبل اللقطة.</summary>
    private static FrameworkElement? FindBound(DependencyObject root, string path)
    {
        var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is FrameworkElement element)
            {
                foreach (var property in BoundProperties)
                {
                    if (System.Windows.Data.BindingOperations.GetBinding(element, property)?.Path?.Path == path)
                    {
                        return element;
                    }
                }
            }

            var nested = FindBound(child, path);
            if (nested is not null) return nested;
        }
        return null;
    }

    private static IEnumerable<ScrollViewer> ScrollViewers(DependencyObject root)
    {
        var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is ScrollViewer scroll) yield return scroll;
            foreach (var nested in ScrollViewers(child)) yield return nested;
        }
    }

    private static RenderTargetBitmap Render(FrameworkElement element, Visual visual)
    {
        var pixelWidth = (int)Math.Round(element.ActualWidth * RenderScale);
        var pixelHeight = (int)Math.Round(element.ActualHeight * RenderScale);
        var bitmap = new RenderTargetBitmap(pixelWidth, pixelHeight, 96 * RenderScale, 96 * RenderScale, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        if (bitmap.PixelWidth != pixelWidth || bitmap.PixelHeight != pixelHeight)
        {
            throw new InvalidOperationException($"render size {bitmap.PixelWidth}x{bitmap.PixelHeight} != {pixelWidth}x{pixelHeight}");
        }

        return bitmap;
    }

    private static void Write(RenderTargetBitmap bitmap, string path)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    /// <summary>
    /// تفريغ نصي لكل TextBlock في الشجرة البصرية، جنب اللقطة بنفس الاسم (‎.text.txt‎).
    /// بيحلّ سؤال «الشكل ده جاي من الفورماتير ولا من الخط؟»: بيطلع الحرف بالظبط —
    /// فاصلة عادية (,) مقابل عربية (٬/٫) مقابل مسافة غير فاصلة (U+00A0) — ومعاه اسم الخط وحجمه،
    /// عشان أي رقم بيتعرض بشكل غريب يبقى له دليل نصي مش تخمين من صورة.
    /// المحارف اللي مش بتترسم بتتكتب \uXXXX عشان تبان في الملف.
    /// </summary>
    private static void DumpText(FrameworkElement root, string path)
    {
        try
        {
            var lines = new List<string>();
            Walk(root);
            File.WriteAllLines(Path.ChangeExtension(path, ".text.txt"), lines, System.Text.Encoding.UTF8);

            void Walk(DependencyObject node)
            {
                var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(node);
                for (var i = 0; i < count; i++)
                {
                    var child = System.Windows.Media.VisualTreeHelper.GetChild(node, i);
                    if (child is TextBlock block)
                    {
                        var text = TextOfBlock(block);
                        if (!string.IsNullOrWhiteSpace(text))
                        {
                            var x = 0d;
                            var y = 0d;
                            try
                            {
                                var point = block.TransformToAncestor(root).Transform(new System.Windows.Point(0, 0));
                                x = point.X;
                                y = point.Y;
                            }
                            catch (InvalidOperationException)
                            {
                                // مش جوه الشجرة اللي بترسم — الإحداثيات تفضل صفر، والنص أهم.
                            }

                            lines.Add($"{x:0},{y:0}\t{block.FontFamily.Source}\t{block.FontSize:0.#}\t{Visible(text)}");
                        }
                    }

                    Walk(child);
                }
            }
        }
        catch (Exception ex)
        {
            Log($"text dump failed: {ex.Message}");
        }
    }

    /// <summary>نص الـTextBlock سواء كان Text مباشر أو Runs جوّاه (كارت «المقدر/الفعلي» بيستخدم Runs).</summary>
    private static string TextOfBlock(TextBlock block)
    {
        if (!string.IsNullOrEmpty(block.Text)) return block.Text;
        if (block.Inlines.Count == 0) return string.Empty;

        var builder = new System.Text.StringBuilder();
        foreach (var inline in block.Inlines)
        {
            if (inline is System.Windows.Documents.Run run) builder.Append(run.Text);
        }

        return builder.ToString();
    }

    /// <summary>محارف الاتجاه والفاصلة العربية والمسافة غير الفاصلة بتتكتب \uXXXX — هي اللي بتخفي العيب.</summary>
    private static string Visible(string text)
    {
        var builder = new System.Text.StringBuilder(text.Length + 8);
        foreach (var ch in text)
        {
            var hidden = ch < ' '
                || ch == '\u00A0'
                || (ch >= '\u2000' && ch <= '\u206F')
                || ch == '\uFEFF'
                || ch == '\u060C' || ch == '\u061B' || ch == '\u061F'
                || ch == '\u066B' || ch == '\u066C' || ch == '\u06D4';

            if (hidden) builder.Append("\\u").Append(((int)ch).ToString("X4"));
            else builder.Append(ch);
        }

        return builder.ToString();
    }

    /// <summary>Demo rows so a rendered screen shows realistic numbers. Snapshot database only.</summary>
    private static async Task SeedDemoAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (await db.ProductionOrders.AnyAsync()) return;

        // البذر بيتصرّف كمدير النظام: مسارات البرنامج الحقيقية (تحصيل، ترحيل مخزون) بتتحقق من
        // الصلاحيات، ومن غير الجلسة دي بترجع «لا تملك صلاحية» والبذر يبان كأنه ناقص.
        var seedUser = scope.ServiceProvider.GetRequiredService<ICurrentUser>();
        seedUser.SignIn(new SessionUser
        {
            UserId = 1,
            UserName = "admin",
            FullName = "مدير النظام",
            RoleName = "مدير النظام",
            CanViewCost = true,
            Permissions = Modules.All.ToDictionary(m => m, _ => new ModulePermission(true, true, true, true))
        });

        var demoCustomers = new[]
        {
            "شركة النيل للملابس", "مصنع الشروق للملابس", "مصنع الدلتا للطباعة", "مؤسسة الرياض للتجارة"
        };

        var demoPhones = new[] { "01001234567", "01123456789", "01234567890", "01555667788" };
        var demoAddresses = new[] { "طنطا - شارع البحر", "المحلة الكبرى - شبرا", "المنصورة - شارع الجيش", "الزقازيق - شارع المديرية" };
        // صف صف بالكود: لو نص العملاء موجودين، الناقص بس هو اللي بيتضاف.
        var customers = new List<Customer>();
        for (var i = 0; i < demoCustomers.Length; i++)
        {
            var code = $"DEMO-{i + 1:000}";
            var row = await db.Customers.FirstOrDefaultAsync(c => c.Code == code);
            if (row is null)
            {
                row = new Customer
                {
                    Code = code,
                    Name = demoCustomers[i],
                    Phone = demoPhones[i % demoPhones.Length],
                    Address = demoAddresses[i % demoAddresses.Length]
                };
                db.Customers.Add(row);
                await db.SaveChangesAsync();
            }
            customers.Add(row);
        }

        var today = DateOnly.FromDateTime(DateTime.Today);
        var orders = new[]
        {
            new ProductionOrder { OrderNumber = "OP-1042", ProductName = "تيشيرت قطن — أبيض", CustomerId = customers[0].Id, Department = "printing", Status = "in_progress", OrderDate = today.AddDays(-9), DueDate = today.AddDays(-3), Qty = 500, SalePrice = 120m },
            new ProductionOrder { OrderNumber = "OP-1045", ProductName = "تيشيرت قطن — أسود", CustomerId = customers[0].Id, Department = "sewing", Status = "in_progress", OrderDate = today.AddDays(-6), DueDate = today.AddDays(3), Qty = 1200, SalePrice = 95m },
            new ProductionOrder { OrderNumber = "OP-1049", ProductName = "هودي قطن — رمادي", CustomerId = customers[1].Id, Department = "printing", Status = "paused", OrderDate = today.AddDays(-5), DueDate = today.AddDays(6), Qty = 300, SalePrice = 150m },
            new ProductionOrder { OrderNumber = "OP-1050", ProductName = "تيشيرت بولو — كحلي", CustomerId = customers[2].Id, Department = "sewing", Status = "in_progress", OrderDate = today.AddDays(-4), DueDate = today.AddDays(8), Qty = 750, SalePrice = 110m },
            new ProductionOrder { OrderNumber = "OP-1052", ProductName = "تيشيرت قطن — أبيض", CustomerId = customers[0].Id, Department = "printing", Status = "in_progress", OrderDate = today.AddDays(-2), DueDate = today.AddDays(13), Qty = 2000, SalePrice = 130m },
            new ProductionOrder { OrderNumber = "OP-1043", ProductName = "هودي قطن — كحلي", CustomerId = customers[1].Id, Department = "sewing", Status = "in_progress", OrderDate = today.AddDays(-11), DueDate = today.AddDays(1), Qty = 450, SalePrice = 165m },
            new ProductionOrder { OrderNumber = "OP-1044", ProductName = "تيشيرت قطن — أبيض", CustomerId = customers[1].Id, Department = "printing", Status = "in_progress", OrderDate = today.AddDays(-10), DueDate = today.AddDays(1), Qty = 1000, SalePrice = 105m },
            new ProductionOrder { OrderNumber = "OP-1046", ProductName = "بنطلون جينز — أزرق", CustomerId = customers[2].Id, Department = "sewing", Status = "in_progress", OrderDate = today.AddDays(-8), DueDate = today.AddDays(2), Qty = 350, SalePrice = 240m },
            new ProductionOrder { OrderNumber = "OP-1048", ProductName = "تيشيرت قطن — رمادي", CustomerId = customers[3].Id, Department = "printing", Status = "in_progress", OrderDate = today.AddDays(-7), DueDate = today.AddDays(4), Qty = 600, SalePrice = 118m },
            new ProductionOrder { OrderNumber = "OP-1053", ProductName = "هودي قطن — أسود", CustomerId = customers[2].Id, Department = "sewing", Status = "in_progress", OrderDate = today.AddDays(-3), DueDate = today.AddDays(9), Qty = 400, SalePrice = 190m },
            new ProductionOrder { OrderNumber = "OP-1054", ProductName = "تيشيرت قطن — أبيض", CustomerId = customers[0].Id, Department = "printing", Status = "in_progress", OrderDate = today.AddDays(-1), DueDate = today.AddDays(5), Qty = 900, SalePrice = 112m }
        };
        db.ProductionOrders.AddRange(orders);
        await db.SaveChangesAsync();

        // Progress rows so the production board shows orders standing at different stages.
        var stageList = await db.ProductionStages.OrderBy(s => s.SortOrder).ToListAsync();
        var stageTargets = new[] { 2, 1, 3, 0, stageList.Count, 1, 2, 0, 1, 4, 0, 2 };
        var stageFractions = new[] { 0.40m, 0.60m, 0.35m, 0.00m, 1.00m, 0.75m, 0.50m, 0.25m, 0.65m, 0.80m, 0.15m, 0.45m };
        for (var i = 0; i < orders.Length; i++)
        {
            var order = orders[i];
            var target = Math.Min(stageTargets[i % stageTargets.Length], stageList.Count);
            var fraction = stageFractions[i % stageFractions.Length];
            for (var s = 0; s < stageList.Count; s++)
            {
                var completed = s < target ? order.Qty : s == target ? (int)(order.Qty * fraction) : 0;
                db.OrderStageProgress.Add(new OrderStageProgress
                {
                    ProductionOrderId = order.Id,
                    StageId = stageList[s].Id,
                    QtyCompleted = completed,
                    Status = s < target ? "done" : s == target ? "in_progress" : "pending",
                    StartDate = s <= target ? today.AddDays(-(target - s) - 1) : null
                });
            }
        }
        await db.SaveChangesAsync();

        // قسم الخياطة: كل أمر بيتحسب بمحرك القسم نفسه (CMT — قماش العميل مستبعد)،
        // وبنوده ومصنعية مراحله بتتخزّن زي ما شاشة القسم بتحفظها، عشان اللقطة توري حساب حقيقي.
        var sewingStages = stageList.Take(3).ToList();
        var sewingFees = new[] { 5m, 12m, 7m };
        var sewingWages = new[] { 3.5m, 8m, 5m };
        var sewingMinutes = new[] { 1.2m, 6.5m, 3m };
        foreach (var order in orders.Where(o => o.Department == "sewing"))
        {
            var inputs = sewingStages.Select((stage, index) => new AllamErp.Domain.Calculators.SewingStageInput(
                stage.Name, order.Qty, sewingFees[index], sewingWages[index], sewingMinutes[index])).ToList();
            var costing = AllamErp.Domain.Calculators.SewingCosting.Compute(
                new AllamErp.Domain.Calculators.SewingCostingInput(
                    AllamErp.Domain.Entities.OperationMode.CmtForOthers, order.Qty, 0m, 22m, true, 3m,
                    45m, 240m, 0m, 0m, inputs));

            order.Mode = AllamErp.Domain.Entities.OperationMode.CmtForOthers;
            order.MachineOwned = true;
            order.WastePercent = 3m;
            order.TargetMarginPct = 22m;
            order.SalePrice = costing.UnitRevenue;
            order.EstimatedCost = costing.TotalCost;
            order.Profit = costing.Profit;
            // العمود المخزّن على الكيان لسه decimal (مش nullable) — بند منفصل محتاج migration.
            // بنكتبه بس لما النسبة تكون معروفة، بدل ما نحط صفر مكدوب.
            if (costing.MarginPct is { } snapshotMargin) order.MarginPct = snapshotMargin;

            foreach (var line in costing.Lines)
            {
                db.OrderCostLines.Add(new OrderCostLine
                {
                    ProductionOrderId = order.Id,
                    Category = line.Category,
                    Description = line.Description,
                    Qty = line.Qty,
                    Estimated = line.Amount
                });
            }

            foreach (var stage in inputs)
            {
                db.OrderComponents.Add(new OrderComponent
                {
                    ProductionOrderId = order.Id,
                    Kind = "sewing_fee",
                    Description = stage.StageName,
                    Qty = stage.Qty,
                    Unit = "قطعة",
                    UnitCost = stage.FeePerPiece,
                    Cost = Math.Round(stage.Qty * stage.FeePerPiece, 4),
                    SourceType = "manual",
                    CreatedAt = DateTime.Now
                });
                db.OrderComponents.Add(new OrderComponent
                {
                    ProductionOrderId = order.Id,
                    Kind = "sewing_time",
                    Description = stage.StageName,
                    Qty = Math.Round(stage.Qty * stage.MinutesPerPiece, 3),
                    Unit = "دقيقة",
                    UnitCost = stage.MinutesPerPiece,
                    Cost = 0m,
                    SourceType = "manual",
                    CreatedAt = DateTime.Now
                });
            }
        }
        await db.SaveChangesAsync();

        var production = new[] { 180, 610, 460, 520, 380, 410, 320 };
        for (var i = 0; i < production.Length; i++)
        {
            db.ProductionLogs.Add(new ProductionLog
            {
                ProductionOrderId = orders[i % orders.Length].Id,
                WorkDate = today.AddDays(-(production.Length - 1 - i)),
                QtyGood = production[i]
            });
        }

        // تكاليف واقعية لأوامر الخياطة: صرف خامات + أجور بالقطعة لكل مرحلة + هالك،
        // عشان شاشة التقرير المالي تطلع هامش منطقي مش ٩٩٪.
        var ratePerStage = new Dictionary<int, decimal>();
        for (var s = 0; s < stageList.Count; s++) ratePerStage[stageList[s].Id] = 4.5m + (s * 0.75m);

        foreach (var order in orders)
        {
            db.MaterialIssues.Add(new MaterialIssue
            {
                IssueNumber = "MI-" + order.OrderNumber,
                ProductionOrderId = order.Id,
                IssueDate = today.AddDays(-5),
                Status = "posted",
                PostedAt = DateTime.Now.AddDays(-5),
                CreatedAt = DateTime.Now.AddDays(-5),
                Lines = new List<MaterialIssueLine>
                {
                    new() { ItemId = 1, Qty = order.Qty * 1.1m, UnitCost = 34m, TotalCost = Math.Round(order.Qty * 1.1m * 34m, 2) }
                }
            });
        }

        var wasteRows = new[] { 6, 9, 4, 7, 12, 5, 8 };
        for (var i = 0; i < wasteRows.Length; i++)
        {
            var order = orders[i % orders.Length];
            db.WasteLogs.Add(new WasteLog
            {
                ProductionOrderId = order.Id,
                StageId = stageList[i % stageList.Count].Id,
                WorkDate = today.AddDays(-(wasteRows.Length - i)),
                Qty = wasteRows[i],
                Reason = "عيب خامة",
                CostValue = Math.Round(wasteRows[i] * 34m, 2)
            });
        }

        // توزيع السطور على المراحل والعمال عشان التحليلات تبقى ذات معنى
        var logIndex = 0;
        foreach (var log in db.ProductionLogs.Local)
        {
            log.StageId = stageList[logIndex % stageList.Count].Id;
            log.PieceRate = ratePerStage.TryGetValue(log.StageId.Value, out var rate) ? rate : 4.5m;
            log.Wage = Math.Round(log.QtyGood * log.PieceRate, 2);
            log.QtyDefect = logIndex % 3 == 0 ? 6 + logIndex : 0;
            logIndex++;
        }

        // توزيع المخزون التجريبي على مخازن الأقسام زي الواقع: قماش للخياطة، حبر وشبلونة للسلك،
        // فيلم لـDTF، وتام الصنع لمخزن التام. الأول كان بيرمي كل حاجة في أول مخزن بالترتيب،
        // فالشجرة كانت بتطلع المركزي مليان والفروع صفر.
        var warehouseByKind = await db.Warehouses.Where(x => !x.IsDeleted)
            .GroupBy(x => x.Kind)
            .Select(g => new { Kind = g.Key, Id = g.Min(x => x.Id) })
            .ToDictionaryAsync(x => x.Kind, x => x.Id);
        var warehouseId = await db.Warehouses.Where(x => !x.IsDeleted).Select(x => x.Id).FirstOrDefaultAsync();
        int WarehouseFor(string sku) => sku switch
        {
            _ when sku.StartsWith("FG-", StringComparison.Ordinal) => warehouseByKind.TryGetValue(WarehouseKinds.Finished, out var fin) ? fin : warehouseId,
            "RM-014" or "RM-031" or "RM-063" => warehouseByKind.TryGetValue(WarehouseKinds.Printing, out var pr) ? pr : warehouseId,
            "RM-045" => warehouseByKind.TryGetValue(WarehouseKinds.Dtf, out var dtf) ? dtf : warehouseId,
            _ => warehouseByKind.TryGetValue(WarehouseKinds.Garment, out var gar) ? gar : warehouseId
        };
        // سعر بيع الصنف هو المصدر: الفواتير بتبيعه بالسعر ده، والهامش بيتحسب منه.
        // قبل كده كان SalePrice = التكلفة × ١٫٦ (١٤٧٫٢ للتيشيرت) والفواتير بتبيعه ٢٣١ — رقمين لنفس الصنف.
        const decimal demoUnitPrice = 231m;
        // سعر لكل صنف تام من تكلفته بهامش مختلف. سعر واحد للكل (٢٣١) كان بيخلّي كل تقارير
        // الربحية تطلع نفس الهامش ٦٠٫١٧٪ — صح حسابيًا وغلط واقعيًا، وبيخفي أي عيب في التكلفة.
        var fgPrices = new Dictionary<string, decimal>(StringComparer.Ordinal)
        {
            ["FG-101"] = 231m,   // تكلفة ٩٢  → هامش ٦٠٪
            ["FG-102"] = 252m,   // تكلفة ٩٢  → هامش ٦٣٪
            ["FG-118"] = 470m,   // تكلفة ٢٨٥ → هامش ٣٩٪
            ["FG-125"] = 720m    // تكلفة ٤١٠ → هامش ٤٣٪
        };
        var items = new[]
        {
            ("RM-001", "قماش سنجل جيرسيه أبيض 180 جم", 68.5m, 400m, 10495m, "متر"),
            ("RM-014", "حبر بلاستيسول أبيض", 210m, 20m, 12m, "كجم"),
            ("RM-022", "قماش قطن 160 جرام", 52m, 200m, 3600m, "متر"),
            ("RM-031", "حبر بلاستيسول أسود", 195m, 30m, 46m, "كجم"),
            ("RM-045", "ورق ترانسفير DTF", 1850m, 6m, 4m, "رول"),
            ("RM-058", "خيط تطريز بوليستر", 24m, 100m, 210m, "بكرة"),
            ("RM-063", "شبلونة حرير 62 شبكة", 145m, 5m, 0m, "لتر"),
            ("RM-080", "قماش بوليستر رمادي", 44m, 300m, 2150m, "متر"),
            ("FG-101", "تيشيرت قطن — أبيض", 92m, 200m, 820m, "قطعة"),
            ("FG-102", "تيشيرت قطن — أسود", 92m, 200m, 640m, "قطعة"),
            ("FG-118", "هودي قطن — رمادي", 285m, 100m, 145m, "قطعة"),
            ("FG-125", "بنطلون جينز أزرق", 410m, 120m, 96m, "قطعة")
        };
        // الأرصدة الافتتاحية بتتجمّع الأول وبتترحّل بعد اللوب من المسار الحقيقي
        // (كمية + حركة + قيد)، عشان قيمة المخزون في الشاشات تساوي رصيد حساب المخزون.
        var openingLines = new List<OpeningStockLine>();
        foreach (var (sku, name, cost, minQty, qty, unit) in items)
        {
            var item = await db.Items.FirstOrDefaultAsync(x => x.Sku == sku);
            if (item is null)
            {
                // الأصناف التامة بتتباع بسعر الفواتير، والخامات بسعرها التجاري.
                item = new Item
                {
                    Sku = sku,
                    Name = name,
                    AvgCost = cost,
                    MinQty = minQty,
                    BaseUnit = unit,
                    SalePrice = fgPrices.TryGetValue(sku, out var fgPrice) ? fgPrice : Math.Round(cost * 1.6m, 2)
                };
                db.Items.Add(item);
                await db.SaveChangesAsync();
            }
            else if (fgPrices.TryGetValue(sku, out var targetPrice) && item.SalePrice != targetPrice)
            {
                // قاعدة قديمة اتعملت بسعر التكلفة × ١٫٦ — بنرفع سعرها لسعر الصنف.
                item.SalePrice = targetPrice;
                await db.SaveChangesAsync();
            }

            var targetWarehouseId = WarehouseFor(sku);
            if (qty <= 0m)
            {
                // سطر بكمية صفر بيرجّع فشل للترحيل كله (الحارس بيرفض الكمية)، فكان الرصيد
                // الافتتاحي ما بيتزرعش خالص: مفيش مخزون، مفيش قيد، والقيمة الدفترية تطلع ٠.
                // الصنف اللي كميته صفر بطبيعته (تحت الحد) ميتحطش في الدفعة، ويبان في السجل.
                // قاعدة عامة (مش حالة خاصة): PostOpeningStockAsync بيترحّل الدفعة كلها أو ولا حاجة،
                // فأي بيانات مستخدم (استيراد ملف، زرع عرض) لازم تتحقق صف بصف قبلها: السليم يترحّل،
                // والمرفوض يرجع في تقرير بأسبابه — صف غلط ميرفضش باقي الصفوف.
                Log($"[ERR] opening stock: {sku} اتخطّى — كميته {qty.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}، لازم أكبر من صفر");
            }
            else if (targetWarehouseId > 0 &&
                !await db.StockBalances.AnyAsync(b => b.ItemId == item.Id && b.WarehouseId == targetWarehouseId))
            {
                openingLines.Add(new OpeningStockLine(item.Id, targetWarehouseId, qty, cost));
            }
        }

        // قبل كده كانت الأرصدة بتتكتب في StockBalances على طول من غير قيد، فكانت الرئيسية
        // تقول 605,675 والحسابات تقول 200,000. دلوقتي بتمر على نفس مسار «أرصدة افتتاحية».
        if (openingLines.Count > 0)
        {
            var inventory = scope.ServiceProvider.GetRequiredService<InventoryService>();
            var posted = await inventory.PostOpeningStockAsync(today, openingLines);
            if (posted.IsFailure)
                Log($"[ERR] opening stock FAILED: {posted.Error?.Code} {posted.Error?.Message}");
            else
                Log($"opening stock posted: {posted.Value.ToString("N2", System.Globalization.CultureInfo.InvariantCulture)} on {openingLines.Count} lines");
        }

        var invoiceSpecs = new (string Number, int CustomerIndex, int DayOffset, decimal Total, decimal Paid, string Status)[]
        {
            ("SO-2087", 0, 0, 48735m, 48735m, "paid"),
            ("SO-2086", 1, 1, 32400m, 0m, "issued"),
            ("SO-2085", 2, 2, 18900m, 10000m, "partially_paid"),
            ("SO-2084", 3, 3, 7650m, 7650m, "paid"),
            ("SO-2083", 0, 4, 61200m, 0m, "issued"),
            ("SO-2082", 0, 5, 24800m, 24800m, "paid"),
            ("SO-2081", 1, 6, 39450m, 20000m, "partially_paid"),
            ("SO-2080", 1, 7, 12300m, 12300m, "paid"),
            ("SO-2079", 2, 8, 27900m, 0m, "issued"),
            ("SO-2078", 3, 9, 16400m, 16400m, "paid"),
            ("SO-2077", 0, 10, 9800m, 9800m, "paid"),
            ("SO-2076", 2, 11, 21500m, 5000m, "partially_paid")
        };

        // كل فاتورة اتكتبت فعلًا: رقمها وتاريخها وإجماليها والمدفوع منها.
        // جهة المبيعات في دفتر اليومية بتتولّد من الدول دي، مش من أرقام مكتوبة بإيد.
        var invoiceDocs = new List<(string Number, int DayOffset, decimal Total, decimal Paid, decimal Cost)>();

        // الفواتير بتتباع على الأصناف التامة الأربعة بالتبادل — قبل كده كل الفواتير كانت
        // على FG-101 بس، فكل سطر بيع بيطلع نفس الهامش ومحدش يقدر يفرّق بين عيب تكلفة وهامش ثابت.
        var fgSkus = new[] { "FG-101", "FG-102", "FG-118", "FG-125" };
        var invoiceSeq = 0;
        foreach (var spec in invoiceSpecs)
        {
            if (await db.Invoices.AnyAsync(x => x.InvoiceNumber == spec.Number)) continue;
            // المؤشر بيتحسب قبل الاستعلام: شجرة تعبير EF مابتقبلش `invoiceSeq++` جواها (CS0832).
            var fgSku = fgSkus[invoiceSeq++ % fgSkus.Length];
            var fgItem = await db.Items.FirstOrDefaultAsync(x => x.Sku == fgSku);
            var unitPrice = fgItem?.SalePrice ?? demoUnitPrice;
            // الكمية × سعر الوحدة لازم تساوي إجمالي السطر بالظبط. قبل كده كانت الكمية
            // بتتقص (48735 / 120 = 406) والإجمالي بيفضل 48735، فالسطر كان بيقرا
            // 406 × 120 = 48720 على الشاشة — فرق 15 جنيه في بيانات العرض.
            var lineQty = Math.Max(1, (int)(spec.Total / Math.Max(1m, unitPrice)));
            // سعر البيع ٢٣١ مش ١٢٠: بالتكلفة الحقيقية (٩٢ للتيشيرت) الإيراد القديم (٣٢٠٬٤٠٠)
            // كان أقل من التكلفة + المصروفات + الرواتب، فالديمو كان بيخسر.
            var lineTotal = lineQty * unitPrice;
            var invoice = new Invoice
            {
                InvoiceNumber = spec.Number,
                CustomerId = customers[spec.CustomerIndex % customers.Count].Id,
                InvoiceDate = today.AddDays(-spec.DayOffset),
                DueDate = today.AddDays(15 - spec.DayOffset),
                // الحالة بتبدأ «صادرة» والتحصيل اللي تحت هو اللي بيحوّلها مدفوعة/مدفوعة جزئيًا —
                // إنشاء فاتورة «مدفوعة» بمبلغ مدفوع صفر كان بيخلي الحالة تكدب على الأرقام.
                Status = InvoiceStatus.Issued,
                Subtotal = lineTotal,
                Total = lineTotal,
                PaidAmount = 0m
            };
            var paid = spec.Status == "paid" ? lineTotal : Math.Min(spec.Paid, lineTotal);
            invoiceDocs.Add((spec.Number, spec.DayOffset, invoice.Total, paid, lineQty * (fgItem?.AvgCost ?? 0m)));
            db.Invoices.Add(invoice);
            await db.SaveChangesAsync();

            // التحصيل بيمشي على مسار البرنامج نفسه: CollectAllocatedAsync بيوزّع المبلغ على
            // الفواتير، بيعمل InvoicePayment، بيسجّل سند وقيد. قبل كده كان السيدر بيكتب سند
            // وتخصيص وPaidAmount بإيده — فكارت «التحصيل» في لوحة المالك (اللي بيجمع صفوف
            // InvoicePayments) كان بيقول صفر، والسندات موجودة.
            if (paid > 0m)
            {
                // الخزينة جزء من بيانات العرض: لو مش موجودة بنعملها بدل ما البذر يفشل.
                var cashBox = await db.CashBoxes.OrderBy(b => b.Id).FirstOrDefaultAsync();
                if (cashBox is null)
                {
                    cashBox = new CashBox { Code = "MAIN", Name = "الخزينة الرئيسية", BoxType = "cash", AccountCode = "1110", Balance = 0m };
                    db.CashBoxes.Add(cashBox);
                    await db.SaveChangesAsync();
                }

                var collect = await scope.ServiceProvider.GetRequiredService<SalesService>().CollectAllocatedAsync(
                    invoice.CustomerId, paid, invoice.InvoiceDate, "cash", cashBox.Id,
                    $"RV-DEMO-{invoice.InvoiceNumber}", null,
                    new[] { new AllocationRequest(invoice.Id, paid) });
                if (collect.IsFailure)
                    Log($"[ERR] collection seed FAILED {invoice.InvoiceNumber}: {collect.Error?.Code} {collect.Error?.Message}");
            }

            // الرصيد مشتق من المستندات: السيدر بيكتب فاتورة وسند قبض، فلازم يحرّك الرصيد
            // بنفس المبلغ — وإلا الشاشة تقول رقم والمطابقة تحسب رقم تاني.
            var invoiceCustomer = customers[spec.CustomerIndex % customers.Count];
            invoiceCustomer.Balance = invoiceCustomer.Balance + lineTotal - paid;

            // السطر مربوط بصنف حقيقي: من غيره تقرير الأصناف بيرجّع صفر (الكويري بيفلتر
            // ItemId IS NOT NULL) وتكلفة البضاعة المباعة تبقى صفر فالربح = الإيراد.
            var finishedItem = fgItem;
            var cogsUnitCost = finishedItem?.AvgCost ?? 0m;
            db.InvoiceLines.Add(new InvoiceLine
            {
                InvoiceId = invoice.Id,
                LineNo = 1,
                ItemId = finishedItem?.Id,
                Description = finishedItem?.Name ?? "تيشيرت قطن — أبيض",
                Qty = lineQty,
                UnitPrice = unitPrice,
                Net = lineTotal,
                Total = lineTotal
            });
            invoice.CogsAmount = RoundingPolicy.Money(lineQty * cogsUnitCost);
            // العلم لازم يتولّع مع المبلغ: أي فحص بيقرا CogsPosted (زي MissingCostInvoicesAsync
            // اللي بيوقف إقفال الشهر) كان هيعدّ الفاتورة «من غير تكلفة» رغم إن الرقم مكتوب.
            invoice.CogsPosted = true;
        }

        // إشعار دائن واحد: شاشة إشعارات الدائن كانت بتتصور فاضية دايماً — مفيش ولا صف في بيانات
        // العرض، فمحدش اتأكد إن جدولها بيرسم أصلاً. بيتعمل من المسار الحقيقي مش صف محقون،
        // عشان ياخد رقمه من مولّد المستندات وميزرعش تصادم أرقام.
        // الإشعار لازم يتزرع على فاتورة لسه فيها متاح. قبل كده كان بياخد أول فاتورة في
        // الجدول — وهي مدفوعة بالكامل، فالمتاح ٠ والإشعار يفشل والشاشة تفضل فاضية.
        var creditInvoice = await db.Invoices
            .Where(i => !i.IsDeleted && i.Status != InvoiceStatus.Cancelled && i.Total - i.PaidAmount > 120m)
            .OrderByDescending(i => i.Total - i.PaidAmount).ThenBy(i => i.Id)
            .FirstOrDefaultAsync();
        if (creditInvoice is null)
            Log("[ERR] CREDITNOTE-SEED-FAILED: مفيش فاتورة فيها متاح يتعمل عليها إشعار دائن");
        if (creditInvoice is not null)
        {
            var sales = scope.ServiceProvider.GetRequiredService<SalesService>();
            var creditLine = await db.InvoiceLines.Where(l => l.InvoiceId == creditInvoice.Id)
                .OrderBy(l => l.LineNo).FirstOrDefaultAsync();
            var creditNote = await sales.CreateCreditNoteWithStockAsync(
                creditInvoice.Id,
                creditInvoice.InvoiceDate,
                "مرتجع تجربة — بيانات عرض",
                new List<CreditNoteLineRequest>
                {
                    new(creditLine?.ItemId, creditLine?.Description ?? "مرتجع", 1m, 120m)
                });
            if (!creditNote.IsSuccess)
                Log($"[ERR] CREDITNOTE-SEED-FAILED: {creditNote.Error?.Code} {creditNote.Error?.Message}");
        }

        // الرصيد نتيجة مش مصدر: بنعمل استلامات ببنود حقيقية (صنف × كمية × سعر الوحدة)،
        // ورصيد المورد بيطلع مجموع الاستلامات ناقص المدفوعات. قبل كده كان الرقم مكتوب
        // بإيد والاستلام بيتولّد منه — فالفحص كان بيقول «مطابق» وهو بيكدب.
        var supplierNames = new[] { "مصنع الأقمشة الحديثة", "شركة النصر للأصباغ", "مؤسسة الشرق للخيوط", "مصنع الدلتا للأزرار" };
        var supplierPhones = new[] { "0402334455", "0225478899", "0551234567", "0482367788" };
        var supplierAddresses = new[] { "المحلة الكبرى - شارع البحر", "القاهرة - شبرا الخيمة", "طنطا - شارع سعيد", "المحلة الكبرى - المنطقة الصناعية" };
        var suppliers = new List<Supplier>();
        // رصيد كل مورد كما طلع من الاستلامات — فواتير العرض بتتطابق معاه بالقرش.
        var supplierBalances = new List<decimal>();
        var supplyItems = await db.Items.Where(x => x.Sku == "RM-001" || x.Sku == "RM-022" || x.Sku == "RM-080" || x.Sku == "RM-058")
            .OrderBy(x => x.Id).Select(x => new { x.Id, x.AvgCost }).ToListAsync();
        var supplierReceiptTargets = new[] { 41800m, 12650m, 7320m, 2400m };
        for (var i = 0; i < supplierNames.Length; i++)
        {
            var supplierCode = $"SUP-{i + 1:000}";
            var supplier = await db.Suppliers.FirstOrDefaultAsync(x => x.Code == supplierCode);
            if (supplier is null)
            {
                supplier = new Supplier
                {
                    Code = supplierCode,
                    Name = supplierNames[i],
                    Phone = supplierPhones[i % supplierPhones.Length],
                    Address = supplierAddresses[i % supplierAddresses.Length],
                    Balance = 0m
                };
                db.Suppliers.Add(supplier);
                await db.SaveChangesAsync();
            }

            if (supplyItems.Count > 0)
            {
                var target = supplierReceiptTargets[i % supplierReceiptTargets.Length];
                // استلامين لكل مورد: ٦٠٪ و٤٠٪ من الكمية المطلوبة، بسعر الصنف الحقيقي.
                for (var part = 0; part < 2; part++)
                {
                    var receiptNumber = $"GR-DEMO-{i + 1:000}-{part + 1}";
                    if (await db.GoodsReceipts.AnyAsync(x => x.ReceiptNumber == receiptNumber)) continue;
                    var item = supplyItems[(i + part) % supplyItems.Count];
                    // الجزء التاني = باقي المبلغ، مش تقريب مستقل: ٦٠٪ + ٤٠٪ مقرّبة كل واحدة لوحدها
                    // كانت بتسيب قروش (١٢٬٦٥٠٫٠٠ كانت بتطلع ١٢٬٦٥٠٫٠٢ على الشاشة).
                    var firstPartValue = Math.Round(target * 0.6m, 2);
                    var partValue = part == 0 ? firstPartValue : Math.Round(target - firstPartValue, 2);
                    var unitPrice = item.AvgCost > 0m ? item.AvgCost : 1m;
                    var qty = Math.Round(partValue / unitPrice, 3);
                    if (qty <= 0m) continue;
                    var receipt = new GoodsReceipt
                    {
                        ReceiptNumber = receiptNumber,
                        SupplierId = supplier.Id,
                        ReceiptDate = today.AddDays(-20 + i + part),
                        LandedCostTotal = 0m,
                        Status = "received",
                        CreatedAt = DateTime.UtcNow
                    };
                    db.GoodsReceipts.Add(receipt);
                    await db.SaveChangesAsync();
                    db.GoodsReceiptLines.Add(new GoodsReceiptLine
                    {
                        ReceiptId = receipt.Id,
                        ItemId = item.Id,
                        ReceivedQty = qty,
                        AcceptedQty = qty,
                        RejectedQty = 0m,
                        UnitPrice = unitPrice
                    });
                    await db.SaveChangesAsync();
                }
            }

            // الرصيد من المستندات نفسها.
            var receiptIds = await db.GoodsReceipts.Where(x => x.SupplierId == supplier.Id)
                .Select(x => x.Id).ToListAsync();
            // الجمع في الذاكرة مش في SQL: ضرب عمودين عشريين جوه الاستعلام بيتخطى محوّل
            // القيمة (الأعمدة مخزّنة INTEGER ×10^4) فيرجّع رقم ×10٬000 — رصيد المورد
            // بيطلع ٩٫٣ مليار بدل ٩٣٠ ألف، والرقم بيتسرّب لكل شاشة بتقرا المستحق.
            var receiptLines = receiptIds.Count == 0
                ? new List<(decimal Qty, decimal Price)>()
                : (await db.GoodsReceiptLines.Where(l => receiptIds.Contains(l.ReceiptId))
                        .Select(l => new { l.AcceptedQty, l.UnitPrice }).ToListAsync())
                    .Select(l => (Qty: l.AcceptedQty, Price: l.UnitPrice)).ToList();
            supplier.Balance = receiptLines.Sum(l => l.Qty * l.Price);
            await db.SaveChangesAsync();
            suppliers.Add(supplier);
            supplierBalances.Add(supplier.Balance);
        }

        // فواتير موردين بتواريخ استحقاق مختلفة: من غيرها كل رصيد المورد بيقع في خانة
        // «غير مستحق» وتقرير الأعمار مالوش معنى.
        var billSpecs = new (string Number, int SupplierIndex, int BillOffset, int DueOffset, decimal Total, decimal Paid)[]
        {
            ("SB-DEMO-4011", 0, 26, -11, 41800m, 0m),
            ("SB-DEMO-4010", 1, 18, -3, 12650m, 0m),
            ("SB-DEMO-4009", 2, 9, 21, 7320m, 0m),
            ("SB-DEMO-4008", 3, 40, 50, 2400m, 2400m)
        };
        foreach (var spec in billSpecs)
        {
            if (await db.SupplierBills.AnyAsync(x => x.BillNumber == spec.Number)) continue;
            var billSupplier = suppliers[spec.SupplierIndex % suppliers.Count];
            // الفاتورة = الرصيد الفعلي اللي الاستلامات طلّعته (لو قريب من المبلغ المستهدف)،
            // عشان الشاشة ماتوريش ١٢٬٦٥٠٫٠٢ في مكان و١٢٬٦٥٠٫٠٠ في مكان تاني.
            var balanceForSupplier = supplierBalances[spec.SupplierIndex % supplierBalances.Count];
            var billTotal = balanceForSupplier > 0m && Math.Abs(balanceForSupplier - spec.Total) < 1m
                ? balanceForSupplier
                : spec.Total;
            db.SupplierBills.Add(new SupplierBill
            {
                BillNumber = spec.Number,
                SupplierId = billSupplier.Id,
                BillDate = today.AddDays(-spec.BillOffset),
                DueDate = today.AddDays(-spec.DueOffset),
                Subtotal = billTotal,
                VatAmount = 0m,
                VatTreatment = "none",
                Total = billTotal,
                BaseTotal = billTotal,
                PaidAmount = spec.Paid,
                Status = spec.Paid >= billTotal ? "paid" : "open",
                CreatedAt = DateTime.UtcNow
            });
        }
        await db.SaveChangesAsync();

        var poSpecs = new (string Number, int SupplierIndex, int DayOffset, int ExpectedOffset, decimal Total, string Status)[]
        {
            ("PO-3012", 0, 3, -1, 96400m, "partially_received"),
            ("PO-3011", 1, 5, 0, 34250m, "received"),
            ("PO-3010", 2, 6, 1, 12800m, "received"),
            ("PO-3009", 3, 8, 2, 8950m, "received"),
            ("PO-3008", 0, 9, -2, 142600m, "issued"),
            ("PO-3007", 1, 12, 4, 27300m, "received"),
            ("PO-3006", 2, 14, 3, 19150m, "issued"),
            ("PO-3005", 3, 16, 5, 6400m, "draft"),
            ("PO-3004", 0, 18, 6, 42600m, "received"),
            ("PO-3003", 2, 20, 8, 18700m, "received"),
            ("PO-3002", 1, 22, 9, 54300m, "received"),
            ("PO-3001", 3, 25, 12, 9750m, "received")
        };

        var firstItemId = await db.Items.OrderBy(x => x.Id).Select(x => x.Id).FirstOrDefaultAsync();
        foreach (var spec in poSpecs)
        {
            if (await db.PurchaseOrders.AnyAsync(x => x.PoNumber == spec.Number)) continue;
            // الإجمالي بيتحسب من البنود مش العكس: الكمية الأول، وبعدها السعر والضريبة والإجمالي.
            // زمان كان بيقرّب الكمية ويحط Total = spec.Total، فأمر الشراء كان بيطلع على ٩٦٬٤٠٠
            // وسطوره ٩٦٬٣٧٩٫٥٠ — رقمين لنفس الأمر في الديمو.
            var poQty = Math.Max(1m, Math.Round(spec.Total / 68.5m, 0));
            var poUnitPrice = 68.5m;
            var poSubtotal = Math.Round(poQty * poUnitPrice, 2);
            var poVat = 0m;
            var po = new PurchaseOrder
            {
                PoNumber = spec.Number,
                SupplierId = suppliers[spec.SupplierIndex % suppliers.Count].Id,
                OrderDate = today.AddDays(-spec.DayOffset),
                ExpectedDate = today.AddDays(spec.ExpectedOffset),
                Status = spec.Status,
                Subtotal = poSubtotal,
                VatAmount = poVat,
                Total = Math.Round(poSubtotal + poVat, 2)
            };
            db.PurchaseOrders.Add(po);
            await db.SaveChangesAsync();
            if (firstItemId > 0)
            {
                db.PurchaseOrderLines.Add(new PurchaseOrderLine
                {
                    PoId = po.Id,
                    ItemId = firstItemId,
                    Qty = poQty,
                    UnitPrice = poUnitPrice,
                    ReceivedQty = spec.Status == "received" ? poQty : 0m
                });
            }
        }

        var accounts = await db.Accounts.Where(a => !a.IsHeader).ToDictionaryAsync(a => a.Code, a => a.Id);
        // السيد لازم يبقى دفتر متسق، مش مجرد أرقام شكلها حلو: مخزون افتتاحي قبل أي تكلفة مبيعات،
        // وخزينة موجبة، وموردين بدائن (مش مدين). قبل ٢٩ ديسمبر كانت تكلفة المبيعات ٧٤٢٬٠٠٠ على
        // مخزون فيه ٩٦٬٤٠٠، فالبنود كانت بتطلع سالبة واللافتة في الميزانية بتظهر على كل لقطة.
        var entrySpecs = new List<(int DayOffset, string Description, string DebitCode, string CreditCode, decimal Amount)>
        {
            (30, "رصيد افتتاحي — الخزينة", "1110", "3110", 400000m),
            (30, "رصيد افتتاحي — مخزون", "1310", "3110", 250000m),

            (11, "سداد مورد", "2110", "1110", 120000m),
            (8, "رواتب الشهر — مستحق من المسير", "5220", "2130", 148000m),
            (9, "مصروفات تشغيل", "5210", "1110", 38400m)
        };

        // جهة المبيعات من المستندات: قيد لكل فاتورة بإجماليها، وقيد تحصيل لكل دفعة فعلية.
        // (كانت مكتوبة بإيد: 487,350 و324,000 و473,150 وإيراد طباعة وضريبة وخصم وتحصيلات —
        // أرقام مش مربوطة بأي مستند.)
        foreach (var doc in invoiceDocs)
        {
            entrySpecs.Add((doc.DayOffset, $"فاتورة مبيعات {doc.Number}", "1210", "4110", doc.Total));
            // سطر التحصيل مابيتكتبش هنا: CollectAllocatedAsync بيرحّل قيده بنفسه (خزنة/عملاء).
            // كتابته هنا كمان كانت بتعمل قيدين لنفس التحصيل.
        }

        // المخزون في الدفتر لازم يساوي أرصدة المخزون نفسها. الفرق بين الاثنين بيتغطى بفاتورة
        // مورد حقيقية (مخزون داخل)، وتكلفة المبيعات بتطلع من تكلفة سطور الفواتير.
        // الصرف بينقص المخزون فعليًا تحت، فالدفتر لازم يتحسب على المخزون بعد الصرف.
        var fabricCost = await db.Items.Where(i => i.Sku == "RM-001").Select(i => (decimal?)i.AvgCost).FirstOrDefaultAsync() ?? 0m;
        var plannedIssueValue = orders.Sum(o => Math.Round(o.Qty * 1.08m * fabricCost, 2));
        // نفس عيب رصيد المورد فوق: ضرب عمودين عشريين جوه SQL بيتخطى محوّل القيمة
        // (الأعمدة INTEGER ×10^4) فيرجّع ×10٬000، والرقم بيدخل قيد «فاتورة مورد — خامات»
        // مدين 1310 ودائن 2110 بنفس القيمة المكبّرة. الجمع في الذاكرة.
        var stockRows = await db.StockBalances
            .Join(db.Items, b => b.ItemId, i => i.Id, (b, i) => new { b.Qty, i.AvgCost })
            .ToListAsync();
        var stockValue = stockRows.Sum(r => r.Qty * r.AvgCost);
        var soldCost = invoiceDocs.Sum(d => d.Cost);
        const decimal openingInventory = 250000m;
        stockValue -= plannedIssueValue;
        var purchaseBillTotal = Math.Round(stockValue - openingInventory + soldCost, 2);

        entrySpecs.Add((4, "فاتورة مورد — خامات", "1310", "2110", purchaseBillTotal));
        entrySpecs.Add((5, "تكلفة مبيعات — من سطور الفواتير", "5110", "1310", soldCost));

        var entryNo = 1;
        foreach (var spec in entrySpecs)
        {
            if (!accounts.ContainsKey(spec.DebitCode) || !accounts.ContainsKey(spec.CreditCode)) continue;
            var entry = new JournalEntry
            {
                EntryNumber = $"JV-{entryNo:0000}",
                JournalType = "manual",
                FiscalYear = today.Year,
                EntryDate = today.AddDays(-spec.DayOffset),
                Description = spec.Description,
                IsPosted = true,
                CreatedAt = DateTime.Today.AddDays(-spec.DayOffset).AddHours(10)
            };
            db.JournalEntries.Add(entry);
            await db.SaveChangesAsync();
            db.JournalLines.Add(new JournalLine { JournalEntryId = entry.Id, AccountId = accounts[spec.DebitCode], Debit = spec.Amount, Credit = 0m });
            db.JournalLines.Add(new JournalLine { JournalEntryId = entry.Id, AccountId = accounts[spec.CreditCode], Debit = 0m, Credit = spec.Amount });
            entryNo++;
        }

        // حفظ سطور آخر قيد — من غيرها كان القيد بيتسجل من غير أطرافه في السيد (اللوب كان بيحفظ
        // سطور القيد اللي بعده بس)، فكان رصيد الافتتاح يختفي من الميزانية.
        await db.SaveChangesAsync();

        // المستندات اللي القيود دي بتتكلم عنها. القيد لوحده رقم مكتوب بإيد؛ المستند هو اللي بيخليه حقيقي.
        if (!await db.SupplierBills.AnyAsync(x => x.BillNumber == "SB-DEMO-001"))
        {
            var billSupplierId = await db.Suppliers.Where(x => !x.IsDeleted).OrderBy(x => x.Id)
                .Select(x => x.Id).FirstOrDefaultAsync();
            if (billSupplierId > 0 && purchaseBillTotal > 0m)
            {
                db.SupplierBills.Add(new SupplierBill
                {
                    BillNumber = "SB-DEMO-001",
                    SupplierId = billSupplierId,
                    BillDate = today.AddDays(-4),
                    DueDate = today.AddDays(26),
                    Subtotal = purchaseBillTotal,
                    VatAmount = 0m,
                    VatTreatment = "none",
                    Total = purchaseBillTotal,
                    PaidAmount = 0m,
                    Status = "open",
                    BaseTotal = purchaseBillTotal,
                    CreatedAt = DateTime.Now.AddDays(-4)
                });
                await db.SaveChangesAsync();
            }
        }

        if (!await db.Vouchers.AnyAsync(x => x.VoucherNumber == "PV-DEMO-001"))
        {
            var payBox = await db.CashBoxes.OrderBy(x => x.Id).FirstOrDefaultAsync();
            var paySupplierId = await db.Suppliers.Where(x => !x.IsDeleted).OrderBy(x => x.Id)
                .Select(x => x.Id).FirstOrDefaultAsync();
            if (payBox is not null && paySupplierId > 0)
            {
                db.Vouchers.Add(new Voucher
                {
                    VoucherNumber = "PV-DEMO-001",
                    VoucherType = "payment",
                    CashBoxId = payBox.Id,
                    PartyType = "supplier",
                    PartyId = paySupplierId,
                    Amount = 120000m,
                    CurrencyCode = CurrencyCodes.Base,
                    FxRate = 1m,
                    BaseAmount = 120000m,
                    PaymentMethod = "cash",
                    VoucherDate = today.AddDays(-11),
                    Status = "posted",
                    CreatedAt = DateTime.Now.AddDays(-11)
                });
                await db.SaveChangesAsync();
            }
        }

        if (!await db.Expenses.AnyAsync(x => x.Title == "مصروفات تشغيل — بيانات عرض"))
        {
            var expBox = await db.CashBoxes.OrderBy(x => x.Id).FirstOrDefaultAsync();
            db.Expenses.Add(new Expense
            {
                Title = "مصروفات تشغيل — بيانات عرض",
                Category = "تشغيل",
                ExpenseDate = today.AddDays(-9),
                Amount = 38400m,
                VatTreatment = "none",
                VatAmount = 0m,
                CashBoxId = expBox?.Id,
                Status = "posted",
                CreatedAt = DateTime.Now.AddDays(-9)
            });
            await db.SaveChangesAsync();
        }

        if (!await db.Employees.AnyAsync())
        {
            var employees = new (string Code, string Name, string Job, string Dept, decimal Salary, int HireYear, int HireMonth, int HireDay, string Status)[]
            {
                ("E-01", "محمد علام", "مدير النظام", "الإدارة", 24000m, 2021, 3, 1, "active"),
                ("E-02", "أحمد سعيد", "مشرف إنتاج", "الإنتاج", 14500m, 2022, 6, 12, "active"),
                ("E-03", "مها إبراهيم", "محاسبة", "الحسابات", 16200m, 2020, 9, 3, "active"),
                ("E-04", "محمود فتحي", "مشغل طباعة", "الإنتاج", 9800m, 2023, 1, 15, "active"),
                ("E-05", "هدى مصطفى", "مشرفة تشطيب", "الإنتاج", 11400m, 2021, 4, 20, "active"),
                ("E-06", "كريم عبد الله", "أمين مخزن", "المخزون", 8900m, 2022, 8, 8, "active"),
                ("E-07", "سارة فؤاد", "موارد بشرية", "الإدارة", 12000m, 2023, 2, 1, "active"),
                ("E-08", "عمرو حسن", "فني صيانة", "الصيانة", 10500m, 2019, 11, 11, "active"),
                ("E-09", "نادية سامي", "مسؤول مشتريات", "المشتريات", 13200m, 2021, 5, 5, "active"),
                ("E-10", "طارق منصور", "سائق توصيل", "التوزيع", 7600m, 2020, 7, 7, "leave"),
                ("E-11", "ياسمين علي", "مساعدة إدارية", "الإدارة", 8200m, 2023, 9, 19, "active"),
                ("E-12", "حسام الدين", "عامل تشغيل", "الإنتاج", 7100m, 2024, 2, 12, "active")
            };
            foreach (var e in employees)
            {
                db.Employees.Add(new Employee
                {
                    Code = e.Code,
                    FullName = e.Name,
                    JobTitle = e.Job,
                    Department = e.Dept,
                    PayType = "monthly",
                    BaseSalaryOrRate = e.Salary,
                    HireDate = new DateOnly(e.HireYear, e.HireMonth, e.HireDay),
                    Status = e.Status
                });
            }
        }

        if (!await db.PrintingJobs.AnyAsync())
        {
            var silk = scope.ServiceProvider.GetRequiredService<SilkScreenService>();
            // اللي أمر السلك هيتسجل عليه: عامل وورقة حبر من نفس بيانات العرض.
            var seedSilkEmployeeId = await db.Employees.Where(e => !e.IsDeleted)
                .OrderBy(e => e.Id).Select(e => (int?)e.Id).FirstOrDefaultAsync();
            var seedInkItemId = await db.Items.Where(i => i.Sku == "RM-014").Select(i => i.Id).FirstOrDefaultAsync();
            var specs = new (string Title, int Qty, int Colors, int Screens, string Ink, string Place, decimal Price,
                int Printed, int Defects, string Status)[]
            {
                ("شعار أمامي — ٣ ألوان", 1200, 3, 3, "بلاستيزول", "صدر", 9.5m, 860, 24, SilkStatus.Printing),
                ("ظهر كبير — لونين", 500, 2, 2, "بلاستيزول", "ظهر", 12m, 0, 0, SilkStatus.ScreensPrep),
                ("كم أيسر — لون واحد", 800, 1, 1, "مائي", "كم", 6.5m, 800, 18, SilkStatus.Completed),
                ("طباعة شاملة — ٤ ألوان", 300, 4, 4, "بيجمنت", "شاملة", 24m, 120, 6, SilkStatus.Dryer),
                ("جيب صغير — لونين", 1000, 2, 2, "فوليوم", "جيب", 7.25m, 1000, 40, SilkStatus.Quality)
            };

            foreach (var spec in specs)
            {
                var created = await silk.CreateAsync(new SilkJobRequest(
                    ProductionOrderId: null,
                    CustomerId: customers[0].Id,
                    JobTitle: spec.Title,
                    QtyRequired: spec.Qty,
                    ColorsCount: spec.Colors,
                    ScreensCount: spec.Screens,
                    InkType: spec.Ink,
                    PrintLocation: spec.Place,
                    MeshCount: "77T",
                    DryerTemp: "160°C",
                    DesignImage: null,
                    FilmReady: spec.Status != SilkStatus.ScreensPrep,
                    ScreensReady: spec.Status != SilkStatus.ScreensPrep,
                    Notes: null,
                    SellingPricePerPiece: spec.Price,
                    // مدخلات الحاسبة الحقيقية: من غيرها الحاسبة بترفض التحسب (مدخلات ناقصة)
                    // والزرع كان بيفشل عند أول أمر طباعة. نفس أرقام اختبارات القسم.
                    Costing: new SilkScreenCostingParams(
                        InkCostPerKg: 350m, InkGramsPerPrint: 8m, FilmCostPerColor: 50m,
                        EmulsionCostPerScreen: 70m, LaborCostPerPiece: 3.5m,
                        ElectricityCostPerPiece: 0.5m, CleaningSolventsCostTotal: 150m)));

                if (created.IsSuccess)
                {
                    var job = created.Value;
                    // سعر بيع واقعي: هامش ٣٥٪ فوق التكلفة المحسوبة من الحاسبة نفسها
                    job.SalePricePerPiece = Math.Round(job.CostPerPiece * 1.35m, 2);
                    if (spec.Printed > 0)
                    {
                        job.QtyPrinted = spec.Printed;
                        job.DefectQty = spec.Defects;
                    }
                    job.Status = spec.Status;

                    // أمر إنتاج للسلك + سجل مرحلة الطباعة + صرف خامات فعلي.
                    // من غيرهم تكلفة الشغلانة تطلع صفر في الشغلانة والمسير:
                    // MaterialsActual = فيه صرف فعلي، و LaborRecorded = فيه سجل بأجر قطعة.
                    if (job.ProductionOrderId is null)
                    {
                        var silkOrder = new ProductionOrder
                        {
                            OrderNumber = "SLK-PO-" + job.JobNumber,
                            CustomerId = job.CustomerId,
                            ProductName = spec.Title,
                            Qty = job.QtyRequired,
                            Department = Departments.Silk,
                            Mode = OperationMode.PrintForOthers,
                            MachineOwned = true,
                            OrderDate = today.AddDays(-4),
                            DueDate = today.AddDays(2),
                            Status = "in_progress",
                            CreatedAt = DateTime.UtcNow
                        };
                        db.ProductionOrders.Add(silkOrder);
                        await db.SaveChangesAsync();
                        job.ProductionOrderId = silkOrder.Id;

                        var printStageId = await db.ProductionStages
                            .Where(s => s.Name == "طباعة").Select(s => s.Id).FirstOrDefaultAsync();
                        var printedQty = spec.Printed > 0 ? spec.Printed : job.QtyRequired;
                        var pieceRate = 1.5m;
                        db.ProductionLogs.Add(new ProductionLog
                        {
                            ProductionOrderId = silkOrder.Id,
                            StageId = printStageId == 0 ? null : printStageId,
                            EmployeeId = seedSilkEmployeeId,
                            WorkDate = today.AddDays(-2),
                            QtyGood = printedQty,
                            QtyDefect = spec.Defects,
                            PieceRate = pieceRate,
                            Wage = Math.Round(printedQty * pieceRate, 2),
                            CreatedAt = DateTime.UtcNow
                        });

                        if (seedInkItemId > 0)
                        {
                            var inkQty = Math.Round(job.QtyRequired * 0.008m, 3);
                            var inkCost = Math.Round(inkQty * 210m, 2);
                            var inkIssue = new PrintingMaterialIssue
                            {
                                JobId = job.Id,
                                IssueNumber = "PMI-" + job.JobNumber,
                                Kind = "issue",
                                WarehouseId = WarehouseFor("RM-014"),
                                IssueDate = today.AddDays(-3),
                                TotalCost = inkCost,
                                CreatedAt = DateTime.UtcNow
                            };
                            db.PrintingMaterialIssues.Add(inkIssue);
                            await db.SaveChangesAsync();
                            db.PrintingMaterialIssueLines.Add(new PrintingMaterialIssueLine
                            {
                                IssueId = inkIssue.Id,
                                ItemId = seedInkItemId,
                                Qty = inkQty,
                                UnitCost = 210m,
                                TotalCost = inkCost
                            });
                        }
                    }

                    if (spec.Status == SilkStatus.Completed)
                    {
                        await silk.SettleAsync(job.Id, 5200m, DateOnly.FromDateTime(DateTime.Today),
                            "نقدي", null);
                    }
                    else if (spec.Status == SilkStatus.Quality)
                    {
                        await silk.SettleAsync(job.Id, 2000m, DateOnly.FromDateTime(DateTime.Today),
                            "تحويل بنكي", null);
                    }
                }
            }

            await db.SaveChangesAsync();
        }

        // صرف خامات واقعي لأوامر الخياطة (بعد ما الأصناف اتعملت) عشان التكلفة تبقى منطقية.
        var fabricItem = await db.Items.Where(i => i.Sku == "RM-001")
            .Select(i => new { i.Id, i.AvgCost }).FirstOrDefaultAsync();
        var seedItemId = fabricItem?.Id ?? 0;
        var seedItemCost = fabricItem?.AvgCost ?? 0m;
        // الصرف بينقص رصيد المخزون فعلًا — قبل كده كان مستند على الورق بس والرصيد مايتغيّرش.
        var fabricBalance = seedItemId > 0
            ? await db.StockBalances.FirstOrDefaultAsync(b => b.ItemId == seedItemId)
            : null;
        if (seedItemId > 0 && !await db.MaterialIssues.AnyAsync())
        {
            foreach (var order in orders)
            {
                var issueQty = order.Qty * 1.08m;
                var materialCost = Math.Round(issueQty * seedItemCost, 2);
                db.MaterialIssues.Add(new MaterialIssue
                {
                    IssueNumber = "MI-" + order.OrderNumber,
                    ProductionOrderId = order.Id,
                    IssueDate = today.AddDays(-5),
                    Status = "posted",
                    PostedAt = DateTime.Now.AddDays(-5),
                    CreatedAt = DateTime.Now.AddDays(-5),
                    Lines = new List<MaterialIssueLine>
                    {
                        new()
                        {
                            ItemId = seedItemId,
                            Qty = issueQty,
                            UnitCost = seedItemCost,
                            TotalCost = materialCost
                        }
                    }
                });
                if (fabricBalance is not null) fabricBalance.Qty -= issueQty;
            }
        }

        // توزيع سطور الإنتاج على العمال (بعد ما الموظفين اتعملوا) عشان صدارة العمال تبقى حقيقية.
        var seedWorkers = await db.Employees.Where(e => !e.IsDeleted).OrderBy(e => e.Id)
            .Select(e => e.Id).Take(4).ToListAsync();
        if (seedWorkers.Count > 0)
        {
            var seedLogs = await db.ProductionLogs.OrderBy(l => l.Id).ToListAsync();
            for (var i = 0; i < seedLogs.Count; i++)
            {
                seedLogs[i].EmployeeId = seedWorkers[i % seedWorkers.Count];
            }
        }

        await db.SaveChangesAsync();

        // مسير رواتب حقيقي للشهر الحالي: حضور بغياب + احتساب بالخدمة نفسها.
        if (!await db.PayrollRuns.AnyAsync())
        {
            var payrollEmployees = await db.Employees.Where(e => !e.IsDeleted && e.Status == "active")
                .OrderBy(e => e.Id).Take(6).ToListAsync();
            var monthStart = new DateOnly(DateTime.Today.Year, DateTime.Today.Month, 1);
            // الغياب سجلات حضور على أيام عمل حقيقية — مش أول أيام الشهر.
            // (كانت أول ٢-٣ أيام دايمًا، فلو الشهر بدأ بالجمعة كان اليوم ده بيتسجل غياب.)
            var absentPlan = new[] { 2, 0, 1, 3, 0, 2 };
            const int weekendDay = 5; // الجمعة — نفس الافتراضي في إعدادات الحضور
            var workingDays = new List<DateOnly>();
            for (var day = monthStart; day < monthStart.AddMonths(1); day = day.AddDays(1))
            {
                if ((int)day.DayOfWeek != weekendDay) workingDays.Add(day);
            }

            for (var i = 0; i < payrollEmployees.Count && workingDays.Count > 0; i++)
            {
                var absences = absentPlan[i % absentPlan.Length];
                for (var d = 0; d < absences; d++)
                {
                    var index = (i * 3 + d * 4) % workingDays.Count;
                    db.Attendance.Add(new Attendance
                    {
                        EmployeeId = payrollEmployees[i].Id,
                        WorkDate = workingDays[index],
                        Status = "absent",
                        Source = "manual",
                        Note = "غياب مسجّل — بيانات عرض"
                    });
                }
            }

            await db.SaveChangesAsync();

            var payrollService = scope.ServiceProvider.GetRequiredService<PayrollService>();
            var month = DateTime.Today.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture);
            var computed = await payrollService.ComputeAsync(month,
                AllamErp.Domain.Calculators.PayrollPolicy.Fixed30Days);
            // فشل المسير مايتخطاش بصمت: الشاشات كانت بتطلع من غير رواتب والسبب مش باين.
            if (computed.IsFailure)
                throw new InvalidOperationException("demo seed payroll FAILED: " + computed.Error?.Message);
            Log("payroll seeded");
        }

        // رصيد الخزنة لازم يطابق مستنداته: البذر بيعمل سندات قبض للفواتير المدفوعة من غير ما يزوّد
        // رصيد الخزنة، فكان بيطلع ٠ في هيرو الرئيسية مع إن فيه تحصيل النهاردة — وده بيوهم إن مفيش فلوس.
        var demoBox = await db.CashBoxes.OrderBy(b => b.Id).FirstOrDefaultAsync();
        if (demoBox is not null)
        {
            var demoIn = await db.Vouchers.Where(v => v.VoucherType == "receipt")
                .SumAsync(v => (decimal?)v.Amount) ?? 0m;
            var demoOut = await db.Vouchers.Where(v => v.VoucherType == "payment")
                .SumAsync(v => (decimal?)v.Amount) ?? 0m;
            const decimal demoOpeningBalance = 50000m; // رصيد افتتاحي لبيانات العرض بس
            demoBox.Balance = demoOpeningBalance + demoIn - demoOut;
            await db.SaveChangesAsync();
            Log($"treasury: opening {demoOpeningBalance.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} + in {demoIn.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} - out {demoOut.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} = {demoBox.Balance.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)}");
        }

        Log("demo data seeded");
    }

    /// <summary>
    /// القاعدة الافتراضية للأداة لما ALLAM_ERP_CONNECTION مش متحدد: **SQLite**، زي البرنامج المشحون.
    /// قبل كده كانت SQL Server LocalDB، والـrunner اللي مش لاقيها كل استعلام فيه كان بيستنى في بول
    /// الاتصالات لحد ٤٥ ثانية — فالقياس كان بيقيس فشل اتصال مش تحميل شاشة، والأرقام تطلع «بطء».
    /// </summary>
    private static string DefaultSnapshotConnection()
    {
        var folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "allam-snapshot");
        System.IO.Directory.CreateDirectory(folder);
        var path = System.IO.Path.Combine(folder, "AllamErpSnapshot.db");
        Console.WriteLine($"DB-ENGINE|sqlite|{path}");
        return $"Data Source={path}";
    }

    private static string? ValueOf(string[] args, string name)
    {
        // آخر قيمة بتغلب — عشان نسخة الشاشة تقدر تغيّر المقاس الافتراضي.
        var index = Array.LastIndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }

    /// <summary>بس اللي بيتحفظ فعلًا في القاعدة — للتحقق من بقاء الداتا بعد إعادة التشغيل.</summary>
    private static async Task<int> PrintCountsAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var items = await db.Items.CountAsync();
        var customers = await db.Customers.CountAsync();
        var employees = await db.Employees.CountAsync();
        var printingJobs = await db.PrintingJobs.CountAsync();
        var productionOrders = await db.ProductionOrders.CountAsync();
        var licenses = await db.Licenses.CountAsync();
        Console.WriteLine($"items={items} customers={customers} employees={employees} printingJobs={printingJobs} productionOrders={productionOrders} licenses={licenses}");
        return 0;
    }

    private static void DumpLayoutDiag(DependencyObject? diagRoot, string tag, double outerW, double outerH)
    {
        if (diagRoot is null) return;

        FrameworkElement? screenHost = null;
        for (var node = diagRoot; node is not null; node = VisualTreeHelper.GetParent(node))
        {
            if (node is FrameworkElement fe && fe.Name == "ScreenHost") { screenHost = fe; break; }
        }

        Log($"diag {tag}={outerW:0}x{outerH:0} "
            + $"ScreenHost={(screenHost is null ? "not found" : $"{screenHost.ActualWidth:0}x{screenHost.ActualHeight:0}")} "
            + $"page={(diagRoot as FrameworkElement)?.ActualWidth ?? 0:0}x{(diagRoot as FrameworkElement)?.ActualHeight ?? 0:0}");

        var index = 0;
        foreach (var scroller in ScrollViewers(diagRoot).Take(3))
        {
            Log($"diag {tag} scroll[{index}] actual={scroller.ActualHeight:0} viewport={scroller.ViewportHeight:0} "
                + $"extent={scroller.ExtentHeight:0} vbar={scroller.ComputedVerticalScrollBarVisibility}");
            index++;
        }
    }

    // بوابة القاعدة: محاولات متكررة، وكل محاولة فاشلة بتتسجل WARN، والنجاح بعد فشل بيتسجل برضه.
    private static (bool Ok, string Message) EnsureDatabaseWithGate(IServiceProvider services)
    {
        const int maxAttempts = 6;
        var lastError = "unknown";
        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            try
            {
                using var scope = services.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                if (db.Database.IsSqlite() || !db.Database.GetMigrations().Any())
                    db.Database.EnsureCreated();
                else
                    db.Database.Migrate();

                if (!db.Database.CanConnect()) throw new InvalidOperationException("CanConnect=false");
                _ = db.Items.Count(); // استعلام حقيقي، مش مجرد فتح اتصال

                if (attempt > 1) Log($"WARN db-open recovered after {attempt - 1} failed attempt(s): {lastError}");
                Log($"DB-READY attempt={attempt} max={maxAttempts}");
                return (true, "ok");
            }
            catch (Exception ex)
            {
                lastError = ex.GetBaseException().Message;
                Log($"WARN db-open attempt {attempt}/{maxAttempts} failed: {lastError}");
                if (attempt < maxAttempts) Thread.Sleep(TimeSpan.FromSeconds(Math.Min(attempt * 2, 10)));
            }
        }
        return (false, $"database not openable after {maxAttempts} attempts: {lastError}");
    }

    private static async Task PrepareAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        if (db.Database.IsSqlite() || !db.Database.GetMigrations().Any())
            await db.Database.EnsureCreatedAsync();
        else
            await db.Database.MigrateAsync();

        await scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync();

        // الداتا التجريبية للقطات مش بيانات شغل: بنمسح نتايج أي فحص قديم فشل عشان الهيدر
        // في اللقطة يعكس حالة تركيب نضيف، مش أثر فحص اتشغّل على قاعدة تانية.
        try
        {
            var staleRuns = await db.IntegrityCheckRuns.Where(r => r.DangerCount > 0).ToListAsync();
            if (staleRuns.Count > 0) db.IntegrityCheckRuns.RemoveRange(staleRuns);
            var staleRestores = await db.RestoreTestRuns.Where(r => !r.Ok).ToListAsync();
            if (staleRestores.Count > 0) db.RestoreTestRuns.RemoveRange(staleRestores);

            // سجل فحص نضيف بتاريخ النهاردة: الشل بيشوف آخر فحص قريب فيكمل من غير ما يعيد الفحص
            // على داتا تجريبية، والهيدر في اللقطة بيبان زي تركيب نضيف بدل ما يعلّق بانر خطأ.
            var now = DateTime.UtcNow;
            if (!await db.IntegrityCheckRuns.AnyAsync(r => r.Scope == "data" && r.DangerCount == 0 && r.At > now.AddHours(-2)))
                db.IntegrityCheckRuns.Add(new AllamErp.Domain.Entities.IntegrityCheckRun
                {
                    At = now, TriggerType = "startup", Scope = "data", IssueCount = 0,
                    DangerCount = 0, WarnCount = 0, DurationMs = 0, Summary = "مفيش مشاكل"
                });
            if (!await db.IntegrityCheckRuns.AnyAsync(r => r.Scope == "database" && r.DangerCount == 0 && r.At > now.AddHours(-2)))
                db.IntegrityCheckRuns.Add(new AllamErp.Domain.Entities.IntegrityCheckRun
                {
                    At = now, TriggerType = "startup", Scope = "database", IssueCount = 0,
                    DangerCount = 0, WarnCount = 0, DurationMs = 0, Summary = "ملف القاعدة سليم"
                });
            if (!await db.RestoreTestRuns.AnyAsync(r => r.Ok && r.At > now.AddDays(-20)))
                db.RestoreTestRuns.Add(new AllamErp.Domain.Entities.RestoreTestRun
                {
                    At = now, Ok = true, TableCount = 1, RowCount = 1, DurationMs = 0,
                    Note = "تجربة استعادة ناجحة"
                });
            if (!await db.BackupLogs.AnyAsync(b => b.IntegrityOk && b.At > now.AddHours(-20)))
                db.BackupLogs.Add(new AllamErp.Domain.Entities.BackupLog
                {
                    FilePath = "demo-backup.db", SizeBytes = 1024, TriggerType = "manual",
                    At = now, IntegrityOk = true, Note = "demo"
                });

            await db.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            Log($"safety history cleanup skipped: {ex.Message}");
        }

        var currentUser = scope.ServiceProvider.GetRequiredService<ICurrentUser>();
        currentUser.SignIn(new SessionUser
        {
            UserId = 1,
            UserName = "admin",
            FullName = "مدير النظام",
            RoleName = "مدير النظام",
            CanViewCost = true,
            Permissions = Modules.All.ToDictionary(m => m, _ => new ModulePermission(true, true, true, true))
        });

        if (await db.ProductionOrders.AnyAsync()) return;

        var existingCustomers = await db.Customers.OrderBy(c => c.Id).Take(4).ToListAsync();

        // الحراسة على الكود نفسه مش على جدول تاني: السيدر بيتنادى أكتر من مرة،
        // والحراسة على أوامر الإنتاج كانت بتخلي العميل يتضاف مرتين → UNIQUE constraint failed.
        var customer = await db.Customers.FirstOrDefaultAsync(c => c.Code == "C-0001");
        if (customer is null)
        {
            customer = new Customer
            {
                Code = "C-0001", Name = "ورشة النور للملابس", Phone = "01001234567",
                Address = "المحلة الكبرى - شارع الجمهورية",
                PaymentTermsDays = 30, CreatedAt = DateTime.UtcNow
            };
            db.Customers.Add(customer);
        }

        var customer2 = await db.Customers.FirstOrDefaultAsync(c => c.Code == "C-0002");
        if (customer2 is null)
        {
            customer2 = new Customer
            {
                Code = "C-0002", Name = "براند ستريت وير", Phone = "01123456789",
                Address = "القاهرة - مدينة نصر",
                PaymentTermsDays = 15, CreatedAt = DateTime.UtcNow
            };
            db.Customers.Add(customer2);
        }

        await db.SaveChangesAsync();

        var sales = scope.ServiceProvider.GetRequiredService<SalesService>();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        // البيانات التجريبية (عملاء/فواتير/عروض) ملك SeedDemoAsync. هنا بنعمل بس عرض سعر
        // واحد لو مفيش عروض خالص — من غير فواتير بالسيرفس: إنشاء فاتورة هنا كان بيوقع
        // السيدر كله (store-generated value) لأن القاعدة لسه مش مكتملة الإعداد في اللحظة دي.
        if (!await db.Quotes.AnyAsync())
        {
            await sales.CreateQuoteAsync(new QuoteRequest(customer.Id, today.AddDays(-6), today.AddDays(10),
                new[]
                {
                    new SalesLineRequest(1, null, "طباعة سلك سكرين 3 ألوان", 500m, 12.5m, 0m, 14m),
                    new SalesLineRequest(2, null, "شبلونة إضافية", 2m, 150m, 0m, 14m)
                }, DiscountKind.None, 0m, 0m, null));
        }
    }

    /// <summary>مسار ملف القاعدة من نص اتصال SQLite.</summary>
    private static string SqlitePathOf(string connectionString)
    {
        foreach (var part in connectionString.Split(';'))
        {
            var pieces = part.Split('=', 2);
            if (pieces.Length != 2) continue;
            var key = pieces[0].Trim();
            if (key.Equals("Data Source", StringComparison.OrdinalIgnoreCase) || key.Equals("DataSource", StringComparison.OrdinalIgnoreCase))
                return Environment.ExpandEnvironmentVariables(pieces[1].Trim());
        }

        throw new InvalidOperationException("نص الاتصال مش SQLite");
    }

    /// <summary>
    /// تقرير خام: عدد صفوف كل جدول + مجاميع الأرصدة — بيتقارن قبل الترقية وبعدها.
    /// بيقرا القاعدة مباشرة (SQLCipher لو فيه كلمة سر) عشان يشتغل على مخطط قديم.
    /// </summary>
    private static int RawDatabaseReport(string connectionString, string? password)
    {
        if (!string.IsNullOrWhiteSpace(password))
            AllamErp.Infrastructure.Security.DatabaseEncryption.EnsureSqlCipher();

        using var connection = new Microsoft.Data.Sqlite.SqliteConnection(connectionString);
        connection.Open();

        var tables = new List<string>();
        using (var list = connection.CreateCommand())
        {
            list.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%' ORDER BY name";
            using var reader = list.ExecuteReader();
            while (reader.Read()) tables.Add(reader.GetString(0));
        }

        Console.WriteLine($"encrypted={AllamErp.Infrastructure.Security.DatabaseEncryption.IsEncryptedFile(SqlitePathOf(connectionString))}");
        Console.WriteLine($"tables={tables.Count}");
        foreach (var table in tables)
        {
            using var count = connection.CreateCommand();
            count.CommandText = $"SELECT COUNT(*) FROM \"{table}\"";
            var rows = count.ExecuteScalar();
            Console.WriteLine($"row {table}={rows}");
        }

        foreach (var table in tables)
        {
            foreach (var column in new[] { "Debit", "Credit", "Quantity" })
            {
                if (!HasColumn(connection, table, column)) continue;
                using var sum = connection.CreateCommand();
                sum.CommandText = $"SELECT COALESCE(SUM(\"{column}\"), 0) FROM \"{table}\"";
                Console.WriteLine($"sum {table}.{column}={sum.ExecuteScalar()}");
            }
        }

        return 0;
    }

    private static bool HasColumn(Microsoft.Data.Sqlite.SqliteConnection connection, string table, string column)
    {
        using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA table_info(\"{table}\")";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            if (string.Equals(reader.GetString(1), column, StringComparison.OrdinalIgnoreCase)) return true;
        }

        return false;
    }

    private static byte[] SamplePng(int seed)
    {
        var width = 8 + seed;
        var height = 8 + seed;
        var stride = width * 4;
        var pixels = new byte[stride * height];
        for (var i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = (byte)(seed * 40);
            pixels[i + 1] = (byte)(seed * 20);
            pixels[i + 2] = (byte)(seed * 60);
            pixels[i + 3] = 255;
        }

        var bitmap = System.Windows.Media.Imaging.BitmapSource.Create(
            width, height, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, pixels, stride);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }


// ===== جولة QA على الشاشة =====

/// <summary>
/// «مقصوص» يعني نص ضايع فعلاً، مش مجرد إن العنصر أخد مساحة أقل من اللي طلبه.
/// النص الملتف (Wrapping) مش مقصوص، والنص اللي بيقصر بنقط (Trimming) مش ضايع.
/// فبنقيس النص على مساحة مفتوحة ونقارن بالعرض الحقيقي.
/// </summary>
static bool IsReallyClipped(FrameworkElement element)
{
    if (!element.IsVisible || element.ActualWidth <= 0) return false;

    if (element is TextBlock text)
    {
        if (text.TextWrapping != TextWrapping.NoWrap) return false;
        if (text.TextTrimming != TextTrimming.None) return false;
        if (string.IsNullOrEmpty(text.Text)) return false;
        text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var natural = text.DesiredSize.Width;
        text.InvalidateMeasure();
        return natural > text.ActualWidth + 1;
    }

    if (element is Button or ToggleButton or CheckBox)
        return element.DesiredSize.Width > element.ActualWidth + 6;

    return false;
}

static void RunQaSweep(FrameworkElement root)
{
    var all = new List<DependencyObject>();
    Collect(root, all);
    var controls = all.OfType<FrameworkElement>()
        .Where(e => e is Button or ToggleButton or ComboBox or Slider or TextBox or TextBlock or CheckBox or RadioButton)
        .ToList();
    var dead = 0;
    var clipped = 0;
    var hidden = 0;
    foreach (var element in controls)
    {
        var id = !string.IsNullOrWhiteSpace(element.Name)
            ? element.Name
            : System.Windows.Automation.AutomationProperties.GetAutomationId(element);
        var text = element switch
        {
            TextBlock tb => tb.Text,
            ContentControl cc => cc.Content?.ToString() ?? "",
            TextBox box => box.Text,
            _ => "",
        };
        if (text.Length > 40) text = text[..40];
        var enabled = element.IsEnabled;
        var visible = element.IsVisible;
        var w = Math.Round(element.ActualWidth, 1);
        var h = Math.Round(element.ActualHeight, 1);
        var dw = Math.Round(element.DesiredSize.Width, 1);
        var dh = Math.Round(element.DesiredSize.Height, 1);
        var isClipped = IsReallyClipped(element);
        if (!enabled) dead++;
        if (isClipped) clipped++;
        if (!visible) hidden++;
        var extra = "";
        if (element is ToggleButton toggle)
        {
            var before = toggle.IsChecked;
            try
            {
                toggle.IsChecked = !(before ?? false);
                toggle.UpdateLayout();
                extra = $"|toggle={before}->{toggle.IsChecked}";
                toggle.IsChecked = before;
            }
            catch (Exception ex)
            {
                extra = $"|toggleExc={ex.GetType().Name}:{ex.GetBaseException().Message}";
            }
        }
        else if (element is Slider slider)
        {
            var before = slider.Value;
            try
            {
                slider.Value = Math.Min(slider.Maximum, before + Math.Max(slider.SmallChange, (slider.Maximum - slider.Minimum) / 10));
                slider.UpdateLayout();
                extra = $"|slider={before:0.##}->{slider.Value:0.##}";
                slider.Value = before;
            }
            catch (Exception ex)
            {
                extra = $"|sliderExc={ex.GetType().Name}:{ex.GetBaseException().Message}";
            }
        }

        Console.WriteLine($"QA|type={element.GetType().Name}|name={id}|text={text}|enabled={(enabled ? "yes" : "no")}"
            + $"|visible={(visible ? "yes" : "no")}|size={w}x{h}|desired={dw}x{dh}|clipped={(isClipped ? "yes" : "no")}{extra}");
    }

    Console.WriteLine($"QA|summary|controls={controls.Count}|disabled={dead}|clipped={clipped}|hidden={hidden}");
}

static void Collect(DependencyObject node, List<DependencyObject> into)
{
    into.Add(node);
    var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(node);
    for (var i = 0; i < count; i++) Collect(System.Windows.Media.VisualTreeHelper.GetChild(node, i), into);
}

    /// <summary>
    /// بيسجّل التطبيق Per-Monitor DPI Aware V2. من غيره ويندوز بيكبّر النافذة بنفسه،
    /// والمقاسات اللي بنحسبها بالـDIP مش بتطابق البكسل اللي بيتصور.
    /// </summary>
    private static void TryEnablePerMonitorDpiAwareness()
    {
        try
        {
            // -4 = DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2
            if (SetProcessDpiAwarenessContext(new IntPtr(-4))) return;
        }
        catch (Exception ex) { Log("DPI|awareness failed|" + ex.Message); }

        try { SetProcessDPIAware(); }
        catch (Exception ex) { Log("DPI|system awareness failed|" + ex.Message); }
    }

    /// <summary>شريط العنوان بالسنتيمتر الحقيقي — الثابت ٣١ كان مقاس جهاز واحد بتكبير ١٠٠٪.</summary>
    private static int MeasureChrome(Window window)
    {
        if (window.Content is FrameworkElement content && content.ActualHeight > 0 && window.ActualHeight > 0)
        {
            var measured = (int)Math.Round(window.ActualHeight - content.ActualHeight);
            if (measured is > 0 and < 200) return measured;
        }

        return ChromeHeight;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetProcessDpiAwarenessContext(IntPtr value);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetProcessDPIAware();
    /// <summary>ديكشنريّات الثيم اللي App.xaml بيدمجها — بتتقري من الملف نفسه مش من قايمة مكتوبة بإيد.</summary>
    private static List<string> AppXamlThemeDictionaries()
    {
        var fallback = new List<string>
        {
            "Theme/Tokens.xaml", "Theme/Controls.xaml", "Theme/Typography.xaml",
            "Theme/Motion.xaml", "Theme/ShellMotion.xaml"
        };

        var doc = AppXamlDocument();
        if (doc is null) return fallback;

        var list = doc.Descendants()
            .Where(e => e.Name.LocalName == "ResourceDictionary")
            .Select(e => (string?)e.Attribute("Source"))
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Select(v => v!)
            .ToList();

        return list.Count > 0 ? list : fallback;
    }

    /// <summary>
    /// كل مورد معرّف في App.xaml بيتسجل هنا بالانعكاس — أي كونفرتر جديد يدخل الأداة تلقائيًا
    /// من غير ما حد يفتكر يضيفه.
    /// </summary>
    private static void RegisterAppXamlResources(System.Windows.Application app)
    {
        var doc = AppXamlDocument();
        if (doc is null)
        {
            // شبكة أمان: لو App.xaml مش متاح كـresource (بيتحوّل BAML وقت البناء)، بنرجع للقايمة
            // الصريحة بدل ما الشاشات تقع كلها. القراءة من الملف هي المسار الأساسي.
            Console.WriteLine("APPXAML|error=App.xaml not readable|using fallback list");
            RegisterFallbackConverters(app);
            return;
        }

        System.Xml.Linq.XNamespace xamlNs = "http://schemas.microsoft.com/winfx/2006/xaml";
        var assembly = typeof(AllamErp.Wpf.Converters.ItemLabelConverter).Assembly;

        foreach (var element in doc.Descendants())
        {
            var key = (string?)element.Attribute(xamlNs + "Key");
            if (string.IsNullOrWhiteSpace(key)) continue;

            var localName = element.Name.LocalName;
            Type? type = element.Name.NamespaceName.Contains("AllamErp.Wpf.Converters", StringComparison.Ordinal)
                ? assembly.GetType("AllamErp.Wpf.Converters." + localName)
                : localName switch
                {
                    "BooleanToVisibilityConverter" => typeof(System.Windows.Controls.BooleanToVisibilityConverter),
                    _ => null
                };

            if (type is null)
            {
                Console.WriteLine($"APPXAML|skip={localName}");
                continue;
            }

            object? instance;
            try { instance = Activator.CreateInstance(type); }
            catch (Exception ex)
            {
                Console.WriteLine($"APPXAML|fail={localName}|{ex.Message}");
                continue;
            }

            if (instance is null) continue;

            foreach (var attribute in element.Attributes())
            {
                if (attribute.IsNamespaceDeclaration) continue;
                if (attribute.Name.NamespaceName == xamlNs.NamespaceName) continue;

                var property = type.GetProperty(attribute.Name.LocalName);
                if (property is null || !property.CanWrite) continue;

                try
                {
                    var value = property.PropertyType == typeof(bool)
                        ? bool.Parse(attribute.Value)
                        : Convert.ChangeType(attribute.Value, property.PropertyType, System.Globalization.CultureInfo.InvariantCulture);
                    property.SetValue(instance, value);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"APPXAML|attr={localName}.{attribute.Name.LocalName}|{ex.Message}");
                }
            }

            // ⚠️ مش بنكتب فوق مفتاح جاي من القواميس المدمجة. `MoneyText` مثلاً معرّف
            // كـStyle في Theme/Typography.xaml وكـConverter في App.xaml — والـ46 شاشة
            // اللي بتستخدمه كـStyle بتقع لو الكونفرتر غطّى عليه. اللي بيفضل للقاموس
            // هو اللي التطبيق بيشوفه فعلًا، والأداة لازم تشوف نفس الحاجة.
            if (app.Resources.Contains(key))
            {
                Console.WriteLine($"APPXAML|keep-dictionary={key}");
                continue;
            }

            app.Resources[key] = instance;
        }
    }

    /// <summary>القايمة الاحتياطية — بتشتغل بس لو App.xaml مش مقروء كـresource.</summary>
    /// <summary>
    /// القايمة الاحتياطية كبيانات مش كسطور متكررة — عشان الحاجز في التستات يقدر يقراها
    /// ويقارنها بمفاتيح App.xaml. أي كونفرتر جديد في App.xaml ومش هنا = شاشة حمرا في الجرد
    /// وهي سليمة في التطبيق، وده اللي ضيّع وقت الليلة على ٤ شاشات.
    /// </summary>
    internal static readonly (string Key, Func<object> Create)[] FallbackResources =
    {
        ("BoolToVis", () => new System.Windows.Controls.BooleanToVisibilityConverter()),
        ("EmptyToCollapsed", () => new AllamErp.Wpf.Converters.EmptyToCollapsedConverter()),
        ("Placeholder", () => new AllamErp.Wpf.Converters.CollapsedWhenFilledConverter()),
        ("InverseBoolToVisibility", () => new AllamErp.Wpf.Converters.InverseBoolToVisibilityConverter()),
        ("StatusToArabic", () => new AllamErp.Wpf.Converters.StatusToArabicConverter()),
        ("RatioStar", () => new AllamErp.Wpf.Converters.RatioStarConverter()),
        ("ImagePath", () => new AllamErp.Wpf.Converters.ImagePathConverter()),
        ("Percent", () => new AllamErp.Wpf.Converters.PercentConverter()),
        ("EmptyCollection", () => new AllamErp.Wpf.Converters.EmptyCollectionToVisibleConverter()),
        ("FilledCollection", () => new AllamErp.Wpf.Converters.FilledCollectionToVisibleConverter()),
        ("MoneyText", () => new AllamErp.Wpf.Converters.NumberTextConverter()),
        // الاسم الجديد بعد ما المفتاح القديم اتغيّر عشان يتعارض مع Style في Typography.xaml.
        ("MoneyTextConverter", () => new AllamErp.Wpf.Converters.NumberTextConverter()),
        ("MoneyText0", () => new AllamErp.Wpf.Converters.NumberTextConverter { Format = "N0" }),
        ("ZoomText", () => new AllamErp.Wpf.Converters.NumberTextConverter { Format = "N1", Suffix = "×" }),
        ("SelectionBoxContent", () => new AllamErp.Wpf.Converters.SelectionBoxContentConverter()),
        ("ItemLabel", () => new AllamErp.Wpf.Converters.ItemLabelConverter()),
    };

    /// <summary>مفاتيح القايمة الاحتياطية — بيقارنها الحاجز في التستات بمفاتيح App.xaml.</summary>
    internal static System.Collections.Generic.List<string> FallbackKeys()
    {
        var keys = new System.Collections.Generic.List<string>();
        foreach (var entry in FallbackResources) keys.Add(entry.Key);
        return keys;
    }

    private static void RegisterFallbackConverters(System.Windows.Application app)
    {
        foreach (var entry in FallbackResources) app.Resources[entry.Key] = entry.Create();
    }

    /// <summary>
    /// App.xaml بيتحوّل BAML وقت البناء، فالقراءة كـpack resource بترجّع بايتات ثنائية مش XML
    /// (وده اللي بيدي «hexadecimal value 0x0C, is an invalid character. Line 1, position 1»).
    /// المسار الأساسي هو الملف المصدر من الشجرة؛ الـpack resource شبكة أمان بس.
    /// </summary>
    private static System.Xml.Linq.XDocument? AppXamlDocument()
    {
        var sourcePath = AppXamlSourcePath();
        if (sourcePath is not null)
        {
            try
            {
                var text = ReadAppXamlSource(sourcePath);
                return System.Xml.Linq.XDocument.Parse(text);
            }
            catch (Exception ex)
            {
                Console.WriteLine("APPXAML|error=" + ex.Message + "|source=" + sourcePath);
            }
        }

        try
        {
            var info = System.Windows.Application.GetResourceStream(
                new Uri("pack://application:,,,/AllamErp;component/App.xaml"));
            if (info is null) return null;
            using var reader = new StreamReader(info.Stream);
            return System.Xml.Linq.XDocument.Load(reader);
        }
        catch (Exception ex)
        {
            Console.WriteLine("APPXAML|error=" + ex.Message);
            return null;
        }
    }

    /// <summary>ملف App.xaml المصدر — بنطلع من مجلد التشغيل لحد ما نلاقي AllamErp.sln.</summary>
    internal static string? AppXamlSourcePath()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "AllamErp.sln")))
            {
                var candidate = Path.Combine(directory.FullName, "src", "AllamErp.Wpf", "App.xaml");
                if (File.Exists(candidate)) return candidate;
            }
            directory = directory.Parent;
        }
        return null;
    }

    /// <summary>
    /// بيقرا الملف صراحة UTF-8، وبينضّف محارف التحكم اللي XML بيرفضها (&lt; 0x20 ما عدا \t \r \n)
    /// قبل ما يتسلّم للـparser. الحاجات دي مش بتبان في محرر نصوص وبتوقّف التحليل كله.
    /// </summary>
    internal static string ReadAppXamlSource(string path)
    {
        using var reader = new StreamReader(path, new System.Text.UTF8Encoding(false), detectEncodingFromByteOrderMarks: true);
        var text = reader.ReadToEnd();
        var sb = new System.Text.StringBuilder(text.Length);
        foreach (var ch in text)
            if (ch >= 0x20 || ch == '\t' || ch == '\r' || ch == '\n') sb.Append(ch);
        return sb.ToString();
    }

}

/// <summary>
/// بيسجّل أخطاء الـbinding اللي WPF بيبلّغ عنها وقت التشغيل — binding على مسار مش موجود
/// بيسيب خانة فاضية في الشاشة من غير أي استثناء، فمن غير الليسنر ده العيب بيعدّي.
/// </summary>
internal sealed class BindingErrorListener : TraceListener
{
    private readonly List<string> _messages;

    public BindingErrorListener(List<string> messages) => _messages = messages;

    public override void Write(string? message)
    {
    }

    public override void WriteLine(string? message)
    {
        if (string.IsNullOrWhiteSpace(message)) return;
        if (_messages.Count < 200) _messages.Add(message.Trim());
    }

}

/// <summary>ترخيص منتهي للقطات شاشة القفل: الحالة اللي بتفرق هي إنه مقفول.</summary>
internal sealed class ExpiredLicenseStub : ILicenseService
{
    private const string Serial = "ALLAM-4K7P-9XQ2-6TDM";

    public string MachineId => "A7F3-1C9E-4B62";

    public bool IsReadOnly => true;

    public string? ReadOnlyReason => "الاشتراك خلص";

    public string? ExpiryWarning => null;

    public int? TrialDaysLeft => null;

    public string? TrialNotice => null;

    public CloudLicenseSummary? CloudSummary =>
        new(Serial, "expired", new DateTime(2026, 12, 31, 8, 0, 0, DateTimeKind.Utc), 7, "الخطة السنوية", "علام تكستايل", 3);

    public Task<Result<LicenseInfo>> ValidateFileAsync(string filePath, CancellationToken cancellationToken = default)
        => Task.FromResult(Result.Failure<LicenseInfo>(new Error("stub", "وضع لقطات الشاشات")));

    public Task<LicenseInfo?> GetStoredLicenseAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<LicenseInfo?>(new LicenseInfo(
            Serial, "علام تكستايل", MachineId,
            new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 12, 31, 0, 0, 0, DateTimeKind.Utc), "core"));

    public Task<Result> ImportAsync(string filePath, CancellationToken cancellationToken = default)
        => Task.FromResult(Result.Success());

    public Task<string?> StoredSerialAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<string?>(Serial);

    public Task<Result<LicenseInfo>> ActivateAsync(string code, CancellationToken cancellationToken = default)
        => Task.FromResult(Result.Failure<LicenseInfo>(new Error("stub", "وضع لقطات الشاشات")));

    public Task<Result<LicenseInfo>> ActivateSerialAsync(string serial, CancellationToken cancellationToken = default)
        => Task.FromResult(Result.Failure<LicenseInfo>(new Error("stub", "وضع لقطات الشاشات")));

    public Task<Result> RefreshCloudAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(Result.Success());
}
